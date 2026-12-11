using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;

namespace CfeGateway.Nucleo;

/// <summary>
/// Certificado de PRUEBA autofirmado que la app genera para la demo. No sirve ante DGI:
/// para emitir de verdad hace falta un certificado de una autoridad certificadora acreditada.
/// </summary>
public static class CertificadoDePrueba
{
    public const string NombreArchivo = "certificado-prueba.pfx";
    public const string Sujeto = "CN=CERTIFICADO DE PRUEBA - CFE-Gateway - SIN VALIDEZ, O=Empresa Ejemplo S.A. (SIMULACION), C=UY";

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

    /// <summary>Huella SHA-256 (hex) del certificado de prueba de esta instalación, o null si todavía no se creó.</summary>
    public static string? HuellaLocal(string carpetaEstado)
    {
        var ruta = Path.Combine(carpetaEstado, NombreArchivo);
        if (!File.Exists(ruta))
            return null;
        try
        {
            using var certificado = X509CertificateLoader.LoadPkcs12FromFile(ruta, null, X509KeyStorageFlags.EphemeralKeySet);
            return Huella(certificado);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public static string Huella(X509Certificate2 certificado) => Convert.ToHexString(certificado.GetCertHash(HashAlgorithmName.SHA256));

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
    public static bool Verificar(XmlDocument documento, out X509Certificate2? certificado) =>
        Verificar(documento, out certificado, out _);

    /// <summary>
    /// Igual que <see cref="Verificar(XmlDocument, out X509Certificate2?)"/>, pero antes exige la forma de firma de DGI
    /// (ver <see cref="RevisarFormaDeFirma"/>). Si la forma no es la admitida, devuelve false y el motivo.
    /// </summary>
    public static bool Verificar(XmlDocument documento, out X509Certificate2? certificado, out string? formatoNoAdmitido)
    {
        certificado = null;
        formatoNoAdmitido = RevisarFormaDeFirma(documento);
        if (formatoNoAdmitido is not null)
            return false;
        var firma = (XmlElement)documento.DocumentElement!.ChildNodes.OfType<XmlElement>().Last();
        var firmado = new SignedXml(documento);
        firmado.LoadXml(firma);
        certificado = firmado.KeyInfo?.OfType<KeyInfoX509Data>().SelectMany(d => d.Certificates!.Cast<X509Certificate2>()).FirstOrDefault();
        return certificado is not null && firmado.CheckSignature(certificado, verifySignatureOnly: true);
    }

    /// <summary>
    /// Revisa que la firma tenga exactamente la forma que usa DGI, para que no se pueda "envolver" otra firma
    /// (signature wrapping): una sola Signature, último hijo de la raíz; una sola Reference con URI="";
    /// transformadas enveloped + C14N; C14N en SignedInfo; RSA-SHA256 y SHA-256; ningún ds:Object.
    /// Devuelve null si está bien, o el motivo si no.
    /// </summary>
    public static string? RevisarFormaDeFirma(XmlDocument documento)
    {
        var raiz = documento.DocumentElement;
        if (raiz is null)
            return "El XML está vacío.";
        var firmas = documento.GetElementsByTagName("Signature", NsFirma);
        if (firmas.Count == 0)
            return "El XML no tiene <Signature>.";
        if (firmas.Count > 1)
            return "Hay más de una <Signature>.";
        var firma = (XmlElement)firmas[0]!;
        if (firma.ParentNode != raiz || raiz.ChildNodes.OfType<XmlElement>().Last() != firma)
            return "La <Signature> tiene que ser el último elemento de la raíz.";
        if (firma.GetElementsByTagName("Object", NsFirma).Count > 0)
            return "La firma trae <Object>, que DGI no usa.";

        var signedInfo = Hijos(firma, "SignedInfo");
        if (signedInfo.Count != 1)
            return "La firma tiene que tener un solo <SignedInfo>.";
        var info = signedInfo[0];
        if (Algoritmo(Hijos(info, "CanonicalizationMethod")) != SignedXml.XmlDsigC14NTransformUrl)
            return "La canonicalización de SignedInfo tiene que ser C14N.";
        if (Algoritmo(Hijos(info, "SignatureMethod")) != SignedXml.XmlDsigRSASHA256Url)
            return "El método de firma tiene que ser RSA-SHA256.";
        var referencias = Hijos(info, "Reference");
        if (referencias.Count != 1)
            return "La firma tiene que tener una sola <Reference>.";
        var referencia = referencias[0];
        if (!referencia.HasAttribute("URI") || referencia.GetAttribute("URI") != "")
            return "La <Reference> tiene que firmar el documento completo (URI=\"\").";
        if (Algoritmo(Hijos(referencia, "DigestMethod")) != SignedXml.XmlDsigSHA256Url)
            return "El resumen (DigestMethod) tiene que ser SHA-256.";
        var transformadas = Hijos(referencia, "Transforms").SelectMany(t => Hijos(t, "Transform")).Select(t => t.GetAttribute("Algorithm")).ToList();
        if (!transformadas.SequenceEqual([SignedXml.XmlDsigEnvelopedSignatureTransformUrl, SignedXml.XmlDsigC14NTransformUrl]))
            return "Las transformadas tienen que ser exactamente enveloped + C14N.";
        return null;
    }

    private static List<XmlElement> Hijos(XmlElement padre, string nombre) =>
        padre.ChildNodes.OfType<XmlElement>().Where(e => e.LocalName == nombre && e.NamespaceURI == NsFirma).ToList();

    private static string? Algoritmo(List<XmlElement> elementos) =>
        elementos.Count == 1 ? elementos[0].GetAttribute("Algorithm") : null;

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
