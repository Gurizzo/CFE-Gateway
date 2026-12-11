using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using CfeGateway.Nucleo.Modelo;

namespace CfeGateway.Nucleo;

public sealed record CertificadoInformado(
    string Sujeto, string Emisor, string NumeroSerie, string HuellaSha256,
    DateTimeOffset ValidoDesde, DateTimeOffset ValidoHasta, bool Autofirmado,
    // Solo si la huella coincide con el certificado de prueba de este gateway.
    bool EsCertificadoDePrueba,
    // El Subject dice "de prueba": cualquiera puede poner ese texto, no prueba nada.
    bool SujetoDiceSerDePrueba);

public sealed record FirmaInformada(bool Presente, bool Valida, string Detalle, CertificadoInformado? Certificado, bool FormatoNoAdmitido = false);

public sealed record ComprobanteInformado(int Tipo, string Serie, int Numero, string RucEmisor, string? CodigoSeguridad);

/// <summary>Resultado de revisar un XML: si cumple el XSD de DGI y si la firma XMLDSig es válida.</summary>
public sealed record InformeDeValidacion(
    string Archivo,
    DateTimeOffset Fecha,
    bool BienFormado,
    bool CumpleXsd,
    IReadOnlyList<string> ErroresXsd,
    FirmaInformada Firma,
    ComprobanteInformado? Comprobante)
{
    /// <summary>Válido = cumple el XSD y tiene una firma correcta.</summary>
    public bool EsValido => CumpleXsd && Firma.Valida;

    public string Conclusion => Firma.FormatoNoAdmitido
        ? $"NO VÁLIDO: firma con formato no admitido{(CumpleXsd ? "" : " y no cumple el XSD de DGI")}."
        : (CumpleXsd, Firma.Presente, Firma.Valida) switch
    {
        (true, _, true) => "VÁLIDO: cumple el XSD de DGI y la firma es correcta.",
        (_, false, _) => CumpleXsd ? "NO VÁLIDO: no tiene firma." : "NO VÁLIDO: no cumple el XSD de DGI y no tiene firma.",
        (true, true, false) => "NO VÁLIDO: la firma no es correcta (el XML se modificó después de firmar o la firma está dañada).",
        (false, true, true) => "NO VÁLIDO: la firma es correcta pero no cumple el XSD de DGI.",
        _ => "NO VÁLIDO: no cumple el XSD de DGI y la firma no es correcta.",
    };

    public string ComoTexto()
    {
        var texto = new StringBuilder()
            .AppendLine("INFORME DE VALIDACIÓN – CFE-Gateway")
            .AppendLine($"Archivo: {Archivo}")
            .AppendLine($"Fecha: {Fecha:dd/MM/yyyy HH:mm:ss}")
            .AppendLine()
            .AppendLine(Conclusion)
            .AppendLine();
        if (Comprobante is { } c)
            texto.AppendLine($"Comprobante: tipo {c.Tipo} ({TiposCfe.Nombre(c.Tipo)}), serie {c.Serie}, número {c.Numero}, RUC emisor {c.RucEmisor}")
                .AppendLine();
        texto.AppendLine($"XSD de DGI v{EsquemasDgi.Version}: {(CumpleXsd ? "cumple" : "NO cumple")}");
        foreach (var error in ErroresXsd)
            texto.AppendLine($"  - {error}");
        texto.AppendLine()
            .AppendLine($"Firma XMLDSig: {(Firma.Presente ? (Firma.Valida ? "válida" : "NO válida") : "no tiene")}")
            .AppendLine($"  {Firma.Detalle}");
        if (Firma.Certificado is { } cert)
        {
            texto.AppendLine($"  Certificado: {cert.Sujeto}")
                .AppendLine($"  Emitido por: {cert.Emisor}{(cert.Autofirmado ? " (autofirmado)" : "")}")
                .AppendLine($"  Número de serie: {cert.NumeroSerie}")
                .AppendLine($"  Huella SHA-256: {cert.HuellaSha256}")
                .AppendLine($"  Vigencia: {cert.ValidoDesde:dd/MM/yyyy} al {cert.ValidoHasta:dd/MM/yyyy}");
            if (cert.EsCertificadoDePrueba)
                texto.AppendLine("  Es el certificado de PRUEBA de este gateway (la huella coincide): sin validez ante DGI.");
            else if (cert.SujetoDiceSerDePrueba)
                texto.AppendLine("  El Subject dice ser de prueba, pero NO es el certificado de este gateway (la huella no coincide).");
        }
        texto.AppendLine()
            .AppendLine("La firma se comprueba con el certificado que trae el propio XML; no se revisa la cadena de confianza.");
        return texto.ToString();
    }
}

/// <summary>
/// Revisa un XML que manda alguien (carpeta "validar" o POST /validar) sin procesarlo ni archivarlo.
/// El XML se lee sin DTD ni recursos externos, porque viene de afuera.
/// </summary>
public static class ValidadorDeXml
{
    /// <param name="huellaDePrueba">Huella SHA-256 del certificado de prueba local (<see cref="CertificadoDePrueba.HuellaLocal"/>), si hay.</param>
    public static InformeDeValidacion Validar(Stream contenido, string nombre, XmlSchemaSet esquemas, DateTimeOffset momento, string? huellaDePrueba = null)
    {
        XmlDocument documento;
        try
        {
            documento = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            using var lector = XmlReader.Create(contenido, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 20_000_000,
            });
            documento.Load(lector);
        }
        catch (XmlException ex)
        {
            return new InformeDeValidacion(nombre, momento, false, false, [$"No es un XML bien formado: {ex.Message}"],
                new FirmaInformada(false, false, "No se pudo leer el XML.", null), null);
        }

        // Se valida el XSD completo: el CFE de DGI exige la firma.
        var xsd = ValidadorCfe.Validar(XDocument.Parse(documento.OuterXml, LoadOptions.SetLineInfo), esquemas, exigirFirma: true);
        return new InformeDeValidacion(nombre, momento, true, xsd.EsValido, xsd.Errores, RevisarFirma(documento, huellaDePrueba), LeerComprobante(documento));
    }

    public static InformeDeValidacion ValidarArchivo(string ruta, XmlSchemaSet esquemas, DateTimeOffset momento, string? huellaDePrueba = null)
    {
        using var flujo = File.OpenRead(ruta);
        return Validar(flujo, Path.GetFileName(ruta), esquemas, momento, huellaDePrueba);
    }

    private static FirmaInformada RevisarFirma(XmlDocument documento, string? huellaDePrueba)
    {
        var firmas = documento.GetElementsByTagName("Signature", FirmadorCfe.NsFirma).Count;
        if (firmas == 0)
            return new FirmaInformada(false, false, "El XML no tiene <ds:Signature>.", null);
        try
        {
            var valida = FirmadorCfe.Verificar(documento, out var certificado, out var formatoNoAdmitido);
            if (formatoNoAdmitido is not null)
                return new FirmaInformada(true, false, $"Firma con formato no admitido: {formatoNoAdmitido}", null, FormatoNoAdmitido: true);
            using (certificado)
            {
                var datos = certificado is null ? null : Describir(certificado, huellaDePrueba);
                if (certificado is null)
                    return new FirmaInformada(true, false, "La firma no trae el certificado (KeyInfo/X509Data) o no está donde la pide DGI.", null);
                return valida
                    ? new FirmaInformada(true, true, "La firma corresponde al contenido y al certificado incluido.", datos)
                    : new FirmaInformada(true, false, "La firma no corresponde al contenido: el XML se modificó después de firmar.", datos);
            }
        }
        catch (Exception ex) when (ex is CryptographicException or XmlException or InvalidOperationException)
        {
            return new FirmaInformada(true, false, $"No se pudo comprobar la firma: {ex.Message}", null);
        }
    }

    private static CertificadoInformado Describir(X509Certificate2 c, string? huellaDePrueba)
    {
        var huella = CertificadoDePrueba.Huella(c);
        return new(
            c.Subject, c.Issuer, c.SerialNumber, huella,
            new DateTimeOffset(c.NotBefore), new DateTimeOffset(c.NotAfter),
            c.SubjectName.RawData.AsSpan().SequenceEqual(c.IssuerName.RawData),
            huellaDePrueba is not null && string.Equals(huella, huellaDePrueba, StringComparison.OrdinalIgnoreCase),
            c.Subject.Contains("CERTIFICADO DE PRUEBA", StringComparison.OrdinalIgnoreCase));
    }

    private static ComprobanteInformado? LeerComprobante(XmlDocument documento)
    {
        try
        {
            var datos = LectorCfe.Leer(XDocument.Parse(documento.OuterXml));
            return new ComprobanteInformado(datos.Id.Tipo, datos.Id.Serie, datos.Id.Numero, datos.RucEmisor,
                datos.Digest is { Length: >= 6 } d ? d[..6] : null);
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>
/// Carpeta "validar": cada XML que aparece recibe al lado un .informe.txt y un .informe.json.
/// El XML no se mueve ni se archiva. Si se reemplaza el XML, se vuelve a informar.
/// </summary>
public sealed class VigilanteDeValidacion : IDisposable
{
    private readonly ConfiguracionPipeline configuracion;
    private readonly Func<DateTimeOffset> reloj;
    private readonly Lock candado = new();
    private FileSystemWatcher? vigilante;
    private Timer? revision;

    public event Action<InformeDeValidacion>? Informado;
    public event Action<string>? Aviso;

    public VigilanteDeValidacion(ConfiguracionPipeline configuracion, Func<DateTimeOffset>? reloj = null)
    {
        this.configuracion = configuracion;
        this.reloj = reloj ?? HoraUruguay.Ahora;
    }

    public static string RutaInformeTexto(string rutaXml) => rutaXml + ".informe.txt";
    public static string RutaInformeJson(string rutaXml) => rutaXml + ".informe.json";

    public void Iniciar()
    {
        Directory.CreateDirectory(configuracion.RutaValidacion);
        vigilante = new FileSystemWatcher(configuracion.RutaValidacion, "*.xml")
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
            EnableRaisingEvents = true,
        };
        vigilante.Created += (_, _) => Revisar();
        vigilante.Renamed += (_, _) => Revisar();
        vigilante.Changed += (_, _) => Revisar();
        revision = new Timer(_ => Revisar(), null, TimeSpan.Zero, TimeSpan.FromSeconds(5));
    }

    /// <summary>Informa los XML sin informe o con el informe más viejo que el XML.</summary>
    public int Revisar()
    {
        if (!candado.TryEnter())
            return 0; // ya hay una revisión en curso
        try
        {
            if (!Directory.Exists(configuracion.RutaValidacion))
                return 0;
            var informados = 0;
            foreach (var xml in Directory.EnumerateFiles(configuracion.RutaValidacion, "*.xml").Order())
            {
                var json = RutaInformeJson(xml);
                if (File.Exists(json) && File.GetLastWriteTimeUtc(json) >= File.GetLastWriteTimeUtc(xml))
                    continue;
                if (!VigilanteDePipeline.EsperarArchivoLibreAsync(xml, CancellationToken.None).GetAwaiter().GetResult())
                    continue;
                try
                {
                    var informe = Informar(xml);
                    informados++;
                    Informado?.Invoke(informe);
                }
                catch (FileNotFoundException ex) when (ex.Message.Contains("XSD", StringComparison.Ordinal))
                {
                    Aviso?.Invoke(ex.Message);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Aviso?.Invoke($"{Path.GetFileName(xml)}: {ex.Message}");
                }
            }
            return informados;
        }
        finally
        {
            candado.Exit();
        }
    }

    /// <summary>Escribe los dos informes al lado del XML.</summary>
    public InformeDeValidacion Informar(string rutaXml)
    {
        InformeDeValidacion informe;
        if (new FileInfo(rutaXml).Length > configuracion.TamanioMaximoEntrada)
            informe = new InformeDeValidacion(Path.GetFileName(rutaXml), reloj(), false, false,
                [$"El archivo supera el tamaño máximo ({configuracion.TamanioMaximoEntrada:N0} bytes)."],
                new FirmaInformada(false, false, "No se revisó.", null), null);
        else
            informe = ValidadorDeXml.ValidarArchivo(rutaXml, EsquemasDgi.Cargar(configuracion.CarpetaXsd), reloj(),
                CertificadoDePrueba.HuellaLocal(configuracion.RutaEstado));
        File.WriteAllText(RutaInformeTexto(rutaXml), informe.ComoTexto(), new UTF8Encoding(true));
        File.WriteAllText(RutaInformeJson(rutaXml), JsonSerializer.Serialize(informe, OpcionesInforme));
        return informe;
    }

    public static readonly JsonSerializerOptions OpcionesInforme = new(EntradaComprobante.OpcionesJson) { WriteIndented = true };

    public void Detener()
    {
        revision?.Dispose();
        revision = null;
        vigilante?.Dispose();
        vigilante = null;
    }

    public void Dispose() => Detener();
}
