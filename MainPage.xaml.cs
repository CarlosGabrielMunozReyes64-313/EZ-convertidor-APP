using System.Diagnostics;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using MiApp.Servicios;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace MiApp;

/// <summary>Pantalla única: recibe audios, muestra el avance y entrega el texto.</summary>
public sealed partial class MainPage : Page
{
    private const int Barras = 110;

    private readonly Rectangle[] _barras = new Rectangle[Barras];
    private readonly DispatcherQueueTimer _reloj;
    private readonly Stopwatch _cronometro = new();

    private float[]? _picos;
    private double _avance;
    private double _fase;
    private string _idioma = "auto";
    private string _nombreSugerido = "transcripcion";
    private Window? _ventana;
    private CancellationTokenSource? _trabajo;

    public MainPage()
    {
        InitializeComponent();

        for (int i = 0; i < Barras; i++)
        {
            _barras[i] = new Rectangle();
            Onda.Children.Add(_barras[i]);
        }

        _reloj = DispatcherQueue.CreateTimer();
        _reloj.Interval = TimeSpan.FromMilliseconds(80);
        _reloj.Tick += (_, _) => AlTic();

        Loaded += (_, _) => Esquinas.Enderezar(this);
    }

    /// <summary>Detiene el trabajo en curso; se llama también al cerrar la ventana.</summary>
    public void CancelarTodo() => _trabajo?.Cancel();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ventana = e.Parameter as Window;
    }

    // ---------- Entrada de archivos ----------

    private async void BotonElegir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var selector = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            selector.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(selector, WinRT.Interop.WindowNative.GetWindowHandle(_ventana));

            if (await selector.PickSingleFileAsync() is { } archivo)
            {
                await ProcesarAsync([archivo]);
            }
        }
        catch (Exception error)
        {
            Estado.Text = $"No se pudo abrir el selector de archivos: {error.Message}";
        }
    }

    private void Lienzo_DragOver(object sender, DragEventArgs e)
    {
        if (_trabajo is not null || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }

        e.AcceptedOperation = DataPackageOperation.Copy;
        VeloSoltar.Opacity = 0.45;
        Invitacion.Text = "SUÉLTALO YA";
    }

    private void Lienzo_DragLeave(object sender, DragEventArgs e) => RestaurarInvitacion();

    private async void Lienzo_Drop(object sender, DragEventArgs e)
    {
        RestaurarInvitacion();
        if (_trabajo is not null || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        DragOperationDeferral espera = e.GetDeferral();
        List<StorageFile> archivos;
        try
        {
            archivos = [.. (await e.DataView.GetStorageItemsAsync()).OfType<StorageFile>()];
        }
        catch (Exception error)
        {
            Estado.Text = $"No se pudo leer lo que soltaste: {error.Message}";
            return;
        }
        finally
        {
            espera.Complete();
        }

        if (archivos.Count == 0)
        {
            Estado.Text = "Suelta archivos de audio, no carpetas.";
            return;
        }

        await ProcesarAsync(archivos);
    }

    private void RestaurarInvitacion()
    {
        VeloSoltar.Opacity = 0;
        Invitacion.Text = "SUELTA TU AUDIO AQUÍ";
    }

    private void Idioma_Checked(object sender, RoutedEventArgs e) =>
        _idioma = (sender as FrameworkElement)?.Tag as string ?? "auto";

    // ---------- Transcripción ----------

    private async Task ProcesarAsync(IReadOnlyList<StorageFile> archivos)
    {
        if (_trabajo is not null)
        {
            return;
        }

        using var trabajo = new CancellationTokenSource();
        _trabajo = trabajo;
        _nombreSugerido = System.IO.Path.GetFileNameWithoutExtension(archivos[0].Name);
        Texto.Text = string.Empty;
        Ocupado(true);

        string final = "Listo";
        try
        {
            for (int i = 0; i < archivos.Count; i++)
            {
                if (archivos.Count > 1)
                {
                    Mostrar($"{(i == 0 ? string.Empty : "\r\n\r\n")}[{archivos[i].Name}]\r\n");
                }

                string turno = archivos.Count > 1 ? $" ({i + 1} de {archivos.Count})" : string.Empty;
                await TranscribirAsync(archivos[i], turno, trabajo.Token);
            }

            _avance = 1;
            final = string.IsNullOrWhiteSpace(Texto.Text) ? "No se reconoció ninguna voz en el audio" : $"Listo: {archivos[0].Name}";
        }
        catch (OperationCanceledException)
        {
            final = "Cancelado. Se conserva el texto que ya había salido.";
        }
        catch (ErrorDeTranscripcion error)
        {
            final = error.Message;
        }
        catch (Exception error)
        {
            final = $"Algo falló: {error.Message}";
        }
        finally
        {
            _trabajo = null;
            Ocupado(false);
            Estado.Text = final;
        }
    }

    private async Task TranscribirAsync(StorageFile archivo, string turno, CancellationToken cancelacion)
    {
        _picos = null;
        _avance = 0;
        Estado.Text = $"Abriendo {archivo.Name}{turno}";

        var texto = new TextoTranscrito();
        var transcriptor = new Transcriptor();

        // Los eventos llegan desde otros hilos: todo lo visual pasa por la cola de la ventana.
        transcriptor.AvanceDeConversion += v => EnPantalla(() => Estado.Text = $"Preparando el audio, {v:P0}{turno}");
        transcriptor.AudioPreparado += (pcm, duracion) =>
        {
            float[] picos = OndaDeAudio.Leer(pcm, Barras);
            EnPantalla(() =>
            {
                _picos = picos;
                Estado.Text = $"Transcribiendo {archivo.Name}, dura {Reloj(duracion)}{turno}";
                DibujarOnda();
            });
        };
        transcriptor.AvanceDeTranscripcion += v => EnPantalla(() => _avance = v);
        transcriptor.SegmentoReconocido += s =>
        {
            string nuevo = texto.Agregar(s);
            EnPantalla(() => Mostrar(nuevo));
        };

        // Lo que se arrastra desde algunos programas no tiene ruta en el disco: se copia antes.
        string ruta = archivo.Path;
        StorageFile? copia = null;
        if (string.IsNullOrEmpty(ruta))
        {
            StorageFolder temporal = await StorageFolder.GetFolderFromPathAsync(System.IO.Path.GetTempPath());
            copia = await archivo.CopyAsync(temporal, $"ez-{Guid.NewGuid():N}{archivo.FileType}", NameCollisionOption.ReplaceExisting);
            ruta = copia.Path;
        }

        try
        {
            string idioma = _idioma;
            await Task.Run(() => transcriptor.TranscribirAsync(ruta, idioma, cancelacion), CancellationToken.None);

            // Deja que se pinten los últimos segmentos que siguen en la cola.
            var vaciada = new TaskCompletionSource();
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => vaciada.SetResult());
            await vaciada.Task;
        }
        finally
        {
            if (copia is not null)
            {
                await copia.DeleteAsync();
            }
        }
    }

    private void EnPantalla(Action accion) => DispatcherQueue.TryEnqueue(() => accion());

    private void Mostrar(string fragmento)
    {
        if (fragmento.Length == 0)
        {
            return;
        }

        Texto.Text += fragmento;
    }

    private void Ocupado(bool si)
    {
        BotonElegir.IsEnabled = !si;
        Texto.IsReadOnly = si;
        BotonCancelar.Visibility = si ? Visibility.Visible : Visibility.Collapsed;
        foreach (Control casilla in Idiomas.Children.OfType<Control>())
        {
            casilla.IsEnabled = !si;
        }

        if (si)
        {
            _avance = 0;
            _cronometro.Restart();
            _reloj.Start();
        }
        else
        {
            _cronometro.Stop();
            _reloj.Stop();
            AlTic();
        }

        ActualizarBotones();
    }

    private void BotonCancelar_Click(object sender, RoutedEventArgs e)
    {
        Estado.Text = "Cancelando";
        CancelarTodo();
    }

    // ---------- Salida del texto ----------

    private async void BotonDescargar_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var selector = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
                SuggestedFileName = _nombreSugerido,
            };
            selector.FileTypeChoices.Add("Archivo de texto", new List<string> { ".txt" });
            WinRT.Interop.InitializeWithWindow.Initialize(selector, WinRT.Interop.WindowNative.GetWindowHandle(_ventana));

            if (await selector.PickSaveFileAsync() is { } archivo)
            {
                await File.WriteAllTextAsync(archivo.Path, TextoTranscrito.ConSaltosDeWindows(Texto.Text), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                Estado.Text = $"Guardado en {archivo.Path}";
            }
        }
        catch (Exception error)
        {
            Estado.Text = $"No se pudo guardar el TXT: {error.Message}";
        }
    }

    private async void BotonCopiar_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var paquete = new DataPackage();
            paquete.SetText(TextoTranscrito.ConSaltosDeWindows(Texto.Text));
            Clipboard.SetContent(paquete);
            Clipboard.Flush();
        }
        catch (Exception)
        {
            Estado.Text = "Otro programa está usando el portapapeles. Pulsa Copiar todo otra vez.";
            return;
        }

        BotonCopiar.Content = "Copiado";
        await Task.Delay(1600);
        BotonCopiar.Content = "Copiar todo";
    }

    private void Texto_TextChanged(object sender, TextChangedEventArgs e)
    {
        int palabras = TextoTranscrito.ContarPalabras(Texto.Text);
        Cuenta.Text = palabras == 0 ? string.Empty : palabras == 1 ? "1 palabra" : $"{palabras:N0} palabras";
        Vacia.Visibility = Texto.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ActualizarBotones();
        EnderezarTexto();
    }

    private void Texto_PointerEntered(object sender, PointerRoutedEventArgs e) => EnderezarTexto();

    /// <summary>La barra de desplazamiento se crea tarde, cuando el texto ya no cabe.</summary>
    private void EnderezarTexto() =>
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => Esquinas.Enderezar(Texto));

    private void ActualizarBotones()
    {
        bool hayTexto = _trabajo is null && !string.IsNullOrWhiteSpace(Texto.Text);
        BotonDescargar.IsEnabled = hayTexto;
        BotonCopiar.IsEnabled = hayTexto;
    }

    // ---------- Onda de progreso ----------

    private void AlTic()
    {
        _fase += 0.22;
        Porcentaje.Text = $"{(int)(_avance * 100)}%";
        Tiempo.Text = Reloj(_cronometro.Elapsed);
        DibujarOnda();
    }

    private void Onda_SizeChanged(object sender, SizeChangedEventArgs e) => DibujarOnda();

    private void DibujarOnda()
    {
        double ancho = Onda.ActualWidth;
        double alto = Onda.ActualHeight;
        if (ancho <= 0 || alto <= 0)
        {
            return;
        }

        var encendida = (Brush)Application.Current.Resources["Hielo"];
        var cabeza = (Brush)Application.Current.Resources["Destello"];
        var apagada = (Brush)Application.Current.Resources["Cobalto"];

        double paso = ancho / Barras;
        int frente = _avance >= 1 ? Barras : (int)(_avance * Barras);
        for (int i = 0; i < Barras; i++)
        {
            // Sin audio todavía: un oleaje suave que se mueve mientras se prepara el archivo.
            double nivel = _picos is { } picos
                ? Math.Max(0.05, picos[i])
                : 0.16 + 0.12 * Math.Sin(i * 0.23 + _fase) + 0.07 * Math.Sin(i * 0.61 - _fase * 1.4);

            bool activa = _trabajo is not null && _picos is not null && i >= frente && i < frente + 3;
            if (activa)
            {
                nivel = Math.Min(1, nivel + 0.18 + 0.18 * Math.Sin(_fase * 2 + i));
            }

            double altura = Math.Max(2, nivel * alto);
            Rectangle barra = _barras[i];
            barra.Width = Math.Max(1, paso * 0.62);
            barra.Height = altura;
            barra.Fill = activa ? cabeza : _picos is not null && i < frente ? encendida : apagada;
            Canvas.SetLeft(barra, i * paso);
            Canvas.SetTop(barra, (alto - altura) / 2);
        }
    }

    private static string Reloj(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
}
