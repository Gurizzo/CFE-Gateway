using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using Wpf.Ui.Controls;

namespace CfeGateway.Consola;

/// <summary>Nombre, versión, autor, aclaración de simulación y créditos de lo que es de terceros.</summary>
public partial class AcercaDe : FluentWindow
{
    public AcercaDe()
    {
        InitializeComponent();
        // Sin SystemThemeWatcher: hereda el tema que eligió la app (Watch le impondría el de Windows).
        // La versión sale del ensamblado, no se escribe a mano.
        textoVersion.Text = $"Versión {typeof(AcercaDe).Assembly.GetName().Version!.ToString(3)}";
    }

    /// <summary>Los enlaces son fijos (están en el XAML) y se abren en el navegador.</summary>
    private void Enlace_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try
        {
            using var navegador = Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Sin navegador configurado: la dirección queda a la vista en el enlace.
        }
    }

    private void Cerrar_Click(object sender, RoutedEventArgs e) => Close();
}
