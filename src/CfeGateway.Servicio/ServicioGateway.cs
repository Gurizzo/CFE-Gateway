using System.Security.Cryptography;
using CfeGateway.Nucleo;

namespace CfeGateway.Servicio;

/// <summary>
/// Dueño del <see cref="Gateway"/> en el servicio: carga la configuración, guarda la clave de administración
/// y permite cambiar la carpeta raíz sin reiniciar el proceso.
/// </summary>
public sealed class ServicioGateway : IDisposable
{
    private readonly ILogger<ServicioGateway> registro;
    private readonly Lock candado = new();
    private Gateway actual;

    public ServicioGateway(IConfiguration configuracion, ILogger<ServicioGateway> registro)
    {
        this.registro = registro;
        ArchivoConfiguracion = RutaDelArchivo(configuracion);
        var datos = ConfiguracionPipeline.CargarOCrear(ArchivoConfiguracion);
        actual = new Gateway(datos);
        ClaveAdministracion = LeerOCrearClaveAdmin(Path.GetDirectoryName(ArchivoConfiguracion)!);
        Urls = configuracion["urls"] is { Length: > 0 } urls ? urls : datos.UrlApi;
        ApiSoloLocal = ConfiguracionPipeline.EsSoloLocal(Urls);
        if (datos.Clientes.Any(c => c.EsDemo))
        {
            if (ApiSoloLocal)
                registro.LogWarning("Está activo el cliente de DEMO con la clave de ejemplo pública. Sacalo de {Archivo} antes de usar el gateway con datos reales.", ArchivoConfiguracion);
            else
                registro.LogWarning("La API escucha fuera de esta PC ({Urls}): se IGNORA el cliente de demo (su clave es pública) y se apagan Swagger y el documento OpenAPI.", Urls);
        }
        else if (!ApiSoloLocal)
            registro.LogInformation("La API escucha fuera de esta PC ({Urls}): Swagger y el documento OpenAPI quedan apagados.", Urls);
    }

    /// <summary>Direcciones donde escucha la API (--urls o UrlApi de la configuración).</summary>
    public string Urls { get; }

    /// <summary>La API solo escucha en esta PC. Si no, el cliente de demo no entra y no se publica Swagger.</summary>
    public bool ApiSoloLocal { get; }

    /// <summary>El cliente de demo se acepta: hay uno en la configuración y la API es solo local.</summary>
    public bool DemoHabilitado => ApiSoloLocal && Configuracion.Clientes.Any(c => c.EsDemo);

    /// <summary>Crea un cliente con clave al azar y lo guarda (solo el hash). Devuelve la clave en claro.</summary>
    public static string CrearCliente(string archivo, string nombre)
    {
        if (string.IsNullOrWhiteSpace(nombre))
            throw new ArgumentException("Falta el nombre del cliente.");
        var datos = ConfiguracionPipeline.CargarOCrear(archivo);
        if (datos.Clientes.Any(c => c.Nombre.Equals(nombre, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Ya existe un cliente llamado «{nombre}».");
        var (cliente, clave) = ClienteApi.Nuevo(nombre.Trim());
        datos.Clientes.Add(cliente);
        datos.Guardar(archivo);
        return clave;
    }

    /// <summary>Gateway:ArchivoConfiguracion (appsettings, línea de comandos) o el de por defecto.</summary>
    public static string RutaDelArchivo(IConfiguration configuracion) =>
        configuracion["Gateway:ArchivoConfiguracion"] is { Length: > 0 } ruta
            ? Path.GetFullPath(ruta)
            : ConfiguracionPipeline.ArchivoPorDefecto;

    public string ArchivoConfiguracion { get; }

    /// <summary>Clave para /admin. Vive en clave-admin.txt, al lado del archivo de configuración; la consola la lee de ahí.</summary>
    public string ClaveAdministracion { get; }

    public Gateway Actual
    {
        get { lock (candado) return actual; }
    }

    public ConfiguracionPipeline Configuracion => Actual.Configuracion;

    public void Iniciar() => Actual.Iniciar();

    public void Detener() => Actual.Detener();

    /// <summary>Cambia la carpeta raíz: detiene, guarda la configuración y arranca con las carpetas nuevas.</summary>
    public void CambiarRaiz(string carpetaRaiz)
    {
        lock (candado)
        {
            var estabaEnMarcha = actual.EnMarcha;
            var datos = actual.Configuracion;
            actual.Dispose();
            datos.CarpetaRaiz = Path.GetFullPath(carpetaRaiz);
            datos.Guardar(ArchivoConfiguracion);
            actual = new Gateway(datos);
            if (estabaEnMarcha)
                actual.Iniciar();
            registro.LogInformation("Carpeta raíz cambiada a {Raiz}.", datos.CarpetaRaiz);
        }
    }

    public const string NombreArchivoClaveAdmin = "clave-admin.txt";

    private static string LeerOCrearClaveAdmin(string carpeta)
    {
        var ruta = Path.Combine(carpeta, NombreArchivoClaveAdmin);
        if (File.Exists(ruta) && File.ReadAllText(ruta).Trim() is { Length: >= 32 } existente)
            return existente;
        CarpetaProtegida.Crear(carpeta);
        var clave = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        File.WriteAllText(ruta, clave);
        return clave;
    }

    public void Dispose() => Actual.Dispose();
}

/// <summary>Arranca y detiene el gateway con el host (consola o servicio de Windows).</summary>
public sealed class TrabajadorGateway(ServicioGateway servicio, ILogger<TrabajadorGateway> registro) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        var configuracion = servicio.Configuracion;
        registro.LogInformation("CFE-Gateway: carpeta raíz {Raiz}, configuración {Archivo}.", configuracion.CarpetaRaiz, servicio.ArchivoConfiguracion);
        servicio.Iniciar();
        if (!EsquemasDgi.EstanDisponibles(configuracion.CarpetaXsd))
        {
            registro.LogInformation("Faltan los XSD de DGI en {Carpeta}: se descargan del portal oficial.", configuracion.CarpetaXsd);
            try
            {
                await servicio.Actual.DescargarXsdAsync(token);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException)
            {
                registro.LogWarning("No se pudieron descargar los XSD ({Motivo}). Los comprobantes esperan en su carpeta hasta que estén.", ex.Message);
            }
        }
        try
        {
            await Task.Delay(Timeout.Infinite, token);
        }
        catch (OperationCanceledException)
        {
        }
        servicio.Detener();
    }
}
