using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace MiApp;

/// <summary>
/// Ventana de la aplicación: barra de título, tamaño y esquinas rectas.
/// La interfaz está en MainPage.
/// </summary>
public sealed partial class MainWindow : Window
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpDoNotRound = 1;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");

        QuitarEsquinasRedondeadas();
        AjustarTamano();

        RootFrame.Navigate(typeof(MainPage), this);
        Closed += (_, _) => (RootFrame.Content as MainPage)?.CancelarTodo();
    }

    /// <summary>Windows 11 redondea todas las ventanas; aquí se le pide que no lo haga.</summary>
    private void QuitarEsquinasRedondeadas()
    {
        int preferencia = DwmwcpDoNotRound;

        // En Windows 10 el atributo no existe: devuelve un error inofensivo y la ventana ya es recta.
        _ = DwmSetWindowAttribute(Win32Interop.GetWindowFromWindowId(AppWindow.Id), DwmwaWindowCornerPreference, ref preferencia, sizeof(int));
    }

    private void AjustarTamano()
    {
        double escala = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;
        RectInt32 area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;

        int ancho = Math.Min((int)(1320 * escala), area.Width);
        int alto = Math.Min((int)(900 * escala), area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - ancho) / 2, area.Y + (area.Height - alto) / 2, ancho, alto));

        if (AppWindow.Presenter is OverlappedPresenter presentador)
        {
            presentador.PreferredMinimumWidth = Math.Min((int)(1000 * escala), area.Width);
            presentador.PreferredMinimumHeight = Math.Min((int)(680 * escala), area.Height);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr ventana, int atributo, ref int valor, int tamano);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr ventana);
}
