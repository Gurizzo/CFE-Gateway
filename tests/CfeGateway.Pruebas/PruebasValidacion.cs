using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using CfeGateway.Nucleo;
using CfeGateway.Nucleo.Entradas;

namespace CfeGateway.Pruebas;

/// <summary>XML de prueba para la carpeta de validación y POST /validar.</summary>
public static class XmlDePrueba
{
    /// <summary>Hace de certificado de prueba "de esta instalación" en las pruebas de validación.</summary>
    public static readonly X509Certificate2 Certificado = CertificadoDePrueba.Crear();
    public static string HuellaLocal => CertificadoDePrueba.Huella(Certificado);

    public static string SinFirma()
    {
        var (doc, _) = GeneradorXmlCfe.Generar(Datos.EFactura(), Datos.Constancia(111), 1, Datos.Momento);
        return doc.Declaration + doc.ToString(SaveOptions.DisableFormatting);
    }

    public static string Firmado() => FirmadoCon(Certificado);

    public static string FirmadoCon(X509Certificate2 certificado)
    {
        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml(SinFirma());
        FirmadorCfe.Firmar(xml, certificado, Datos.Momento);
        return xml.OuterXml;
    }

    /// <summary>
    /// Firma envuelta (signature wrapping): una firma criptográficamente correcta, pero que solo cubre un
    /// ds:Object con Id; el comprobante queda sin proteger y se puede cambiar.
    /// </summary>
    public static string FirmaEnvuelta()
    {
        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml(SinFirma());
        var firmado = new SignedXml(xml) { SigningKey = Certificado.GetRSAPrivateKey() };
        firmado.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
        firmado.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        var contenido = new XmlDocument();
        contenido.LoadXml("<Inocente xmlns=\"urn:ejemplo\">nada</Inocente>");
        firmado.AddObject(new DataObject { Id = "datos", Data = contenido.ChildNodes });
        var referencia = new Reference("#datos") { DigestMethod = SignedXml.XmlDsigSHA256Url };
        referencia.AddTransform(new XmlDsigC14NTransform());
        firmado.AddReference(referencia);
        firmado.KeyInfo = new KeyInfo();
        firmado.KeyInfo.AddClause(new KeyInfoX509Data(Certificado));
        firmado.ComputeSignature();
        xml.DocumentElement!.AppendChild(xml.ImportNode(firmado.GetXml(), deep: true));
        // Después de "firmar", se cambia el monto: la firma envuelta no lo cubre.
        return System.Text.RegularExpressions.Regex.Replace(xml.OuterXml, "<MntPagar>[^<]+</MntPagar>", "<MntPagar>1.00</MntPagar>");
    }

    /// <summary>Firmado y después tocado: cambia el monto a pagar.</summary>
    public static string FirmaAlterada()
    {
        var firmado = Firmado();
        var alterado = System.Text.RegularExpressions.Regex.Replace(firmado, "<MntPagar>[^<]+</MntPagar>", "<MntPagar>1.00</MntPagar>");
        Assert.NotEqual(firmado, alterado);
        return alterado;
    }

    /// <summary>Firmado pero con un campo que no respeta el XSD (DomFiscal de más de 70 caracteres): firma correcta, XSD no.</summary>
    public static string XsdInvalidoFirmado()
    {
        var (doc, _) = GeneradorXmlCfe.Generar(Datos.EFactura(), Datos.Constancia(111), 1, Datos.Momento);
        var ns = doc.Root!.Name.Namespace;
        doc.Descendants(ns + "DomFiscal").First().Value = new string('X', 90);
        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml(doc.Declaration + doc.ToString(SaveOptions.DisableFormatting));
        FirmadorCfe.Firmar(xml, Certificado, Datos.Momento);
        return xml.OuterXml;
    }
}

public class PruebasInformeDeValidacion
{
    private static InformeDeValidacion Validar(string xml)
    {
        using var flujo = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
        return ValidadorDeXml.Validar(flujo, "prueba.xml", EsquemasDgi.Cargar(EsquemasDePrueba.Carpeta), Datos.Momento, XmlDePrueba.HuellaLocal);
    }

    [Fact]
    public void XmlFirmadoEsValidoYDiceConQueCertificado()
    {
        var informe = Validar(XmlDePrueba.Firmado());
        Assert.True(informe.EsValido, string.Join("\n", informe.ErroresXsd));
        Assert.True(informe.CumpleXsd);
        Assert.True(informe.Firma.Valida);
        Assert.NotNull(informe.Firma.Certificado);
        Assert.Equal(CertificadoDePrueba.Sujeto, informe.Firma.Certificado!.Sujeto);
        Assert.True(informe.Firma.Certificado.Autofirmado);
        Assert.True(informe.Firma.Certificado.EsCertificadoDePrueba);
        Assert.Equal(64, informe.Firma.Certificado.HuellaSha256.Length);
        Assert.Equal(111, informe.Comprobante!.Tipo);
        Assert.Equal(6, informe.Comprobante.CodigoSeguridad!.Length);
        Assert.StartsWith("VÁLIDO", informe.Conclusion);
    }

    [Fact]
    public void FirmaEnvueltaSeRechazaPorFormatoNoAdmitido()
    {
        var xml = XmlDePrueba.FirmaEnvuelta();
        var documento = new XmlDocument { PreserveWhitespace = true };
        documento.LoadXml(xml);
        Assert.NotNull(FirmadorCfe.RevisarFormaDeFirma(documento));
        Assert.False(FirmadorCfe.Verificar(documento, out _));

        var informe = Validar(xml);
        Assert.True(informe.Firma.Presente);
        Assert.False(informe.Firma.Valida);
        Assert.True(informe.Firma.FormatoNoAdmitido);
        Assert.False(informe.EsValido);
        Assert.Contains("formato no admitido", informe.Conclusion);
    }

    [Fact]
    public void FirmaQueNoEsElUltimoElementoSeRechaza()
    {
        var documento = new XmlDocument { PreserveWhitespace = true };
        documento.LoadXml(XmlDePrueba.Firmado());
        documento.DocumentElement!.AppendChild(documento.CreateElement("Extra", documento.DocumentElement.NamespaceURI));
        Assert.Contains("último", FirmadorCfe.RevisarFormaDeFirma(documento));
    }

    [Fact]
    public void LaFirmaDelGatewayTieneLaFormaAdmitida()
    {
        var documento = new XmlDocument { PreserveWhitespace = true };
        documento.LoadXml(XmlDePrueba.Firmado());
        Assert.Null(FirmadorCfe.RevisarFormaDeFirma(documento));
    }

    [Fact]
    public void UnCertificadoAjenoConElMismoSubjectNoPasaPorDePrueba()
    {
        using var rsa = RSA.Create(2048);
        var pedido = new CertificateRequest(CertificadoDePrueba.Sujeto, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var ajeno = pedido.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));

        var informe = Validar(XmlDePrueba.FirmadoCon(ajeno));
        Assert.True(informe.Firma.Valida);
        Assert.Equal(CertificadoDePrueba.Sujeto, informe.Firma.Certificado!.Sujeto);
        Assert.False(informe.Firma.Certificado.EsCertificadoDePrueba);
        Assert.True(informe.Firma.Certificado.SujetoDiceSerDePrueba);
        Assert.Contains("NO es el certificado de este gateway", informe.ComoTexto());
    }

    [Fact]
    public void XsdInvalidoSeInformaAunqueLaFirmaSeaCorrecta()
    {
        var informe = Validar(XmlDePrueba.XsdInvalidoFirmado());
        Assert.False(informe.CumpleXsd);
        Assert.True(informe.Firma.Valida);
        Assert.False(informe.EsValido);
        Assert.Contains(informe.ErroresXsd, e => e.Contains("DomFiscal", StringComparison.Ordinal));
    }

    [Fact]
    public void FirmaAlteradaNoEsValida()
    {
        var informe = Validar(XmlDePrueba.FirmaAlterada());
        Assert.True(informe.Firma.Presente);
        Assert.False(informe.Firma.Valida);
        Assert.NotNull(informe.Firma.Certificado);
        Assert.False(informe.EsValido);
        Assert.Contains("modificó", informe.Conclusion);
    }

    [Fact]
    public void SinFirmaNoEsValidoYElXsdLaReclama()
    {
        var informe = Validar(XmlDePrueba.SinFirma());
        Assert.False(informe.Firma.Presente);
        Assert.False(informe.CumpleXsd);
        Assert.Contains(informe.ErroresXsd, e => e.Contains("Signature", StringComparison.Ordinal));
        Assert.Contains("no tiene firma", informe.Conclusion);
    }

    [Fact]
    public void XmlMalFormadoYConDtdSeRechazanSinProcesarEntidades()
    {
        var roto = Validar("<CFE><sin-cerrar>");
        Assert.False(roto.BienFormado);

        var conDtd = Validar("<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY x \"y\">]><a>&x;</a>");
        Assert.False(conDtd.BienFormado);
        Assert.Contains("DTD", conDtd.ErroresXsd[0]);
    }

    [Fact]
    public void LaCarpetaValidarEscribeInformesSinMoverNiArchivarElXml()
    {
        using var carpeta = new CarpetaTemporal();
        var configuracion = carpeta.Configuracion();
        configuracion.CrearCarpetas();
        var casos = new Dictionary<string, string>
        {
            ["valido.xml"] = XmlDePrueba.Firmado(),
            ["xsd-invalido.xml"] = XmlDePrueba.XsdInvalidoFirmado(),
            ["alterado.xml"] = XmlDePrueba.FirmaAlterada(),
            ["sin-firma.xml"] = XmlDePrueba.SinFirma(),
        };
        foreach (var (nombre, xml) in casos)
            File.WriteAllText(Path.Combine(configuracion.RutaValidacion, nombre), xml);

        using var vigilante = new VigilanteDeValidacion(configuracion, () => Datos.Momento);
        Assert.Equal(4, vigilante.Revisar());
        Assert.Equal(0, vigilante.Revisar()); // no se vuelve a informar lo que no cambió

        InformeDeValidacion Leer(string nombre)
        {
            var ruta = Path.Combine(configuracion.RutaValidacion, nombre);
            Assert.True(File.Exists(ruta), "El XML tiene que quedar donde estaba.");
            Assert.True(File.Exists(VigilanteDeValidacion.RutaInformeTexto(ruta)));
            var json = File.ReadAllText(VigilanteDeValidacion.RutaInformeJson(ruta));
            using var documento = JsonDocument.Parse(json);
            Assert.Equal(documento.RootElement.GetProperty("esValido").GetBoolean(), nombre == "valido.xml");
            return JsonSerializer.Deserialize<InformeDeValidacion>(json, VigilanteDeValidacion.OpcionesInforme)!;
        }

        Assert.True(Leer("valido.xml").Firma.Valida);
        Assert.False(Leer("xsd-invalido.xml").CumpleXsd);
        Assert.False(Leer("alterado.xml").Firma.Valida);
        Assert.False(Leer("sin-firma.xml").Firma.Presente);
        Assert.Contains("VÁLIDO: cumple", File.ReadAllText(VigilanteDeValidacion.RutaInformeTexto(Path.Combine(configuracion.RutaValidacion, "valido.xml"))));
        Assert.Empty(Directory.GetFiles(configuracion.RutaArchivo, "*", SearchOption.AllDirectories));
    }
}

public class PruebasAdaptadoresYSolicitudes
{
    [Fact]
    public void ElRegistroEligeElAdaptadorPorExtensionYContentType()
    {
        var registro = RegistroDeAdaptadores.PorDefecto;
        Assert.IsType<AdaptadorJson>(registro.PorExtension("cliente.JSON"));
        Assert.IsType<AdaptadorJson>(registro.PorTipoDeContenido("application/json; charset=utf-8"));
        Assert.Null(registro.PorExtension("planilla.csv"));
        Assert.Null(registro.PorTipoDeContenido("text/csv"));
        Assert.Null(registro.PorTipoDeContenido(null));
    }

    [Fact]
    public void UnAdaptadorNuevoSeSumaSinTocarElPipeline()
    {
        using var carpeta = new CarpetaTemporal();
        var configuracion = carpeta.Configuracion();
        var registro = new RegistroDeAdaptadores([new AdaptadorJson(), new AdaptadorDePrueba()]);
        var procesador = new ProcesadorDePipeline(configuracion, () => Datos.Momento, registro);
        var ruta = Path.Combine(configuracion.RutaEntrada, "pedido.prueba");
        File.WriteAllText(ruta, "e-ticket");

        Assert.True(procesador.EsDeEtapa(Etapa.Entrada, ruta));
        var resultado = procesador.Procesar(Etapa.Entrada, ruta);
        Assert.True(resultado.Exito, resultado.Mensaje);
        Assert.Equal("101-A-0000001", resultado.IdCfe);
    }

    private sealed class AdaptadorDePrueba : IAdaptadorDeEntrada
    {
        public string Formato => "prueba";
        public IReadOnlyList<string> Extensiones { get; } = [".prueba"];
        public IReadOnlyList<string> TiposDeContenido { get; } = ["text/x-prueba"];
        public Nucleo.Modelo.EntradaComprobante Leer(Stream contenido) => Datos.ETicket();
    }

    [Fact]
    public void LasSolicitudesSiguenElRecorridoYSobrevivenAUnReinicio()
    {
        using var carpeta = new CarpetaTemporal();
        var configuracion = carpeta.Configuracion();
        string idApi;
        using (var gateway = new Gateway(configuracion, () => Datos.Momento))
        {
            var json = System.Text.Encoding.UTF8.GetBytes(EjemplosDemo.Leer("02-e-factura-servicios.json"));
            idApi = gateway.Recibir(json, new AdaptadorJson(), "demo", "api").Id;
            File.WriteAllText(Path.Combine(configuracion.RutaEntrada, "dejado-en-carpeta.json"),
                JsonSerializer.Serialize(Datos.ETicket(), Nucleo.Modelo.EntradaComprobante.OpcionesJson));

            for (var vuelta = 0; vuelta < 6; vuelta++)
                foreach (var etapa in Enum.GetValues<Etapa>())
                    foreach (var archivo in Directory.GetFiles(gateway.Procesador.Carpeta(etapa)).Where(r => gateway.Procesador.EsDeEtapa(etapa, r)).Order())
                        gateway.Solicitudes.Anotar(gateway.Procesador.Procesar(etapa, archivo));
        }

        var registro = new RegistroDeSolicitudes(configuracion.RutaEstado, () => Datos.Momento);
        var deApi = registro.Obtener(idApi)!;
        Assert.Equal(EstadosSolicitud.Archivado, deApi.Estado);
        Assert.Equal("api", deApi.Canal);
        Assert.Equal("111-A-0000001", deApi.IdCfe);
        Assert.Equal(5, deApi.Historial.Count);
        Assert.True(File.Exists(deApi.Archivos["pdf"]));

        var deCarpeta = Assert.Single(registro.Ultimas(10), s => s.Canal == "carpetas");
        Assert.Equal(EstadosSolicitud.Archivado, deCarpeta.Estado);
        Assert.Equal("dejado-en-carpeta.json", deCarpeta.ArchivoEntrada);
    }
}
