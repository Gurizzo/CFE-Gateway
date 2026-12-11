using System.Globalization;
using System.Xml.Linq;

namespace FacturadorCfe.Nucleo;

public sealed record ItemCfe(int Numero, int IndFact, string Nombre, string? Descripcion, decimal Cantidad, string Unidad,
    decimal PrecioUnitario, decimal? DescuentoPct, decimal MontoItem);

/// <summary>Lo que se necesita de un CFE ya armado para enviarlo y para su representación impresa.</summary>
public sealed record DatosCfe
{
    public required IdentificadorCfe Id { get; init; }
    public required DateTimeOffset TmstFirma { get; init; }
    public required bool Credito { get; init; }
    public DateOnly? Vencimiento { get; init; }
    public bool MontosBrutos { get; init; }

    public required string RucEmisor { get; init; }
    public required string RazonSocialEmisor { get; init; }
    public string? NombreComercial { get; init; }
    public required string DomicilioFiscal { get; init; }
    public required string CiudadEmisor { get; init; }
    public required string DepartamentoEmisor { get; init; }

    public int? TipoDocReceptor { get; init; }
    public string? PaisReceptor { get; init; }
    public string? DocReceptor { get; init; }
    public string? RazonSocialReceptor { get; init; }
    public string? DireccionReceptor { get; init; }
    public string? CiudadReceptor { get; init; }
    public string? DepartamentoReceptor { get; init; }

    public required string Moneda { get; init; }
    public decimal? TipoCambio { get; init; }
    public decimal NoGravado { get; init; }
    public decimal NetoMinima { get; init; }
    public decimal NetoBasica { get; init; }
    public decimal IvaMinima { get; init; }
    public decimal IvaBasica { get; init; }
    public decimal MontoTotal { get; init; }
    public decimal MontoAPagar { get; init; }

    public required IReadOnlyList<ItemCfe> Items { get; init; }

    public long NumeroCae { get; init; }
    public int CaeDesde { get; init; }
    public int CaeHasta { get; init; }
    public DateOnly CaeVencimiento { get; init; }

    /// <summary>DigestValue de la firma (null si el CFE no está firmado).</summary>
    public string? Digest { get; init; }
}

public static class LectorCfe
{
    private static readonly XNamespace Ns = GeneradorXmlCfe.Ns;
    private static readonly XNamespace Ds = FirmadorCfe.NsFirma;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static DatosCfe Leer(string ruta) => Leer(XDocument.Load(ruta));

    public static DatosCfe Leer(XDocument documento)
    {
        var raiz = documento.Root ?? throw new InvalidOperationException("XML vacío.");
        var cfe = raiz.Elements().FirstOrDefault(e => e.Name.Namespace == Ns)
                  ?? throw new InvalidOperationException("No se encontró eTck/eFact dentro de CFE.");
        var encabezado = cfe.Element(Ns + "Encabezado")!;
        var idDoc = encabezado.Element(Ns + "IdDoc")!;
        var emisor = encabezado.Element(Ns + "Emisor")!;
        var receptor = encabezado.Element(Ns + "Receptor");
        var totales = encabezado.Element(Ns + "Totales")!;
        var cae = cfe.Element(Ns + "CAEData")!;

        return new DatosCfe
        {
            Id = new IdentificadorCfe(
                int.Parse(Texto(idDoc, "TipoCFE")!, Inv),
                Texto(idDoc, "Serie")!,
                int.Parse(Texto(idDoc, "Nro")!, Inv),
                DateOnly.ParseExact(Texto(idDoc, "FchEmis")!, "yyyy-MM-dd", Inv)),
            TmstFirma = DateTimeOffset.Parse(Texto(cfe, "TmstFirma")!, Inv),
            Credito = Texto(idDoc, "FmaPago") == "2",
            Vencimiento = Texto(idDoc, "FchVenc") is { } v ? DateOnly.ParseExact(v, "yyyy-MM-dd", Inv) : null,
            MontosBrutos = Texto(idDoc, "MntBruto") == "1",
            RucEmisor = Texto(emisor, "RUCEmisor")!,
            RazonSocialEmisor = Texto(emisor, "RznSoc")!,
            NombreComercial = Texto(emisor, "NomComercial"),
            DomicilioFiscal = Texto(emisor, "DomFiscal")!,
            CiudadEmisor = Texto(emisor, "Ciudad")!,
            DepartamentoEmisor = Texto(emisor, "Departamento")!,
            TipoDocReceptor = receptor is null ? null : int.Parse(Texto(receptor, "TipoDocRecep") ?? "4", Inv),
            PaisReceptor = Texto(receptor, "CodPaisRecep"),
            DocReceptor = Texto(receptor, "DocRecep") ?? Texto(receptor, "DocRecepExt"),
            RazonSocialReceptor = Texto(receptor, "RznSocRecep"),
            DireccionReceptor = Texto(receptor, "DirRecep"),
            CiudadReceptor = Texto(receptor, "CiudadRecep"),
            DepartamentoReceptor = Texto(receptor, "DeptoRecep"),
            Moneda = Texto(totales, "TpoMoneda")!,
            TipoCambio = Numero(totales, "TpoCambio"),
            NoGravado = Numero(totales, "MntNoGrv") ?? 0,
            NetoMinima = Numero(totales, "MntNetoIvaTasaMin") ?? 0,
            NetoBasica = Numero(totales, "MntNetoIVATasaBasica") ?? 0,
            IvaMinima = Numero(totales, "MntIVATasaMin") ?? 0,
            IvaBasica = Numero(totales, "MntIVATasaBasica") ?? 0,
            MontoTotal = Numero(totales, "MntTotal") ?? 0,
            MontoAPagar = Numero(totales, "MntPagar") ?? 0,
            Items = cfe.Element(Ns + "Detalle")!.Elements(Ns + "Item").Select(i => new ItemCfe(
                int.Parse(Texto(i, "NroLinDet")!, Inv),
                int.Parse(Texto(i, "IndFact")!, Inv),
                Texto(i, "NomItem")!,
                Texto(i, "DscItem"),
                Numero(i, "Cantidad") ?? 0,
                Texto(i, "UniMed")!,
                Numero(i, "PrecioUnitario") ?? 0,
                Numero(i, "DescuentoPct"),
                Numero(i, "MontoItem") ?? 0)).ToList(),
            NumeroCae = long.Parse(Texto(cae, "CAE_ID")!, Inv),
            CaeDesde = int.Parse(Texto(cae, "DNro")!, Inv),
            CaeHasta = int.Parse(Texto(cae, "HNro")!, Inv),
            CaeVencimiento = DateOnly.ParseExact(Texto(cae, "FecVenc")!, "yyyy-MM-dd", Inv),
            Digest = raiz.Element(Ds + "Signature")?.Element(Ds + "SignedInfo")?.Element(Ds + "Reference")?.Element(Ds + "DigestValue")?.Value,
        };
    }

    private static string? Texto(XElement? padre, string nombre) => padre?.Element(Ns + nombre)?.Value;

    private static decimal? Numero(XElement? padre, string nombre) =>
        Texto(padre, nombre) is { } t ? decimal.Parse(t, NumberStyles.Number, Inv) : null;
}
