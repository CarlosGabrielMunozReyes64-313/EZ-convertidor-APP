using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace MiApp;

/// <summary>
/// Garantiza la regla visual de la app: nada redondeado. Recorre lo ya dibujado y pone
/// en cero el radio de piezas internas de WinUI (como la barra de desplazamiento).
/// </summary>
internal static class Esquinas
{
    private static readonly CornerRadius Recta = new(0);

    public static void Enderezar(DependencyObject raiz)
    {
        switch (raiz)
        {
            case Border borde:
                borde.CornerRadius = Recta;
                break;
            case Grid rejilla:
                rejilla.CornerRadius = Recta;
                break;
            case StackPanel pila:
                pila.CornerRadius = Recta;
                break;
            case ContentPresenter presentador:
                presentador.CornerRadius = Recta;
                break;
            case Control control:
                control.CornerRadius = Recta;
                break;
            case Rectangle rectangulo:
                rectangulo.RadiusX = 0;
                rectangulo.RadiusY = 0;
                break;
        }

        int hijos = VisualTreeHelper.GetChildrenCount(raiz);
        for (int i = 0; i < hijos; i++)
        {
            Enderezar(VisualTreeHelper.GetChild(raiz, i));
        }
    }
}
