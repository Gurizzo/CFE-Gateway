using System.Xml;
using System.Xml.Linq;
using FacturadorCfe.Nucleo;
using FacturadorCfe.Nucleo.Modelo;

namespace FacturadorCfe.Pruebas;

public class PruebasGeneracion
{
    private static readonly XNamespace Ns = GeneradorXmlCfe.Ns;

    [Fact]
    public void ETicket_ConPreciosConIva()
    {
        var (doc, id) = GeneradorXmlCfe.Generar(Datos.ETicket(), Datos.Constancia(101), 7, Datos.Momento);

        Assert.Equal("101-A-0000007", id.NombreBase);
        var raiz = doc.Root!;
        Assert.Equal(Ns + "CFE", raiz.Name);
        Assert.Equal("1.0", raiz.Attribute("version")!.Value);
        var tck = raiz.Element(Ns + "eTck")!;
        Assert.Equal("2026-12-11T15:30:00-03:00", tck.Element(Ns + "TmstFirma")!.Value);
        var idDoc = tck.Element(Ns + "Encabezado")!.Element(Ns + "IdDoc")!;
        Assert.Equal("101", idDoc.Element(Ns + "TipoCFE")!.Value);
        Assert.Equal("A", idDoc.Element(Ns + "Serie")!.Value);
        Assert.Equal("7", idDoc.Element(Ns + "Nro")!.Value);
        Assert.Equal("2026-11-28", idDoc.Element(Ns + "FchEmis")!.Value);
        Assert.Equal("1", idDoc.Element(Ns + "MntBruto")!.Value);
        Assert.Equal("1", idDoc.Element(Ns + "FmaPago")!.Value);
        Assert.Null(tck.Element(Ns + "Encabezado")!.Element(Ns + "Receptor"));
        var totales = tck.Element(Ns + "Encabezado")!.Element(Ns + "Totales")!;
        Assert.Equal("914.80", totales.Element(Ns + "MntTotal")!.Value);
        Assert.Equal("22.000", totales.Element(Ns + "IVATasaBasica")!.Value);
        Assert.Equal("2", totales.Element(Ns + "CantLinDet")!.Value);
        Assert.Equal("90000000101", tck.Element(Ns + "CAEData")!.Element(Ns + "CAE_ID")!.Value);
        // Orden del XSD: Encabezado, Detalle, CAEData.
        Assert.Equal(["TmstFirma", "Encabezado", "Detalle", "CAEData"], tck.Elements().Select(e => e.Name.LocalName));
    }

    [Fact]
    public void EFactura_ConReceptorRutYDescuento()
    {
        var (doc, id) = GeneradorXmlCfe.Generar(Datos.EFactura(), Datos.Constancia(111), 1, Datos.Momento);

        Assert.Equal("111-A-0000001", id.NombreBase);
        var fact = doc.Root!.Element(Ns + "eFact")!;
        var encabezado = fact.Element(Ns + "Encabezado")!;
        Assert.Equal("2", encabezado.Element(Ns + "IdDoc")!.Element(Ns + "FmaPago")!.Value);
        Assert.Null(encabezado.Element(Ns + "IdDoc")!.Element(Ns + "MntBruto"));
        var receptor = encabezado.Element(Ns + "Receptor")!;
        Assert.Equal("2", receptor.Element(Ns + "TipoDocRecep")!.Value);
        Assert.Equal("UY", receptor.Element(Ns + "CodPaisRecep")!.Value);
        Assert.Equal("210000010014", receptor.Element(Ns + "DocRecep")!.Value);
        var totales = encabezado.Element(Ns + "Totales")!;
        Assert.Equal("4500.00", totales.Element(Ns + "MntNoGrv")!.Value);
        Assert.Equal("1782.00", totales.Element(Ns + "MntNetoIvaTasaMin")!.Value);
        Assert.Equal("178.20", totales.Element(Ns + "MntIVATasaMin")!.Value);
        Assert.Equal("34672.70", totales.Element(Ns + "MntPagar")!.Value);
        var libro = fact.Element(Ns + "Detalle")!.Elements(Ns + "Item").Last();
        Assert.Equal("2", libro.Element(Ns + "IndFact")!.Value);
        Assert.Equal("10.000", libro.Element(Ns + "DescuentoPct")!.Value);
        Assert.Equal("198.00", libro.Element(Ns + "DescuentoMonto")!.Value);
        Assert.Equal("1782.00", libro.Element(Ns + "MontoItem")!.Value);
    }

    [Fact]
    public void ETicketAExtranjeroUsaDocRecepExt()
    {
        var entrada = Datos.ETicket();
        entrada.Receptor = new() { TipoDocumento = "pasaporte", Pais = "AR", Documento = "AB123456" };
        var (doc, _) = GeneradorXmlCfe.Generar(entrada, Datos.Constancia(101), 1, Datos.Momento);
        Assert.Equal("AB123456", doc.Descendants(Ns + "DocRecepExt").Single().Value);
    }

    public static TheoryData<string, Action<EntradaComprobante>> Invalidos => new()
    {
        { "RUT del emisor", e => e.Emisor.Rut = "210000000018" },
        { "receptor con RUT", e => e.Receptor = null },
        { "receptor con RUT", e => e.Receptor!.Documento = "210000010015" },
        { "tipo de cambio", e => e.Moneda = "USD" },
        { "no coincide", e => e.TotalEsperado = 1m },
        { "no soportado", e => e.TipoCfe = 112 },
        { "vencimiento del CAE", e => e.Fecha = new DateOnly(2029, 1, 1) },
        { "Forma de pago", e => e.FormaPago = "trueque" },
        { "no tiene líneas", e => e.Lineas.Clear() },
    };

    [Theory]
    [MemberData(nameof(Invalidos))]
    public void EFacturaConDatosInvalidos(string fragmentoDelError, Action<EntradaComprobante> romper)
    {
        var entrada = Datos.EFactura();
        romper(entrada);
        var error = Assert.Throws<ErrorDeComprobante>(() => GeneradorXmlCfe.Generar(entrada, Datos.Constancia(111), 1, Datos.Momento));
        Assert.Contains(fragmentoDelError, error.Message);
    }

    [Fact]
    public void ETicketConCedulaInvalida()
    {
        var entrada = Datos.ETicket();
        entrada.Receptor = new() { TipoDocumento = "ci", Documento = "12345673" };
        Assert.Throws<ErrorDeComprobante>(() => GeneradorXmlCfe.Generar(entrada, Datos.Constancia(101), 1, Datos.Momento));
    }

    [Fact]
    public void LeeElJsonDeEntrada()
    {
        var entrada = EntradaComprobante.Leer(EjemplosDemo.Leer("02-e-factura-servicios.json"));
        Assert.Equal(111, entrada.TipoCfe);
        Assert.Equal(new DateOnly(2026, 12, 5), entrada.Fecha);
        Assert.Equal("Cliente Ejemplo S.R.L.", entrada.Receptor!.RazonSocial);
        Assert.Equal(3, entrada.Lineas.Count);
        Assert.Equal(34672.70m, entrada.TotalEsperado);
    }
}

public class PruebasValidacion
{
    private static readonly System.Xml.Schema.XmlSchemaSet Esquemas = EsquemasDgi.Cargar(EsquemasDePrueba.Carpeta);

    [Fact]
    public void EstanLosXsdOficiales()
    {
        Assert.True(EsquemasDgi.EstanDisponibles(EsquemasDePrueba.Carpeta));
        Assert.Contains(EsquemasDgi.Version, File.ReadAllText(Path.Combine(EsquemasDePrueba.Carpeta, "version.txt")));
    }

    [Theory]
    [InlineData(101)]
    [InlineData(111)]
    public void ElCfeGeneradoCumpleElXsd(int tipo)
    {
        var entrada = tipo == 101 ? Datos.ETicket() : Datos.EFactura();
        var (doc, _) = GeneradorXmlCfe.Generar(entrada, Datos.Constancia(tipo), 1, Datos.Momento);
        var resultado = ValidadorCfe.Validar(doc, Esquemas, exigirFirma: false);
        Assert.True(resultado.EsValido, resultado.Resumen);
    }

    [Fact]
    public void SinFirmaNoCumpleSiSeExigeLaFirma()
    {
        var (doc, _) = GeneradorXmlCfe.Generar(Datos.ETicket(), Datos.Constancia(101), 1, Datos.Momento);
        var resultado = ValidadorCfe.Validar(doc, Esquemas, exigirFirma: true);
        Assert.False(resultado.EsValido);
        Assert.Contains("Signature", resultado.Resumen);
    }

    [Fact]
    public void DomicilioDeMasDe70CaracteresNoCumple()
    {
        var entrada = Datos.ETicket();
        entrada.Emisor.DomicilioFiscal = new string('x', 71);
        var (doc, _) = GeneradorXmlCfe.Generar(entrada, Datos.Constancia(101), 1, Datos.Momento);
        var resultado = ValidadorCfe.Validar(doc, Esquemas, exigirFirma: false);
        Assert.False(resultado.EsValido);
        Assert.Contains("DomFiscal", resultado.Resumen);
    }

    [Fact]
    public void SerieEnMinusculaNoCumple()
    {
        var constancia = Datos.Constancia(111);
        constancia.Serie = "a";
        var (doc, _) = GeneradorXmlCfe.Generar(Datos.EFactura(), constancia, 1, Datos.Momento);
        Assert.False(ValidadorCfe.Validar(doc, Esquemas, exigirFirma: false).EsValido);
    }

    [Fact]
    public void ElementosFueraDeOrdenNoCumplen()
    {
        var (doc, _) = GeneradorXmlCfe.Generar(Datos.EFactura(), Datos.Constancia(111), 1, Datos.Momento);
        var cae = doc.Descendants(GeneradorXmlCfe.Ns + "CAEData").Single();
        cae.Remove();
        doc.Descendants(GeneradorXmlCfe.Ns + "Encabezado").Single().AddBeforeSelf(cae);
        Assert.False(ValidadorCfe.Validar(doc, Esquemas, exigirFirma: false).EsValido);
    }

    [Fact]
    public void XmlMalFormadoNoCumple()
    {
        using var carpeta = new CarpetaTemporal();
        var ruta = Path.Combine(carpeta.Ruta, "roto.xml");
        File.WriteAllText(ruta, "<CFE><eTck>");
        var resultado = ValidadorCfe.ValidarArchivo(ruta, Esquemas, exigirFirma: false);
        Assert.False(resultado.EsValido);
        Assert.Contains("bien formado", resultado.Resumen);
    }
}

public class PruebasFirma
{
    private static XmlDocument DocumentoGenerado(int tipo = 111)
    {
        var entrada = tipo == 101 ? Datos.ETicket() : Datos.EFactura();
        var (doc, _) = GeneradorXmlCfe.Generar(entrada, Datos.Constancia(tipo), 1, Datos.Momento);
        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml(doc.Declaration + doc.ToString());
        return xml;
    }

    [Fact]
    public void LaFirmaGeneradaSeVerificaYCumpleElXsd()
    {
        using var certificado = CertificadoDePrueba.Crear();
        var doc = DocumentoGenerado();
        var firmadoA = new DateTimeOffset(2026, 12, 11, 16, 45, 10, TimeSpan.FromHours(-3));

        var digest = FirmadorCfe.Firmar(doc, certificado, firmadoA);

        Assert.Equal(44, digest.Length); // SHA-256 en base64
        Assert.True(FirmadorCfe.Verificar(doc, out var certificadoDelXml));
        Assert.Equal(certificado.Thumbprint, certificadoDelXml!.Thumbprint);
        Assert.Equal(digest, FirmadorCfe.LeerDigest(doc));
        Assert.Contains("2026-12-11T16:45:10-03:00", doc.OuterXml);

        var firma = doc.DocumentElement!.LastChild!;
        Assert.Equal("Signature", firma.LocalName);
        Assert.Contains("rsa-sha256", firma.OuterXml);
        Assert.Contains("X509IssuerSerial", firma.OuterXml);
        Assert.Contains("REC-xml-c14n-20010315", firma.OuterXml);

        var esquemas = EsquemasDgi.Cargar(EsquemasDePrueba.Carpeta);
        var resultado = ValidadorCfe.Validar(XDocument.Parse(doc.OuterXml), esquemas, exigirFirma: true);
        Assert.True(resultado.EsValido, resultado.Resumen);
    }

    [Fact]
    public void SiSeCambiaUnMontoLaFirmaNoVerifica()
    {
        using var certificado = CertificadoDePrueba.Crear();
        var doc = DocumentoGenerado();
        FirmadorCfe.Firmar(doc, certificado, Datos.Momento);

        var total = doc.GetElementsByTagName("MntPagar", GeneradorXmlCfe.Ns.NamespaceName)[0]!;
        total.InnerText = "1.00";

        Assert.False(FirmadorCfe.Verificar(doc, out _));
    }

    [Fact]
    public void SobreviveGuardarYVolverACargar()
    {
        using var carpeta = new CarpetaTemporal();
        using var certificado = CertificadoDePrueba.Crear();
        var doc = DocumentoGenerado(101);
        FirmadorCfe.Firmar(doc, certificado, Datos.Momento);
        var ruta = Path.Combine(carpeta.Ruta, "firmado.xml");
        FirmadorCfe.Guardar(doc, ruta);

        Assert.True(FirmadorCfe.Verificar(FirmadorCfe.Cargar(ruta), out _));
    }

    [Fact]
    public void FirmarDosVecesReemplazaLaFirmaAnterior()
    {
        using var certificado = CertificadoDePrueba.Crear();
        var doc = DocumentoGenerado();
        FirmadorCfe.Firmar(doc, certificado, Datos.Momento);
        FirmadorCfe.Firmar(doc, certificado, Datos.Momento.AddMinutes(1));
        Assert.Single(doc.GetElementsByTagName("Signature", FirmadorCfe.NsFirma).Cast<XmlNode>());
        Assert.True(FirmadorCfe.Verificar(doc, out _));
    }

    [Fact]
    public void ElCertificadoDePruebaSeGuardaYSeReusa()
    {
        using var carpeta = new CarpetaTemporal();
        using var primero = CertificadoDePrueba.ObtenerOCrear(carpeta.Ruta);
        using var segundo = CertificadoDePrueba.ObtenerOCrear(carpeta.Ruta);
        Assert.Equal(primero.Thumbprint, segundo.Thumbprint);
        Assert.Contains("CERTIFICADO DE PRUEBA", primero.Subject);
        Assert.True(segundo.HasPrivateKey);
    }
}
