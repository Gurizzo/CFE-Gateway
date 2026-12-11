using FacturadorCfe.Nucleo;
using FacturadorCfe.Nucleo.Modelo;

namespace FacturadorCfe.Pruebas;

/// <summary>Carpeta temporal que se borra al terminar la prueba.</summary>
public sealed class CarpetaTemporal : IDisposable
{
    public string Ruta { get; } = Path.Combine(Path.GetTempPath(), "facturador-cfe-pruebas", Guid.NewGuid().ToString("N"));

    public CarpetaTemporal() => Directory.CreateDirectory(Ruta);

    public ConfiguracionPipeline Configuracion() => new()
    {
        CarpetaRaiz = Ruta,
        CarpetaXsd = EsquemasDePrueba.Carpeta,
    };

    public void Dispose()
    {
        try { Directory.Delete(Ruta, recursive: true); }
        catch (IOException) { }
    }
}

/// <summary>
/// Los XSD de DGI no están en el repo: se descargan una vez del portal oficial a "xsd-dgi/" en la raíz
/// del repositorio (ignorada por git). También se puede indicar otra carpeta con FACTURADOR_CFE_XSD.
/// </summary>
public static class EsquemasDePrueba
{
    private static readonly Lazy<string> carpeta = new(Preparar);

    public static string Carpeta => carpeta.Value;

    private static string Preparar()
    {
        var destino = Environment.GetEnvironmentVariable("FACTURADOR_CFE_XSD") is { Length: > 0 } variable
            ? variable
            : Path.Combine(RaizDelRepo(), "xsd-dgi");
        if (!EsquemasDgi.EstanDisponibles(destino))
            EsquemasDgi.DescargarAsync(destino).GetAwaiter().GetResult();
        return destino;
    }

    private static string RaizDelRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FacturadorCfe.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("No se encontró FacturadorCfe.slnx.");
    }
}

public static class Datos
{
    public static readonly DateTimeOffset Momento = new(2026, 12, 11, 15, 30, 0, TimeSpan.FromHours(-3));

    public static EntradaEmisor Emisor() => new()
    {
        Rut = "210000000019",
        RazonSocial = "Empresa Ejemplo S.A.",
        NombreComercial = "Almacén Ejemplo",
        CodigoSucursal = 1,
        DomicilioFiscal = "Calle Ejemplo 1234",
        Ciudad = "Montevideo",
        Departamento = "Montevideo",
    };

    public static EntradaComprobante ETicket() => new()
    {
        TipoCfe = TiposCfe.ETicket,
        Fecha = new DateOnly(2026, 11, 28),
        PreciosIncluyenIva = true,
        Emisor = Emisor(),
        Lineas =
        [
            new() { Nombre = "Café en grano 500 g", Cantidad = 2, PrecioUnitario = 389.90m, Iva = "basica" },
            new() { Nombre = "Pan flauta", Cantidad = 3, PrecioUnitario = 45m, Iva = "minima" },
        ],
    };

    public static EntradaComprobante EFactura() => new()
    {
        TipoCfe = TiposCfe.EFactura,
        Fecha = new DateOnly(2026, 12, 5),
        FormaPago = "credito",
        Emisor = Emisor(),
        Receptor = new()
        {
            TipoDocumento = "rut",
            Documento = "210000010014",
            RazonSocial = "Cliente Ejemplo S.R.L.",
            Direccion = "Avenida Inventada 567",
            Ciudad = "Las Piedras",
            Departamento = "Canelones",
        },
        Lineas =
        [
            new() { Nombre = "Desarrollo de software", Cantidad = 12.5m, Unidad = "hr", PrecioUnitario = 1850m, Iva = "basica" },
            new() { Nombre = "Curso", Cantidad = 1, PrecioUnitario = 4500m, Iva = "exento" },
            new() { Nombre = "Libro técnico", Cantidad = 2, PrecioUnitario = 990m, Iva = "minima", DescuentoPorcentaje = 10 },
        ],
    };

    public static ConstanciaCae Constancia(int tipo) => new ConfiguracionPipeline().ConstanciaPara(tipo);
}
