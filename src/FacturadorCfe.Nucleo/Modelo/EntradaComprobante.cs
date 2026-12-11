using System.Text.Json;
using System.Text.Json.Serialization;

namespace FacturadorCfe.Nucleo.Modelo;

/// <summary>
/// Un comprobante tal como llega en un .json a la carpeta de entrada.
/// El número del CFE no viene en el json: lo asigna la app desde el rango del CAE.
/// </summary>
public sealed class EntradaComprobante
{
    /// <summary>101 = e-Ticket, 111 = e-Factura.</summary>
    public int TipoCfe { get; set; }

    /// <summary>Fecha del comprobante (AAAA-MM-DD).</summary>
    public DateOnly Fecha { get; set; }

    /// <summary>"contado" o "credito".</summary>
    public string FormaPago { get; set; } = "contado";

    public DateOnly? FechaVencimiento { get; set; }

    /// <summary>Código ISO 4217 (UYU, USD…).</summary>
    public string Moneda { get; set; } = "UYU";

    /// <summary>Obligatorio si la moneda no es UYU.</summary>
    public decimal? TipoCambio { get; set; }

    /// <summary>true si los precios unitarios ya incluyen el IVA (MntBruto = 1).</summary>
    public bool PreciosIncluyenIva { get; set; }

    public EntradaEmisor Emisor { get; set; } = new();

    public EntradaReceptor? Receptor { get; set; }

    public List<EntradaLinea> Lineas { get; set; } = [];

    /// <summary>Opcional: si viene, la app comprueba que el total calculado coincida.</summary>
    public decimal? TotalEsperado { get; set; }

    public static readonly JsonSerializerOptions OpcionesJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static EntradaComprobante Leer(string json) =>
        JsonSerializer.Deserialize<EntradaComprobante>(json, OpcionesJson)
        ?? throw new ErrorDeComprobante("El archivo JSON está vacío.");
}

public sealed class EntradaEmisor
{
    public string Rut { get; set; } = "";
    public string RazonSocial { get; set; } = "";
    public string? NombreComercial { get; set; }
    /// <summary>Código de la sucursal en DGI (hasta 4 dígitos).</summary>
    public int CodigoSucursal { get; set; } = 1;
    public string DomicilioFiscal { get; set; } = "";
    public string Ciudad { get; set; } = "";
    public string Departamento { get; set; } = "";
}

public sealed class EntradaReceptor
{
    /// <summary>"rut", "ci", "otro", "pasaporte", "dni" o "nife".</summary>
    public string TipoDocumento { get; set; } = "rut";
    /// <summary>Código de país ISO 3166 de dos letras.</summary>
    public string Pais { get; set; } = "UY";
    public string Documento { get; set; } = "";
    public string? RazonSocial { get; set; }
    public string? Direccion { get; set; }
    public string? Ciudad { get; set; }
    public string? Departamento { get; set; }
}

public sealed class EntradaLinea
{
    public string Nombre { get; set; } = "";
    public string? Descripcion { get; set; }
    public decimal Cantidad { get; set; } = 1;
    /// <summary>Unidad de medida, hasta 4 caracteres ("N/A", "kg", "hr"…).</summary>
    public string Unidad { get; set; } = "N/A";
    public decimal PrecioUnitario { get; set; }
    /// <summary>"basica" (22 %), "minima" (10 %) o "exento".</summary>
    public string Iva { get; set; } = "basica";
    public decimal? DescuentoPorcentaje { get; set; }
}

/// <summary>Error de datos de un comprobante: se informa en la carpeta de errores.</summary>
public sealed class ErrorDeComprobante(string mensaje) : Exception(mensaje);
