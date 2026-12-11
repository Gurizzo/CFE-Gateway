using System.Windows;

namespace CfeGateway.Consola;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Tema claro u oscuro y color de acento según Windows.
        Wpf.Ui.Appearance.ApplicationThemeManager.ApplySystemTheme(true);
        var ventana = new MainWindow();
        MainWindow = ventana;
        ventana.Show();
    }
}
