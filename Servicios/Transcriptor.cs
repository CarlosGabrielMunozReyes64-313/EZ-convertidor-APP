using System.Diagnostics;
using System.Globalization;
using System.Runtime.Intrinsics.X86;
using System.Text;

namespace MiApp.Servicios;

/// <summary>Error con un mensaje pensado para mostrarse tal cual en pantalla.</summary>
public sealed class ErrorDeTranscripcion(string mensaje) : Exception(mensaje);

/// <summary>
/// Convierte cualquier audio en texto usando solo programas incluidos en la carpeta Motor:
/// FFmpeg abre el archivo y ez-motor (whisper.cpp) reconoce la voz. No usa la red.
/// </summary>
public sealed class Transcriptor
{
    private const int MuestrasPorSegundo = 16000;

    private readonly string _ffmpeg;
    private readonly string _motor;
    private readonly string _modelo;

    public Transcriptor(string? carpetaMotor = null)
    {
        string carpeta = carpetaMotor ?? Path.Combine(AppContext.BaseDirectory, "Motor");
        _ffmpeg = Path.Combine(carpeta, "ffmpeg.exe");
        _motor = Path.Combine(carpeta, Avx2.IsSupported && Fma.IsSupported ? "ez-motor-avx2.exe" : "ez-motor-compat.exe");

        // Si está instalado el modelo grande (mejorar-precision.ps1), se usa ese.
        string preciso = Path.Combine(carpeta, "modelo-preciso");
        _modelo = File.Exists(Path.Combine(preciso, "ez-modelo.001")) ? preciso : Path.Combine(carpeta, "modelo");
    }

    public static int Hilos =>
        Environment.ProcessorCount <= 4 ? Environment.ProcessorCount : Math.Clamp(Environment.ProcessorCount / 2, 4, 8);

    /// <summary>Se dispara al terminar la conversión: ruta del PCM y duración.</summary>
    public event Action<string, TimeSpan>? AudioPreparado;

    /// <summary>Fracción (0 a 1) del audio ya abierto y convertido.</summary>
    public event Action<double>? AvanceDeConversion;

    /// <summary>Fracción (0 a 1) del audio ya transcrito.</summary>
    public event Action<double>? AvanceDeTranscripcion;

    public event Action<string>? IdiomaDetectado;

    public event Action<Segmento>? SegmentoReconocido;

    /// <param name="idioma">Código de idioma ("es", "en"...) o "auto".</param>
    public async Task TranscribirAsync(string rutaAudio, string idioma, CancellationToken cancelacion)
    {
        foreach (string pieza in new[] { _ffmpeg, _motor, Path.Combine(_modelo, "ez-modelo.001") })
        {
            if (!File.Exists(pieza))
            {
                throw new ErrorDeTranscripcion($"Falta el archivo «{Path.GetFileName(pieza)}» en la carpeta Motor. Vuelve a copiar la app completa.");
            }
        }

        string pcm = Path.Combine(Path.GetTempPath(), $"ez-{Guid.NewGuid():N}.pcm");
        try
        {
            await ConvertirAsync(rutaAudio, pcm, cancelacion);

            var duracion = TimeSpan.FromSeconds(new FileInfo(pcm).Length / 2.0 / MuestrasPorSegundo);
            AudioPreparado?.Invoke(pcm, duracion);

            await ReconocerAsync(pcm, idioma, duracion, cancelacion);
        }
        finally
        {
            try
            {
                File.Delete(pcm);
            }
            catch (IOException)
            {
                // Windows limpiará la carpeta temporal si el archivo sigue ocupado.
            }
        }
    }

    private async Task ConvertirAsync(string entrada, string salida, CancellationToken cancelacion)
    {
        double total = 0;
        string[] argumentos =
        [
            "-hide_banner", "-nostdin", "-y", "-i", entrada,
            "-map", "0:a:0", "-vn", "-sn", "-dn", "-ac", "1", "-ar", "16000", "-f", "s16le",
            "-progress", "pipe:1", "-nostats", salida,
        ];

        var (codigo, errores) = await EjecutarAsync(
            _ffmpeg,
            argumentos,
            linea =>
            {
                if (total > 0 && linea.StartsWith("out_time_us=", StringComparison.Ordinal)
                    && long.TryParse(linea.AsSpan(12), CultureInfo.InvariantCulture, out long micros))
                {
                    AvanceDeConversion?.Invoke(Math.Clamp(micros / 1e6 / total, 0, 1));
                }
            },
            linea =>
            {
                string dato = linea.TrimStart();
                if (total == 0 && dato.StartsWith("Duration: ", StringComparison.Ordinal)
                    && TimeSpan.TryParse(dato[10..].Split(',')[0], CultureInfo.InvariantCulture, out TimeSpan t))
                {
                    total = t.TotalSeconds;
                }
            },
            cancelacion);

        bool hayAudio = File.Exists(salida) && new FileInfo(salida).Length > 0;
        if (hayAudio)
        {
            // Un archivo dañado al final puede dar error y aun así tener audio aprovechable.
            return;
        }

        throw new ErrorDeTranscripcion(
            errores.Contains("matches no streams", StringComparison.Ordinal) ? "Ese archivo no contiene ninguna pista de audio."
            : errores.Contains("No space left", StringComparison.Ordinal) ? "No hay espacio libre en el disco para preparar el audio."
            : codigo == 0 ? "El audio está vacío."
            : "No se pudo abrir el archivo. Puede estar dañado, protegido o no ser un audio.");
    }

    private async Task ReconocerAsync(string pcm, string idioma, TimeSpan duracion, CancellationToken cancelacion)
    {
        bool completo = false;
        double avance = 0;

        void Avanzar(double valor)
        {
            if (valor > avance)
            {
                avance = Math.Min(valor, 1);
                AvanceDeTranscripcion?.Invoke(avance);
            }
        }

        var (codigo, _) = await EjecutarAsync(
            _motor,
            [_modelo, pcm, idioma, Hilos.ToString(CultureInfo.InvariantCulture)],
            linea =>
            {
                if (linea.StartsWith("S ", StringComparison.Ordinal))
                {
                    string[] partes = linea.Split(' ', 4);
                    if (partes.Length == 4
                        && long.TryParse(partes[1], CultureInfo.InvariantCulture, out long inicio)
                        && long.TryParse(partes[2], CultureInfo.InvariantCulture, out long fin))
                    {
                        SegmentoReconocido?.Invoke(new Segmento(TimeSpan.FromMilliseconds(inicio), TimeSpan.FromMilliseconds(fin), partes[3]));
                        Avanzar(fin / Math.Max(1, duracion.TotalMilliseconds));
                    }
                }
                else if (linea.StartsWith("P ", StringComparison.Ordinal) && int.TryParse(linea.AsSpan(2), out int porcentaje))
                {
                    Avanzar(porcentaje / 100.0);
                }
                else if (linea.StartsWith("L ", StringComparison.Ordinal))
                {
                    IdiomaDetectado?.Invoke(linea[2..]);
                }
                else if (linea == "OK")
                {
                    completo = true;
                }
            },
            null,
            cancelacion);

        if (!completo)
        {
            throw new ErrorDeTranscripcion(codigo switch
            {
                6 => "No se pudo cargar el modelo de voz. Cierra otros programas para liberar memoria y prueba de nuevo.",
                _ => $"El motor de voz se detuvo antes de terminar (código {codigo}). Prueba de nuevo.",
            });
        }
    }

    private static async Task<(int Codigo, string Errores)> EjecutarAsync(
        string programa, string[] argumentos, Action<string> alLeer, Action<string>? alLeerError, CancellationToken cancelacion)
    {
        cancelacion.ThrowIfCancellationRequested();

        var inicio = new ProcessStartInfo(programa)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argumento in argumentos)
        {
            inicio.ArgumentList.Add(argumento);
        }

        using var proceso = new Process { StartInfo = inicio };
        try
        {
            proceso.Start();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new ErrorDeTranscripcion($"Windows no dejó iniciar «{Path.GetFileName(programa)}». Revisa si el antivirus lo bloqueó.");
        }

        using var registro = cancelacion.Register(() =>
        {
            try
            {
                proceso.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Ya había terminado.
            }
        });

        var errores = new StringBuilder();
        Task salida = LeerLineasAsync(proceso.StandardOutput, alLeer);
        Task error = LeerLineasAsync(proceso.StandardError, linea =>
        {
            if (errores.Length < 20000)
            {
                errores.AppendLine(linea);
            }

            alLeerError?.Invoke(linea);
        });

        await Task.WhenAll(salida, error).ConfigureAwait(false);
        await proceso.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        cancelacion.ThrowIfCancellationRequested();
        return (proceso.ExitCode, errores.ToString());
    }

    private static async Task LeerLineasAsync(StreamReader lector, Action<string> accion)
    {
        while (await lector.ReadLineAsync().ConfigureAwait(false) is { } linea)
        {
            accion(linea);
        }
    }
}
