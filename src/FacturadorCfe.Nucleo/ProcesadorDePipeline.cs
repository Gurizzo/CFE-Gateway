using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using FacturadorCfe.Nucleo.Modelo;

namespace FacturadorCfe.Nucleo;

public enum Etapa
{
    Entrada = 1,
    Validar = 2,
    Firmar = 3,
    Enviar = 4,
    Pdf = 5,
}

public sealed record ResultadoEtapa(Etapa Etapa, string Archivo, bool Exito, string Mensaje, DateTimeOffset Momento);

/// <summary>
/// Hace el trabajo de cada carpeta. Cada método toma un archivo de su carpeta y, al terminar,
/// lo deja en la carpeta de la etapa siguiente, en "errores" (con un .txt que explica por qué) o en el archivo final.
/// </summary>
public sealed class ProcesadorDePipeline
{
    private readonly ConfiguracionPipeline configuracion;
    private readonly NumeradorCae numerador;
    private readonly RegistroDeEnvios registro;
    private readonly Func<DateTimeOffset> reloj;

    public ProcesadorDePipeline(ConfiguracionPipeline configuracion, Func<DateTimeOffset>? reloj = null)
    {
        this.configuracion = configuracion;
        this.reloj = reloj ?? HoraUruguay.Ahora;
        configuracion.CrearCarpetas();
        numerador = new NumeradorCae(configuracion.RutaEstado);
        registro = new RegistroDeEnvios(configuracion.RutaEstado);
    }

    public static string Extension(Etapa etapa) => etapa == Etapa.Entrada ? ".json" : ".xml";

    public string Carpeta(Etapa etapa) => etapa switch
    {
        Etapa.Entrada => configuracion.RutaEntrada,
        Etapa.Validar => configuracion.RutaValidar,
        Etapa.Firmar => configuracion.RutaFirmar,
        Etapa.Enviar => configuracion.RutaEnviar,
        Etapa.Pdf => configuracion.RutaPdf,
        _ => throw new ArgumentOutOfRangeException(nameof(etapa)),
    };

    public static string Nombre(Etapa etapa) => etapa switch
    {
        Etapa.Entrada => "Generar XML",
        Etapa.Validar => "Validar XSD",
        Etapa.Firmar => "Firmar",
        Etapa.Enviar => "Enviar a DGI (simulado)",
        Etapa.Pdf => "Generar PDF",
        _ => etapa.ToString(),
    };

    public ResultadoEtapa Procesar(Etapa etapa, string ruta)
    {
        try
        {
            var mensaje = etapa switch
            {
                Etapa.Entrada => GenerarXml(ruta),
                Etapa.Validar => Validar(ruta),
                Etapa.Firmar => Firmar(ruta),
                Etapa.Enviar => Enviar(ruta),
                Etapa.Pdf => GenerarPdf(ruta),
                _ => throw new ArgumentOutOfRangeException(nameof(etapa)),
            };
            return new ResultadoEtapa(etapa, Path.GetFileName(ruta), true, mensaje, reloj());
        }
        catch (ErrorEnEtapa ex)
        {
            return Fallar(etapa, ruta, ex.Message, ex.Detalle);
        }
        catch (Exception ex) when (ex is ErrorDeComprobante or XmlException or System.Text.Json.JsonException or FormatException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            return Fallar(etapa, ruta, ex.Message, []);
        }
    }

    // 1. JSON → XML del CFE.
    private string GenerarXml(string rutaJson)
    {
        var entrada = EntradaComprobante.Leer(File.ReadAllText(rutaJson, Encoding.UTF8));
        if (!TiposCfe.EsSoportado(entrada.TipoCfe))
            throw new ErrorDeComprobante($"Tipo de CFE {entrada.TipoCfe} no soportado. Por ahora: 101 (e-Ticket) y 111 (e-Factura).");
        var constancia = configuracion.ConstanciaPara(entrada.TipoCfe);
        // Las reglas se revisan antes de pedir número, para no gastar números del CAE con comprobantes mal armados.
        _ = GeneradorXmlCfe.Generar(entrada, constancia, constancia.Desde, reloj());
        var numero = numerador.Siguiente(constancia);
        var (documento, id) = GeneradorXmlCfe.Generar(entrada, constancia, numero, reloj());

        EscribirAtomico(Path.Combine(configuracion.RutaValidar, id.NombreBase + ".xml"), destino => documento.Save(destino));
        Mover(rutaJson, CarpetaDelMes("json", id.Fecha), $"{id.NombreBase}__{Path.GetFileName(rutaJson)}");
        return $"{TiposCfe.Nombre(id.Tipo)} {id.Serie}-{id.Numero} generado ({id.NombreBase}.xml).";
    }

    // 2. Validación contra los XSD oficiales.
    private string Validar(string rutaXml)
    {
        var resultado = ValidadorCfe.ValidarArchivo(rutaXml, Esquemas(), exigirFirma: false);
        if (!resultado.EsValido)
            throw new ErrorEnEtapa("No cumple el XSD de DGI.", resultado.Errores);
        Mover(rutaXml, configuracion.RutaFirmar, Path.GetFileName(rutaXml));
        return "Cumple el XSD de DGI.";
    }

    // 3. Firma XMLDSig con el certificado de prueba.
    private string Firmar(string rutaXml)
    {
        using var certificado = CertificadoDePrueba.ObtenerOCrear(configuracion.RutaEstado);
        var documento = FirmadorCfe.Cargar(rutaXml);
        var digest = FirmadorCfe.Firmar(documento, certificado, reloj());
        // Ya firmado, el CFE completo (con ds:Signature) tiene que cumplir el XSD.
        var validacion = ValidadorCfe.Validar(XDocument.Parse(documento.OuterXml), Esquemas(), exigirFirma: true);
        if (!validacion.EsValido)
            throw new ErrorEnEtapa("El CFE firmado no cumple el XSD de DGI.", validacion.Errores);
        var destino = Path.Combine(configuracion.RutaEnviar, Path.GetFileName(rutaXml));
        EscribirAtomico(destino, temporal => FirmadorCfe.Guardar(documento, temporal));
        File.Delete(rutaXml);
        return $"Firmado. Código de seguridad {digest[..6]}.";
    }

    // 4. Envío SIMULADO a DGI.
    private string Enviar(string rutaXml)
    {
        var enviador = new EnviadorDgiSimulado(configuracion, Esquemas(), registro);
        var acuse = enviador.Enviar(rutaXml, reloj());
        var datos = LectorCfe.Leer(rutaXml);
        var xmlAcuse = EnviadorDgiSimulado.ComoXml(acuse, datos.RucEmisor);
        var rutaAcuse = Path.Combine(CarpetaDelMes("acuses", acuse.Id.Fecha), acuse.Id.NombreBase + ".acuse.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(rutaAcuse)!);
        xmlAcuse.Save(rutaAcuse);

        if (!acuse.Aceptado)
            throw new ErrorEnEtapa("DGI (simulada) rechazó el CFE.",
                [.. acuse.Motivos.Select(m => $"{m.Codigo}: {m.Glosa}"), $"Acuse: {rutaAcuse}"]);
        Mover(rutaXml, configuracion.RutaPdf, Path.GetFileName(rutaXml));
        return $"Aceptado (simulado). CAE {acuse.NumeroCae} SIMULADO.";
    }

    // 5. PDF y archivo final por año y mes.
    private string GenerarPdf(string rutaXml)
    {
        var datos = LectorCfe.Leer(rutaXml);
        if (string.IsNullOrEmpty(datos.Digest))
            throw new ErrorEnEtapa("El CFE no está firmado.", []);
        var rutaPdf = RutaLibre(CarpetaDelMes("pdf", datos.Id.Fecha), datos.Id.NombreBase + ".pdf");
        GeneradorPdf.Generar(datos, configuracion, rutaPdf);
        Mover(rutaXml, CarpetaDelMes("xml", datos.Id.Fecha), Path.GetFileName(rutaXml));
        return $"PDF listo: {Path.GetRelativePath(configuracion.CarpetaRaiz, rutaPdf)}.";
    }

    /// <summary>archivo/&lt;tipo&gt;/AAAA/MM según la fecha del comprobante.</summary>
    public string CarpetaDelMes(string tipo, DateOnly fecha) =>
        Archivo.CarpetaDelMes(configuracion.RutaArchivo, tipo, fecha);

    private XmlSchemaSet Esquemas()
    {
        try
        {
            return EsquemasDgi.Cargar(configuracion.CarpetaXsd);
        }
        catch (FileNotFoundException ex)
        {
            // Sin XSD no se puede validar: el archivo se queda en su carpeta hasta que estén.
            throw new FaltanEsquemasException(ex.Message);
        }
    }

    private ResultadoEtapa Fallar(Etapa etapa, string ruta, string mensaje, IReadOnlyList<string> detalle)
    {
        var destino = Mover(ruta, configuracion.RutaErrores, Path.GetFileName(ruta));
        var texto = new StringBuilder()
            .AppendLine($"Archivo: {Path.GetFileName(ruta)}")
            .AppendLine($"Etapa: {(int)etapa}. {Nombre(etapa)}")
            .AppendLine($"Fecha: {reloj():dd/MM/yyyy HH:mm:ss}")
            .AppendLine()
            .AppendLine($"Motivo: {mensaje}");
        foreach (var linea in detalle)
            texto.AppendLine($"  - {linea}");
        texto.AppendLine()
            .AppendLine("Para reintentar: corregí el archivo y volvé a ponerlo en la carpeta de la etapa.");
        File.WriteAllText(destino + ".txt", texto.ToString(), new UTF8Encoding(true));
        var resumen = detalle.Count > 0 ? $"{mensaje} {detalle[0]}" : mensaje;
        return new ResultadoEtapa(etapa, Path.GetFileName(ruta), false, resumen, reloj());
    }

    /// <summary>Mueve sin pisar: si ya existe, agrega un sufijo con la hora.</summary>
    private static string Mover(string origen, string carpeta, string nombre)
    {
        var destino = RutaLibre(carpeta, nombre);
        File.Move(origen, destino);
        return destino;
    }

    private static string RutaLibre(string carpeta, string nombre)
    {
        Directory.CreateDirectory(carpeta);
        var destino = Path.Combine(carpeta, nombre);
        if (!File.Exists(destino))
            return destino;
        var sinExtension = Path.GetFileNameWithoutExtension(nombre);
        var extension = Path.GetExtension(nombre);
        for (var i = 2; ; i++)
        {
            destino = Path.Combine(carpeta, $"{sinExtension} ({i}){extension}");
            if (!File.Exists(destino))
                return destino;
        }
    }

    /// <summary>Escribe en un .tmp y renombra: la carpeta siguiente nunca ve un archivo a medio escribir.</summary>
    private static void EscribirAtomico(string destino, Action<string> escribir)
    {
        var final = RutaLibre(Path.GetDirectoryName(destino)!, Path.GetFileName(destino));
        var temporal = final + ".tmp";
        escribir(temporal);
        File.Move(temporal, final);
    }

    private sealed class ErrorEnEtapa(string mensaje, IReadOnlyList<string> detalle) : Exception(mensaje)
    {
        public IReadOnlyList<string> Detalle { get; } = detalle;
    }
}

/// <summary>Faltan los XSD: el archivo queda esperando en su carpeta (no es un error del comprobante).</summary>
public sealed class FaltanEsquemasException(string mensaje) : Exception(mensaje);

public static class Archivo
{
    public static string CarpetaDelMes(string raizArchivo, string tipo, DateOnly fecha) =>
        Path.Combine(raizArchivo, tipo, fecha.Year.ToString("0000"), fecha.Month.ToString("00"));
}
