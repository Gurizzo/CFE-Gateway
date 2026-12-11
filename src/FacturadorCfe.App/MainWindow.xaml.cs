using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FacturadorCfe.Nucleo;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using MessageBox = Wpf.Ui.Controls.MessageBox;

namespace FacturadorCfe.App;

public partial class MainWindow : FluentWindow
{
    private static readonly string ArchivoConfiguracion = Path.Combine(ConfiguracionPipeline.CarpetaDatosApp, "configuracion.json");

    private readonly VistaPrincipal vista = new();
    private readonly DispatcherTimer reloj = new() { Interval = TimeSpan.FromSeconds(1) };
    private ConfiguracionPipeline configuracion = null!;
    private ProcesadorDePipeline procesador = null!;
    private VigilanteDePipeline? vigilante;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = vista;
        reloj.Tick += (_, _) => ContarArchivos();
        Loaded += (_, _) =>
        {
            Cargar(ConfiguracionPipeline.Cargar(ArchivoConfiguracion));
            Iniciar();
            reloj.Start();
        };
        Closing += (_, _) =>
        {
            reloj.Stop();
            vigilante?.Dispose();
        };
    }

    private void Cargar(ConfiguracionPipeline nueva)
    {
        configuracion = nueva;
        configuracion.Guardar(ArchivoConfiguracion);
        procesador = new ProcesadorDePipeline(configuracion);
        textoRaiz.Text = configuracion.CarpetaRaiz;

        vista.Carpetas.Clear();
        foreach (var etapa in Enum.GetValues<Etapa>())
        {
            vista.Carpetas.Add(new VistaCarpeta
            {
                Etapa = etapa,
                Numero = ((int)etapa).ToString(),
                Titulo = ProcesadorDePipeline.Nombre(etapa),
                Descripcion = Descripcion(etapa),
                Patron = "*" + ProcesadorDePipeline.Extension(etapa),
                Ruta = procesador.Carpeta(etapa),
            });
        }
        vista.Carpetas.Add(new VistaCarpeta
        {
            Numero = "!", Titulo = "Errores", Patron = "*.txt", Ruta = configuracion.RutaErrores,
            Descripcion = "Lo que no pasó una etapa, con un .txt que explica por qué. Corregilo y volvelo a la carpeta de su etapa.",
            UltimoMensaje = "",
        });
        vista.Carpetas.Add(new VistaCarpeta
        {
            Numero = "✓", Titulo = "Archivo", Patron = "*.pdf", Ruta = configuracion.RutaArchivo,
            Descripcion = "archivo/xml/AAAA/MM y archivo/pdf/AAAA/MM según la fecha del comprobante (más json y acuses).",
            UltimoMensaje = "",
        });
        ActualizarEstadoXsd();
        ContarArchivos();
    }

    private static string Descripcion(Etapa etapa) => etapa switch
    {
        Etapa.Entrada => "Un .json por comprobante (e-Ticket 101 o e-Factura 111). Arma el XML del CFE con número del CAE.",
        Etapa.Validar => "Valida el XML contra los XSD oficiales de DGI. Si falla, va a errores con el motivo.",
        Etapa.Firmar => "Firma XMLDSig (RSA-SHA256) con un certificado de PRUEBA autofirmado.",
        Etapa.Enviar => "Envío SIMULADO a DGI: acuse falso aceptado o rechazado. No se conecta a nada.",
        Etapa.Pdf => "Representación impresa con QR y código de seguridad. Archiva el XML y el PDF por año y mes.",
        _ => "",
    };

    private void Iniciar()
    {
        vigilante?.Dispose();
        vigilante = new VigilanteDePipeline(procesador);
        vigilante.ArchivoProcesado += r => Dispatcher.BeginInvoke(() => AlProcesar(r));
        vigilante.Aviso += (etapa, mensaje) => Dispatcher.BeginInvoke(() => AlAvisar(etapa, mensaje));
        vigilante.Iniciar();
        vista.EnMarcha = true;
        ActualizarBotonMarcha();
    }

    private void Pausar()
    {
        vigilante?.Detener();
        vista.EnMarcha = false;
        ActualizarBotonMarcha();
    }

    private void ActualizarBotonMarcha()
    {
        botonMarcha.Icon = new SymbolIcon(vista.EnMarcha ? SymbolRegular.Pause24 : SymbolRegular.Play24);
        puntoEstado.Fill = vista.EnMarcha ? new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32)) : Brushes.Gray;
    }

    private void AlProcesar(ResultadoEtapa r)
    {
        var tarjeta = vista.Carpetas.First(c => c.Etapa == r.Etapa);
        if (r.Exito)
        {
            tarjeta.Procesados++;
            tarjeta.UltimoMensaje = $"{r.Momento:HH:mm:ss} · {r.Mensaje}";
        }
        else
        {
            tarjeta.ConError++;
            tarjeta.UltimoError = $"{r.Momento:HH:mm:ss} · {r.Archivo}: {r.Mensaje}";
        }
        vista.Registrar(new EventoVista(r.Momento.ToString("HH:mm:ss"), $"{(int)r.Etapa}. {ProcesadorDePipeline.Nombre(r.Etapa)}", r.Archivo, r.Mensaje, r.Exito));
        ContarArchivos();
    }

    private DateTime ultimoAviso;

    private void AlAvisar(Etapa etapa, string mensaje)
    {
        var tarjeta = vista.Carpetas.First(c => c.Etapa == etapa);
        tarjeta.UltimoError = mensaje;
        // El vigilante reintenta cada 5 s: no llenar la actividad con el mismo aviso.
        if (DateTime.Now - ultimoAviso > TimeSpan.FromSeconds(30))
        {
            ultimoAviso = DateTime.Now;
            vista.Registrar(new EventoVista(DateTime.Now.ToString("HH:mm:ss"), $"{(int)etapa}. {ProcesadorDePipeline.Nombre(etapa)}", "", mensaje, false));
        }
        ActualizarEstadoXsd();
    }

    private void ContarArchivos()
    {
        foreach (var tarjeta in vista.Carpetas)
        {
            try
            {
                var opcion = tarjeta.Etapa is null && tarjeta.Patron == "*.pdf" ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                tarjeta.EnCarpeta = Directory.Exists(tarjeta.Ruta) ? Directory.EnumerateFiles(tarjeta.Ruta, tarjeta.Patron, opcion).Count() : 0;
            }
            catch (IOException)
            {
            }
        }
    }

    private void ActualizarEstadoXsd()
    {
        var hay = EsquemasDgi.EstanDisponibles(configuracion.CarpetaXsd);
        vista.FaltanXsd = !hay;
        vista.EstadoXsd = hay
            ? $"XSD de DGI listos ({LeerVersionXsd()}) en {configuracion.CarpetaXsd}"
            : $"Faltan los XSD de DGI: tocá «Descargar XSD de DGI» o copialos en {configuracion.CarpetaXsd}";
        if (hay)
        {
            foreach (var tarjeta in vista.Carpetas.Where(c => c.UltimoError.StartsWith("Faltan los XSD", StringComparison.Ordinal)))
                tarjeta.UltimoError = "";
        }
    }

    private string LeerVersionXsd()
    {
        var archivo = Path.Combine(configuracion.CarpetaXsd, "version.txt");
        return File.Exists(archivo) ? File.ReadAllText(archivo).Trim() : "versión desconocida";
    }

    private async Task<bool> DescargarXsdAsync()
    {
        vista.Ocupado = true;
        botonXsd.IsEnabled = botonDemo.IsEnabled = false;
        try
        {
            vista.EstadoXsd = "Descargando los XSD oficiales de DGI…";
            await EsquemasDgi.DescargarAsync(configuracion.CarpetaXsd);
            vista.Registrar(new EventoVista(DateTime.Now.ToString("HH:mm:ss"), "XSD de DGI", "", $"Descargados v{EsquemasDgi.Version} desde el portal de e-Factura.", true));
            return true;
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or InvalidOperationException or InvalidDataException)
        {
            await Mostrar("No se pudieron descargar los XSD",
                $"{ex.Message}\n\nPodés bajar el zip a mano desde {EsquemasDgi.UrlDescarga} y copiar los .xsd en:\n{configuracion.CarpetaXsd}");
            return false;
        }
        finally
        {
            vista.Ocupado = false;
            botonXsd.IsEnabled = botonDemo.IsEnabled = true;
            ActualizarEstadoXsd();
            vigilante?.RevisarCarpetas();
        }
    }

    private static Task Mostrar(string titulo, string texto) =>
        new MessageBox { Title = titulo, Content = texto, CloseButtonText = "Entendido" }.ShowDialogAsync();

    private async void DescargarXsd_Click(object sender, RoutedEventArgs e) => await DescargarXsdAsync();

    private async void Demo_Click(object sender, RoutedEventArgs e)
    {
        if (!EsquemasDgi.EstanDisponibles(configuracion.CarpetaXsd) && !await DescargarXsdAsync())
            return;
        var cantidad = EjemplosDemo.CopiarA(configuracion.RutaEntrada);
        vista.Registrar(new EventoVista(DateTime.Now.ToString("HH:mm:ss"), "Modo demo", "", $"Se copiaron {cantidad} comprobantes de ejemplo a {configuracion.CarpetaEntrada}.", true));
        if (!vista.EnMarcha)
            Iniciar();
    }

    private void Marcha_Click(object sender, RoutedEventArgs e)
    {
        if (vista.EnMarcha)
            Pausar();
        else
            Iniciar();
    }

    private void Revisar_Click(object sender, RoutedEventArgs e)
    {
        vigilante?.RevisarCarpetas();
        ActualizarEstadoXsd();
        ContarArchivos();
    }

    private void CambiarRaiz_Click(object sender, RoutedEventArgs e)
    {
        var dialogo = new OpenFolderDialog { Title = "Elegí la carpeta raíz del facturador", InitialDirectory = configuracion.CarpetaRaiz };
        if (dialogo.ShowDialog(this) != true)
            return;
        var estabaEnMarcha = vista.EnMarcha;
        Pausar();
        configuracion.CarpetaRaiz = dialogo.FolderName;
        Cargar(configuracion);
        if (estabaEnMarcha)
            Iniciar();
    }

    private void AbrirRaiz_Click(object sender, RoutedEventArgs e) => Abrir(configuracion.CarpetaRaiz);

    private void AbrirCarpeta_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string ruta })
            Abrir(ruta);
    }

    private static void Abrir(string ruta)
    {
        Directory.CreateDirectory(ruta);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ruta}\"") { UseShellExecute = true });
    }
}
