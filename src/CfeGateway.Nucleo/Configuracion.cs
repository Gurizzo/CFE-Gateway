using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CfeGateway.Nucleo.Modelo;

namespace CfeGateway.Nucleo;

/// <summary>
/// Constancia de Autorización para Emisión (CAE). En la vida real la otorga DGI por rango de
/// números; acá es SIMULADA y la app la inventa con un número de CAE que empieza con 9.
/// </summary>
public sealed class ConstanciaCae
{
    public int TipoCfe { get; set; }
    public string Serie { get; set; } = "A";
    /// <summary>Número de CAE (11 dígitos). Simulado.</summary>
    public long NumeroCae { get; set; }
    public int Desde { get; set; } = 1;
    public int Hasta { get; set; } = 9_999_999;
    public DateOnly Vencimiento { get; set; }
}

/// <summary>Carpetas del recorrido y datos simulados. Se guarda como JSON.</summary>
public sealed class ConfiguracionPipeline
{
    public string CarpetaRaiz { get; set; } = CarpetaRaizPorDefecto;

    // Cada carpeta puede ser un nombre (dentro de la raíz) o una ruta completa.
    public string CarpetaEntrada { get; set; } = "1-entrada";
    public string CarpetaValidar { get; set; } = "2-validar";
    public string CarpetaFirmar { get; set; } = "3-firmar";
    public string CarpetaEnviar { get; set; } = "4-enviar";
    public string CarpetaPdf { get; set; } = "5-pdf";
    public string CarpetaErrores { get; set; } = "errores";
    public string CarpetaArchivo { get; set; } = "archivo";
    public string CarpetaEstado { get; set; } = "estado";

    /// <summary>Carpeta de pruebas: se deja un XML y el servicio escribe al lado un informe (XSD y firma), sin procesarlo.</summary>
    public string CarpetaValidacion { get; set; } = "validar";

    /// <summary>Dirección donde escucha la API del servicio. Por defecto, solo esta PC.</summary>
    public string UrlApi { get; set; } = "http://localhost:5080";

    /// <summary>
    /// Clientes de la API, cada uno con su clave. Las claves reales van solo en este archivo (fuera del repositorio).
    /// La configuración inicial trae un cliente de DEMO con una clave de ejemplo pública.
    /// </summary>
    public List<ClienteApi> Clientes { get; set; } = [];

    /// <summary>Tamaño máximo de lo que se recibe (API y carpetas), en bytes.</summary>
    public long TamanioMaximoEntrada { get; set; } = 1_048_576;

    /// <summary>Dónde están (o se descargan) los XSD oficiales de DGI.</summary>
    public string CarpetaXsd { get; set; } = CarpetaXsdPorDefecto;

    /// <summary>Texto del pie: resolución DGI que habilita al emisor (inventada).</summary>
    public string ResolucionDgi { get; set; } = "Res. 0000/2026 (SIMULADA)";

    /// <summary>URL que va en el pie de los e-Ticket ("Puede verificar comprobante en …").</summary>
    public string SitioWebEmisor { get; set; } = "www.empresa-ejemplo.com.uy";

    /// <summary>El envío simulado rechaza (E06) los CFE por encima de este monto.</summary>
    public decimal MontoHabitualMaximo { get; set; } = 10_000_000m;

    public List<ConstanciaCae> Constancias { get; set; } =
    [
        new() { TipoCfe = TiposCfe.ETicket, Serie = "A", NumeroCae = 90000000101, Desde = 1, Hasta = 9_999_999, Vencimiento = new DateOnly(2028, 12, 31) },
        new() { TipoCfe = TiposCfe.EFactura, Serie = "A", NumeroCae = 90000000111, Desde = 1, Hasta = 9_999_999, Vencimiento = new DateOnly(2028, 12, 31) },
    ];

    /// <summary>Variable de entorno para usar otro archivo de configuración (desarrollo, pruebas, demo).</summary>
    public const string VariableArchivo = "CFE_GATEWAY_CONFIGURACION";

    /// <summary>%ProgramData%\CFE-Gateway: la comparten el servicio de Windows y la consola de administración.</summary>
    public static string CarpetaDatosApp =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CFE-Gateway");

    public static string CarpetaRaizPorDefecto => CarpetaDatosApp;

    /// <summary>Archivo de configuración: el de la variable CFE_GATEWAY_CONFIGURACION o %ProgramData%\CFE-Gateway\configuracion.json.</summary>
    public static string ArchivoPorDefecto =>
        Environment.GetEnvironmentVariable(VariableArchivo) is { Length: > 0 } ruta
            ? Path.GetFullPath(ruta)
            : Path.Combine(CarpetaDatosApp, "configuracion.json");

    public static string CarpetaXsdPorDefecto => Path.Combine(CarpetaDatosApp, "xsd-dgi");

    public string Ruta(string carpeta) => Path.IsPathRooted(carpeta) ? carpeta : Path.Combine(CarpetaRaiz, carpeta);

    public string RutaEntrada => Ruta(CarpetaEntrada);
    public string RutaValidar => Ruta(CarpetaValidar);
    public string RutaFirmar => Ruta(CarpetaFirmar);
    public string RutaEnviar => Ruta(CarpetaEnviar);
    public string RutaPdf => Ruta(CarpetaPdf);
    public string RutaErrores => Ruta(CarpetaErrores);
    public string RutaArchivo => Ruta(CarpetaArchivo);
    public string RutaEstado => Ruta(CarpetaEstado);
    public string RutaValidacion => Ruta(CarpetaValidacion);

    public void CrearCarpetas()
    {
        foreach (var ruta in new[] { RutaEntrada, RutaValidar, RutaFirmar, RutaEnviar, RutaPdf, RutaErrores, RutaArchivo, RutaEstado, RutaValidacion })
            Directory.CreateDirectory(ruta);
    }

    public ConstanciaCae ConstanciaPara(int tipoCfe) =>
        Constancias.FirstOrDefault(c => c.TipoCfe == tipoCfe)
        ?? throw new ErrorDeComprobante($"No hay CAE configurado para el tipo {tipoCfe}.");

    public static ConfiguracionPipeline Cargar(string archivo)
    {
        if (!File.Exists(archivo))
            return new ConfiguracionPipeline();
        var datos = JsonSerializer.Deserialize<ConfiguracionPipeline>(File.ReadAllText(archivo), EntradaComprobante.OpcionesJson)
                    ?? new ConfiguracionPipeline();
        // Configuraciones viejas con la clave en claro: se pasa a hash y se guarda.
        var migradas = 0;
        foreach (var cliente in datos.Clientes.Where(c => !string.IsNullOrEmpty(c.Clave)))
        {
            cliente.ClaveHash = ClienteApi.Hash(cliente.Clave!);
            cliente.Clave = null;
            migradas++;
        }
        if (migradas > 0)
        {
            try { datos.Guardar(archivo); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return datos;
    }

    /// <summary>
    /// true si todas las direcciones de <paramref name="urls"/> (separadas por ;) son de esta PC
    /// (localhost, 127.0.0.1, ::1). "+", "*", 0.0.0.0 o un nombre de red cuentan como "fuera de esta PC".
    /// </summary>
    public static bool EsSoloLocal(string urls)
    {
        var partes = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (partes.Length == 0)
            return false;
        foreach (var parte in partes)
        {
            var normalizada = parte.Replace("://+", "://comodin.invalid").Replace("://*", "://comodin.invalid");
            if (!Uri.TryCreate(normalizada, UriKind.Absolute, out var uri))
                return false;
            var local = uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                        || (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
            if (!local)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Lee la configuración; si el archivo no existe lo crea con valores por defecto y el cliente de demo,
    /// para que el servicio arranque listo para probar.
    /// </summary>
    public static ConfiguracionPipeline CargarOCrear(string archivo)
    {
        if (File.Exists(archivo))
            return Cargar(archivo);
        var nueva = new ConfiguracionPipeline { Clientes = [ClienteApi.Demo()] };
        nueva.Guardar(archivo);
        return nueva;
    }

    public void Guardar(string archivo)
    {
        CarpetaProtegida.Crear(Path.GetDirectoryName(Path.GetFullPath(archivo))!);
        File.WriteAllText(archivo, JsonSerializer.Serialize(this, EntradaComprobante.OpcionesJson));
    }
}

/// <summary>Un cliente que puede usar la API, identificado por su clave (cabecera X-Api-Key).</summary>
public sealed class ClienteApi
{
    /// <summary>Clave de la demo. Es PÚBLICA (está en el repositorio): no usarla fuera de una prueba.</summary>
    public const string ClaveDemo = "demo-clave-de-ejemplo-NO-USAR-EN-PRODUCCION";

    public string Nombre { get; set; } = "";

    /// <summary>SHA-256 (hex) de la clave. La clave en claro no se guarda: se muestra una sola vez al crear el cliente.</summary>
    public string ClaveHash { get; set; } = "";

    /// <summary>Solo para leer configuraciones viejas con la clave en claro; al cargar se pasa a <see cref="ClaveHash"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Clave { get; set; }

    public bool EsDemo { get; set; }

    public static string Hash(string clave) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(clave)));

    public static ClienteApi Demo() => new() { Nombre = "demo", ClaveHash = Hash(ClaveDemo), EsDemo = true };

    /// <summary>Cliente nuevo con una clave al azar. Devuelve la clave en claro para mostrarla una sola vez.</summary>
    public static (ClienteApi Cliente, string Clave) Nuevo(string nombre)
    {
        var clave = "cfe_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        return (new ClienteApi { Nombre = nombre, ClaveHash = Hash(clave) }, clave);
    }
}

/// <summary>Hora oficial de Uruguay (America/Montevideo).</summary>
public static class HoraUruguay
{
    private static readonly TimeZoneInfo Zona = BuscarZona();

    private static TimeZoneInfo BuscarZona()
    {
        foreach (var id in new[] { "America/Montevideo", "Montevideo Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("UY", TimeSpan.FromHours(-3), "Uruguay", "Uruguay");
    }

    public static DateTimeOffset Ahora() => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zona);

    public static DateOnly Hoy() => DateOnly.FromDateTime(Ahora().DateTime);

    /// <summary>Formato de FechaHoraType de DGI: AAAA-MM-DDTHH:MM:SS-03:00.</summary>
    public static string FormatoDgi(DateTimeOffset momento) => momento.ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);
}
