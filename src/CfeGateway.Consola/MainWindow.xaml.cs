using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CfeGateway.Nucleo;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using MessageBox = Wpf.Ui.Controls.MessageBox;

namespace CfeGateway.Consola;

/// <summary>
/// Consola de administración: muestra lo que hace el servicio CFE-Gateway y le da órdenes por su API local.
/// No procesa comprobantes por su cuenta.
/// </summary>
public partial class MainWindow : FluentWindow
{
    private readonly VistaPrincipal vista = new();
    private readonly DispatcherTimer reloj = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly ClienteDelServicio servicio = new();
    private EstadoGateway? ultimoEstado;
    private bool consultando;
    private AvisoDeVersion? versionNueva;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = vista;
        vista.Url = servicio.Url;
        ArmarTarjetas();
        reloj.Tick += async (_, _) => await ActualizarAsync();
        Loaded += async (_, _) =>
        {
            await ActualizarAsync();
            reloj.Start();
            await BuscarVersionNuevaAsync();
        };
        Closing += (_, _) =>
        {
            reloj.Stop();
            servicio.Dispose();
        };
    }

    private void ArmarTarjetas()
    {
        var etapas = new (string Clave, string Numero, string Descripcion)[]
        {
            ("entrada", "1", "Un .json por comprobante (e-Ticket 101 o e-Factura 111), dejado en la carpeta o recibido por la API (POST /cfe)."),
            ("validar", "2", "Valida el XML contra los XSD oficiales de DGI. Si falla, va a errores con el motivo."),
            ("firmar", "3", "Firma XMLDSig (RSA-SHA256) con un certificado de PRUEBA autofirmado."),
            ("enviar", "4", "Envío SIMULADO a DGI: acuse falso aceptado o rechazado. No se conecta a nada."),
            ("pdf", "5", "Representación impresa con QR y código de seguridad. Archiva XML y PDF por año y mes."),
        };
        foreach (var (clave, numero, descripcion) in etapas)
            vista.Carpetas.Add(new VistaCarpeta
            {
                Clave = clave, Numero = numero, Titulo = ProcesadorDePipeline.Nombre((Etapa)int.Parse(numero)), Descripcion = descripcion,
            });
        vista.Carpetas.Add(new VistaCarpeta
        {
            Clave = "validacion", Numero = "?", Titulo = "Validación de XML", TextoProcesados = "válidos", TextoConError = "no válidos",
            Descripcion = "Carpeta de pruebas: dejá un XML y aparece al lado un informe (XSD y firma). No se procesa ni se archiva. Igual que POST /validar.",
        });
        vista.Carpetas.Add(new VistaCarpeta
        {
            Clave = "errores", Numero = "!", Titulo = "Errores", MuestraContadores = false, UltimoMensaje = "",
            Descripcion = "Lo que no pasó una etapa, con un .txt que explica por qué. Corregilo y volvelo a la carpeta de su etapa.",
        });
        vista.Carpetas.Add(new VistaCarpeta
        {
            Clave = "archivo", Numero = "✓", Titulo = "Archivo", MuestraContadores = false, UltimoMensaje = "",
            Descripcion = "archivo/xml/AAAA/MM y archivo/pdf/AAAA/MM según la fecha del comprobante (más json y acuses).",
        });
    }

    private async Task ActualizarAsync()
    {
        if (consultando)
            return;
        consultando = true;
        try
        {
            var estado = await servicio.EstadoAsync();
            if (estado is not null)
                Mostrar(estado);
        }
        catch (Exception ex) when (ex is ServicioNoDisponibleException or InvalidOperationException or TaskCanceledException or System.Text.Json.JsonException)
        {
            vista.Conectado = false;
            vista.EnMarcha = false;
            vista.EstadoXsd = ex.Message;
            ActualizarIndicador();
        }
        finally
        {
            consultando = false;
        }
    }

    private void Mostrar(EstadoGateway estado)
    {
        ultimoEstado = estado;
        vista.Conectado = true;
        vista.EnMarcha = estado.EnMarcha;
        vista.HayDemo = estado.HayClienteDemo;
        textoRaiz.Text = estado.CarpetaRaiz;
        vista.EstadoXsd = estado.XsdDisponibles
            ? $"XSD de DGI v{estado.VersionXsd} listos"
            : $"Faltan los XSD de DGI en {estado.CarpetaXsd}: tocá «Descargar XSD de DGI».";

        foreach (var carpeta in estado.Carpetas)
        {
            var tarjeta = vista.Carpetas.FirstOrDefault(t => t.Clave == carpeta.Clave);
            if (tarjeta is null)
                continue;
            tarjeta.Ruta = carpeta.Ruta;
            tarjeta.EnCarpeta = carpeta.EnCarpeta;
            tarjeta.Procesados = carpeta.Procesados;
            tarjeta.ConError = carpeta.Fallados;
            tarjeta.UltimoError = carpeta.UltimoError ?? "";
        }
        foreach (var tarjeta in vista.Carpetas.Where(t => t.MuestraContadores))
        {
            var ultimo = estado.Actividad.FirstOrDefault(e => e.Exito && EsDeTarjeta(e, tarjeta));
            tarjeta.UltimoMensaje = ultimo is null ? "Sin actividad todavía." : $"{ultimo.Momento:HH:mm:ss} · {ultimo.Mensaje}";
        }

        // La actividad viene completa (las últimas 200): se reemplaza si cambió.
        var primero = estado.Actividad.FirstOrDefault();
        if (vista.Actividad.Count != estado.Actividad.Count + estado.Avisos.Count || (primero is not null && vista.Actividad.FirstOrDefault()?.Mensaje != primero.Mensaje))
        {
            vista.Actividad.Clear();
            foreach (var aviso in estado.Avisos.Take(1))
                vista.Actividad.Add(new EventoVista("", "Aviso", "", aviso, false));
            foreach (var e in estado.Actividad)
                vista.Actividad.Add(new EventoVista(e.Momento.ToString("HH:mm:ss"), e.Origen, e.Archivo, e.Mensaje, e.Exito));
        }
        ActualizarIndicador();
    }

    private static bool EsDeTarjeta(EventoActividad e, VistaCarpeta t) => t.Clave switch
    {
        "validacion" => e.Origen == "Validación",
        _ => t.Numero.Length == 1 && char.IsDigit(t.Numero[0]) && e.Origen.StartsWith(t.Numero + ".", StringComparison.Ordinal),
    };

    private void ActualizarIndicador()
    {
        botonMarcha.Icon = new SymbolIcon(vista.EnMarcha ? SymbolRegular.Pause24 : SymbolRegular.Play24);
        puntoEstado.Fill = !vista.Conectado ? new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35))
            : vista.EnMarcha ? new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32)) : Brushes.Gray;
    }

    private async Task Ordenar(Func<Task> orden)
    {
        vista.Ocupado = true;
        try
        {
            await orden();
            await ActualizarAsync();
        }
        catch (Exception ex) when (ex is ServicioNoDisponibleException or InvalidOperationException or TaskCanceledException)
        {
            await MostrarMensaje("El servicio no pudo hacerlo", ex.Message);
        }
        finally
        {
            vista.Ocupado = false;
        }
    }

    private static Task MostrarMensaje(string titulo, string texto) =>
        new MessageBox { Title = titulo, Content = texto, CloseButtonText = "Entendido" }.ShowDialogAsync();

    private async void Marcha_Click(object sender, RoutedEventArgs e) =>
        await Ordenar(vista.EnMarcha ? servicio.PausarAsync : servicio.ReanudarAsync);

    private async void Demo_Click(object sender, RoutedEventArgs e) => await Ordenar(async () =>
    {
        if (ultimoEstado is { XsdDisponibles: false })
            await servicio.DescargarXsdAsync();
        await servicio.DemoAsync();
    });

    private async void DescargarXsd_Click(object sender, RoutedEventArgs e) => await Ordenar(servicio.DescargarXsdAsync);

    private async void CambiarRaiz_Click(object sender, RoutedEventArgs e)
    {
        var dialogo = new OpenFolderDialog { Title = "Elegí la carpeta raíz del gateway", InitialDirectory = textoRaiz.Text };
        if (dialogo.ShowDialog(this) == true)
            await Ordenar(() => servicio.CambiarRaizAsync(dialogo.FolderName));
    }

    /// <summary>Arranca el servicio en una consola (para probar sin instalarlo como servicio de Windows).</summary>
    private async void IniciarServicio_Click(object sender, RoutedEventArgs e)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "CfeGateway.Servicio.exe");
        if (!File.Exists(exe))
        {
            await MostrarMensaje("No está el servicio", $"No se encontró {exe}. Instalalo como servicio de Windows (ver INSTALAR.md) o arrancalo a mano.");
            return;
        }
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized, WorkingDirectory = AppContext.BaseDirectory });
        vista.EstadoXsd = "Iniciando el servicio…";
    }

    private void AbrirApi_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(servicio.Url + "/swagger") { UseShellExecute = true });

    // ---------- Versión nueva y Acerca de ----------

    /// <summary>Consulta en segundo plano, como mucho una vez por día. Si no hay nada nuevo o falla, no muestra nada.</summary>
    private async Task BuscarVersionNuevaAsync()
    {
        var instalada = typeof(MainWindow).Assembly.GetName().Version!;
        versionNueva = await Task.Run(() => Actualizaciones.BuscarAsync(instalada, DateOnly.FromDateTime(DateTime.Now),
            Actualizaciones.ArchivoEstadoPorDefecto, () => Actualizaciones.ConsultarAsync()));
        if (versionNueva is null)
            return;
        tituloVersion.Text = $"Hay una versión nueva: {versionNueva.Etiqueta}";
        detalleVersion.Text = $"Tenés la v{instalada.ToString(3)}. La descarga se abre en el navegador; nada se instala solo.";
        avisoVersion.Visibility = Visibility.Visible;
    }

    private async void DescargarVersion_Click(object sender, RoutedEventArgs e)
    {
        if (versionNueva is null)
            return;
        try
        {
            using var navegador = Process.Start(new ProcessStartInfo(versionNueva.Pagina) { UseShellExecute = true });
            avisoVersion.Visibility = Visibility.Collapsed;
        }
        catch (Exception)
        {
            await MostrarMensaje("No se pudo abrir el navegador", $"La versión nueva está en {versionNueva.Pagina}");
        }
    }

    private void AhoraNo_Click(object sender, RoutedEventArgs e)
    {
        if (versionNueva is not null)
            Actualizaciones.Descartar(versionNueva, Actualizaciones.ArchivoEstadoPorDefecto);
        avisoVersion.Visibility = Visibility.Collapsed;
    }

    private void AcercaDe_Click(object sender, RoutedEventArgs e) => new AcercaDe { Owner = this }.ShowDialog();

    private void AbrirRaiz_Click(object sender, RoutedEventArgs e)
    {
        if (textoRaiz.Text.Length > 0)
            Abrir(textoRaiz.Text);
    }

    private void AbrirCarpeta_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string { Length: > 0 } ruta })
            Abrir(ruta);
    }

    private static void Abrir(string ruta)
    {
        if (Directory.Exists(ruta))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ruta}\"") { UseShellExecute = true });
    }
}
