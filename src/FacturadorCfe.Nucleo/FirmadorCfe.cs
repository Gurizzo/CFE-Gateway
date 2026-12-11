using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;

namespace FacturadorCfe.Nucleo;

/// <summary>
/// Certificado de PRUEBA autofirmado que la app genera para la demo. No sirve ante DGI:
/// para emitir de verdad hace falta un certificado de una autoridad certificadora acreditada.
/// </summary>
public static class CertificadoDePrueba
{
    public const string NombreArchivo = "certificado-prueba.pfx";
    public const string Sujeto = "CN=CERTIFICADO DE PRUEBA - Facturador CFE - SIN VALIDEZ, O=Empresa Ejemplo S.A. (SIMULACION), C=UY";

    /// <summary>Lo carga de la carpeta de estado o lo crea la primera vez.</summary>
    public static X509Certificate2 ObtenerOCrear(string carpetaEstado)
    {
        var ruta = Path.Combine(carpetaEstado, NombreArchivo);
        if (File.Exists(ruta))
            return X509CertificateLoader.LoadPkcs12FromFile(ruta, null, X509KeyStorageFlags.EphemeralKeySet);

        Directory.CreateDirectory(carpetaEstado);
        var pfx = CrearPfx();
        File.WriteAllBytes(ruta, pfx);
        return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.EphemeralKeySet);
    }

    public static X509Certificate2 Crear() =>
        X509CertificateLoader.LoadPkcs12(CrearPfx(), null, X509KeyStorageFlags.EphemeralKeySet);

    /// <summary>PKCS#12 sin contraseña: es un certificado de prueba que solo vive en la carpeta de estado local.</summary>
    private static byte[] CrearPfx()
    {
        using var rsa = RSA.Create(2048);
        var pedido = new CertificateRequest(Sujeto, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        pedido.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, critical: true));
        var desde = DateTimeOffset.UtcNow.AddDays(-1);
        using var certificado = pedido.CreateSelfSigned(desde, desde.AddYears(3));
        return certificado.Export(X509ContentType.Pkcs12);
    }
}

/// <summary>
/// Firma electrónica del CFE con XMLDSig: firma envuelta (enveloped) del documento completo
/// (Reference URI=""), canonicalización C14N, RSA-SHA256 y el certificado en KeyInfo/X509Data
/// con X509IssuerSerial, como pide el comentario de CFEType.xsd.
/// </summary>
public static class FirmadorCfe
{
    public const string NsFirma = SignedXml.XmlDsigNamespaceUrl;

    /// <summary>Firma el archivo en el lugar. Actualiza TmstFirma a la hora de la firma y devuelve el DigestValue.</summary>
    public static string FirmarArchivo(string ruta, X509Certificate2 certificado, DateTimeOffset momento)
    {
        var documento = Cargar(ruta);
        var digest = Firmar(documento, certificado, momento);
        Guardar(documento, ruta);
        return digest;
    }

    public static string Firmar(XmlDocument documento, X509Certificate2 certificado, DateTimeOffset momento)
    {
        var raiz = documento.DocumentElement ?? throw new InvalidOperationException("XML vacío.");
        foreach (var anterior in raiz.ChildNodes.OfType<XmlElement>().Where(EsFirma).ToList())
            raiz.RemoveChild(anterior);

        var espacios = new XmlNamespaceManager(documento.NameTable);
        espacios.AddNamespace("c", GeneradorXmlCfe.Ns.NamespaceName);
        var tmst = documento.SelectSingleNode("/c:CFE/*/c:TmstFirma", espacios)
                   ?? throw new InvalidOperationException("El CFE no tiene TmstFirma.");
        tmst.InnerText = HoraUruguay.FormatoDgi(momento);

        var clave = certificado.GetRSAPrivateKey() ?? throw new InvalidOperationException("El certificado no tiene clave privada RSA.");
        var firmado = new SignedXml(documento) { SigningKey = clave };
        firmado.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
        firmado.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;

        var referencia = new Reference("") { DigestMethod = SignedXml.XmlDsigSHA256Url };
        referencia.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        referencia.AddTransform(new XmlDsigC14NTransform());
        firmado.AddReference(referencia);

        var datosX509 = new KeyInfoX509Data(certificado);
        datosX509.AddIssuerSerial(certificado.Issuer, certificado.SerialNumber);
        firmado.KeyInfo = new KeyInfo();
        firmado.KeyInfo.AddClause(datosX509);

        firmado.ComputeSignature();
        raiz.AppendChild(documento.ImportNode(firmado.GetXml(), deep: true));
        return Convert.ToBase64String(referencia.DigestValue!);
    }

    /// <summary>Comprueba la firma con el certificado que trae el propio XML (no valida la cadena de confianza).</summary>
    public static bool Verificar(XmlDocument documento, out X509Certificate2? certificado)
    {
        certificado = null;
        var firma = documento.DocumentElement?.ChildNodes.OfType<XmlElement>().FirstOrDefault(EsFirma);
        if (firma is null)
            return false;
        var firmado = new SignedXml(documento);
        firmado.LoadXml(firma);
        certificado = firmado.KeyInfo?.OfType<KeyInfoX509Data>().SelectMany(d => d.Certificates!.Cast<X509Certificate2>()).FirstOrDefault();
        return certificado is not null && firmado.CheckSignature(certificado, verifySignatureOnly: true);
    }

    /// <summary>DigestValue de la firma: es el "código de seguridad" (hash SHA-2) de la representación impresa.</summary>
    public static string? LeerDigest(XmlDocument documento)
    {
        var espacios = new XmlNamespaceManager(documento.NameTable);
        espacios.AddNamespace("ds", NsFirma);
        return documento.SelectSingleNode("/*/ds:Signature/ds:SignedInfo/ds:Reference/ds:DigestValue", espacios)?.InnerText;
    }

    public static XmlDocument Cargar(string ruta)
    {
        var documento = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using var lector = XmlReader.Create(ruta, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        documento.Load(lector);
        return documento;
    }

    public static void Guardar(XmlDocument documento, string ruta)
    {
        // Sin reindentar: cualquier cambio de espacios después de firmar rompe la firma.
        using var escritor = XmlWriter.Create(ruta, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false });
        documento.Save(escritor);
    }

    private static bool EsFirma(XmlElement e) => e.LocalName == "Signature" && e.NamespaceURI == NsFirma;
}
