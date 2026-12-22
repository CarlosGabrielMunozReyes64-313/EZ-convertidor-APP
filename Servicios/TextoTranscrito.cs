using System.Text;

namespace MiApp.Servicios;

/// <summary>Un tramo de voz reconocido por el motor.</summary>
public sealed record Segmento(TimeSpan Inicio, TimeSpan Fin, string Texto);

/// <summary>Une los segmentos en párrafos legibles: una pausa larga abre un párrafo nuevo.</summary>
public sealed class TextoTranscrito
{
    private static readonly TimeSpan PausaDeParrafo = TimeSpan.FromSeconds(1.5);

    private readonly StringBuilder _texto = new();
    private TimeSpan _finAnterior;
    private bool _hayTexto;

    /// <summary>Añade un segmento y devuelve solo el fragmento nuevo que hay que mostrar.</summary>
    public string Agregar(Segmento segmento)
    {
        // Whisper antepone un espacio cuando empieza palabra; en chino o japonés no lo hace.
        bool empiezaPalabra = segmento.Texto.StartsWith(' ');
        string limpio = segmento.Texto.Trim();
        if (limpio.Length == 0)
        {
            return string.Empty;
        }

        string separador = !_hayTexto ? string.Empty
            : segmento.Inicio - _finAnterior >= PausaDeParrafo ? "\r\n\r\n"
            : empiezaPalabra ? " "
            : string.Empty;

        _finAnterior = segmento.Fin;
        _hayTexto = true;

        string fragmento = separador + limpio;
        _texto.Append(fragmento);
        return fragmento;
    }

    public override string ToString() => _texto.ToString();

    public static int ContarPalabras(string texto) =>
        texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>El TextBox de WinUI usa '\r' como salto; el Bloc de notas espera "\r\n".</summary>
    public static string ConSaltosDeWindows(string texto) =>
        texto.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
}
