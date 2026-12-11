using System.Text.Json;
using FacturadorCfe.Nucleo.Modelo;

namespace FacturadorCfe.Nucleo;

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

    public static string CarpetaRaizPorDefecto =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Facturador-CFE");

    public static string CarpetaDatosApp =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FacturadorCFE");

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

    public void CrearCarpetas()
    {
        foreach (var ruta in new[] { RutaEntrada, RutaValidar, RutaFirmar, RutaEnviar, RutaPdf, RutaErrores, RutaArchivo, RutaEstado })
            Directory.CreateDirectory(ruta);
    }

    public ConstanciaCae ConstanciaPara(int tipoCfe) =>
        Constancias.FirstOrDefault(c => c.TipoCfe == tipoCfe)
        ?? throw new ErrorDeComprobante($"No hay CAE configurado para el tipo {tipoCfe}.");

    public static ConfiguracionPipeline Cargar(string archivo)
    {
        if (!File.Exists(archivo))
            return new ConfiguracionPipeline();
        return JsonSerializer.Deserialize<ConfiguracionPipeline>(File.ReadAllText(archivo), EntradaComprobante.OpcionesJson)
               ?? new ConfiguracionPipeline();
    }

    public void Guardar(string archivo)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
        File.WriteAllText(archivo, JsonSerializer.Serialize(this, EntradaComprobante.OpcionesJson));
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
