using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using CfeGateway.Nucleo.Entradas;
using CfeGateway.Nucleo.Modelo;

namespace CfeGateway.Nucleo;

public enum Etapa
{
    Entrada = 1,
    Validar = 2,
    Firmar = 3,
    Enviar = 4,
    Pdf = 5,
}

/// <summary>
/// Lo que pasó con un archivo en una etapa. <paramref name="IdCfe"/> es el nombre base del CFE ("111-A-0000001")
/// cuando ya se conoce; <paramref name="Archivos"/> dice dónde quedó cada cosa ("xml", "pdf", "acuse", "error").
/// </summary>
public sealed record ResultadoEtapa(Etapa Etapa, string Archivo, bool Exito, string Mensaje, DateTimeOffset Momento,
    string? IdCfe = null, IReadOnlyDictionary<string, string>? Archivos = null);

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
    private readonly RegistroDeAdaptadores adaptadores;

    public ProcesadorDePipeline(ConfiguracionPipeline configuracion, Func<DateTimeOffset>? reloj = null, RegistroDeAdaptadores? adaptadores = null)
    {
        this.configuracion = configuracion;
        this.reloj = reloj ?? HoraUruguay.Ahora;
        this.adaptadores = adaptadores ?? RegistroDeAdaptadores.PorDefecto;
        configuracion.CrearCarpetas();
        numerador = new NumeradorCae(configuracion.RutaEstado);
        registro = new RegistroDeEnvios(configuracion.RutaEstado);
    }

    public ConfiguracionPipeline Configuracion => configuracion;

    public RegistroDeAdaptadores Adaptadores => adaptadores;

    /// <summary>Extensión principal de cada etapa (la entrada acepta además las de los otros adaptadores).</summary>
    public static string Extension(Etapa etapa) => etapa == Etapa.Entrada ? ".json" : ".xml";

    /// <summary>Extensiones que se procesan en la carpeta de la etapa.</summary>
    public IReadOnlyList<string> Extensiones(Etapa etapa) =>
        etapa == Etapa.Entrada ? [.. adaptadores.Extensiones] : [".xml"];

    public bool EsDeEtapa(Etapa etapa, string ruta) =>
        Extensiones(etapa).Any(e => ruta.EndsWith(e, StringComparison.OrdinalIgnoreCase));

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
            var salida = etapa switch
            {
                Etapa.Entrada => GenerarXml(ruta),
                Etapa.Validar => Validar(ruta),
                Etapa.Firmar => Firmar(ruta),
                Etapa.Enviar => Enviar(ruta),
                Etapa.Pdf => GenerarPdf(ruta),
                _ => throw new ArgumentOutOfRangeException(nameof(etapa)),
            };
            return new ResultadoEtapa(etapa, Path.GetFileName(ruta), true, salida.Mensaje, reloj(), salida.IdCfe, salida.Archivos);
        }
        catch (ErrorEnEtapa ex)
        {
            return Fallar(etapa, ruta, ex.Message, ex.Detalle, ex.Archivos);
        }
        catch (Exception ex) when (ex is ErrorDeComprobante or XmlException or System.Text.Json.JsonException or FormatException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            return Fallar(etapa, ruta, ex.Message, []);
        }
    }

    // 1. JSON → XML del CFE.
    private Salida GenerarXml(string rutaJson)
    {
        var adaptador = adaptadores.PorExtension(rutaJson)
                        ?? throw new ErrorDeComprobante($"No hay un adaptador de entrada para \"{Path.GetExtension(rutaJson)}\".");
        if (new FileInfo(rutaJson).Length > configuracion.TamanioMaximoEntrada)
            throw new ErrorDeComprobante($"El archivo supera el tamaño máximo de entrada ({configuracion.TamanioMaximoEntrada:N0} bytes).");
        EntradaComprobante entrada;
        using (var flujo = File.OpenRead(rutaJson))
            entrada = adaptador.Leer(flujo);
        if (!TiposCfe.EsSoportado(entrada.TipoCfe))
            throw new ErrorDeComprobante($"Tipo de CFE {entrada.TipoCfe} no soportado. Por ahora: 101 (e-Ticket) y 111 (e-Factura).");
        var constancia = configuracion.ConstanciaPara(entrada.TipoCfe);
        // Las reglas se revisan antes de pedir número, para no gastar números del CAE con comprobantes mal armados.
        _ = GeneradorXmlCfe.Generar(entrada, constancia, constancia.Desde, reloj());
        var numero = numerador.Siguiente(constancia);
        var (documento, id) = GeneradorXmlCfe.Generar(entrada, constancia, numero, reloj());

        var xml = EscribirAtomico(Path.Combine(configuracion.RutaValidar, id.NombreBase + ".xml"), destino => documento.Save(destino));
        var original = Mover(rutaJson, CarpetaDelMes("json", id.Fecha), $"{id.NombreBase}__{Path.GetFileName(rutaJson)}");
        return new($"{TiposCfe.Nombre(id.Tipo)} {id.Serie}-{id.Numero} generado ({id.NombreBase}.xml).", id.NombreBase,
            new Dictionary<string, string> { ["xml"] = xml, ["entrada"] = original });
    }

    // 2. Validación contra los XSD oficiales.
    private Salida Validar(string rutaXml)
    {
        var resultado = ValidadorCfe.ValidarArchivo(rutaXml, Esquemas(), exigirFirma: false);
        if (!resultado.EsValido)
            throw new ErrorEnEtapa("No cumple el XSD de DGI.", resultado.Errores);
        var destino = Mover(rutaXml, configuracion.RutaFirmar, Path.GetFileName(rutaXml));
        return new("Cumple el XSD de DGI.", IdDe(rutaXml), new Dictionary<string, string> { ["xml"] = destino });
    }

    // 3. Firma XMLDSig con el certificado de prueba.
    private Salida Firmar(string rutaXml)
    {
        using var certificado = CertificadoDePrueba.ObtenerOCrear(configuracion.RutaEstado);
        var documento = FirmadorCfe.Cargar(rutaXml);
        var digest = FirmadorCfe.Firmar(documento, certificado, reloj());
        // Ya firmado, el CFE completo (con ds:Signature) tiene que cumplir el XSD.
        var validacion = ValidadorCfe.Validar(XDocument.Parse(documento.OuterXml), Esquemas(), exigirFirma: true);
        if (!validacion.EsValido)
            throw new ErrorEnEtapa("El CFE firmado no cumple el XSD de DGI.", validacion.Errores);
        var destino = EscribirAtomico(Path.Combine(configuracion.RutaEnviar, Path.GetFileName(rutaXml)), temporal => FirmadorCfe.Guardar(documento, temporal));
        File.Delete(rutaXml);
        return new($"Firmado. Código de seguridad {digest[..6]}.", IdDe(rutaXml), new Dictionary<string, string> { ["xml"] = destino });
    }

    // 4. Envío SIMULADO a DGI.
    private Salida Enviar(string rutaXml)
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
                [.. acuse.Motivos.Select(m => $"{m.Codigo}: {m.Glosa}"), $"Acuse: {rutaAcuse}"],
                new Dictionary<string, string> { ["acuse"] = rutaAcuse });
        var destino = Mover(rutaXml, configuracion.RutaPdf, Path.GetFileName(rutaXml));
        return new($"Aceptado (simulado). CAE {acuse.NumeroCae} SIMULADO.", IdDe(rutaXml),
            new Dictionary<string, string> { ["xml"] = destino, ["acuse"] = rutaAcuse });
    }

    // 5. PDF y archivo final por año y mes.
    private Salida GenerarPdf(string rutaXml)
    {
        var datos = LectorCfe.Leer(rutaXml);
        if (string.IsNullOrEmpty(datos.Digest))
            throw new ErrorEnEtapa("El CFE no está firmado.", []);
        var rutaPdf = RutaLibre(CarpetaDelMes("pdf", datos.Id.Fecha), datos.Id.NombreBase + ".pdf");
        GeneradorPdf.Generar(datos, configuracion, rutaPdf);
        var xml = Mover(rutaXml, CarpetaDelMes("xml", datos.Id.Fecha), Path.GetFileName(rutaXml));
        return new($"PDF listo: {Path.GetRelativePath(configuracion.CarpetaRaiz, rutaPdf)}.", IdDe(rutaXml),
            new Dictionary<string, string> { ["xml"] = xml, ["pdf"] = rutaPdf });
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

    private ResultadoEtapa Fallar(Etapa etapa, string ruta, string mensaje, IReadOnlyList<string> detalle,
        IReadOnlyDictionary<string, string>? extra = null)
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
        var archivos = new Dictionary<string, string>(extra ?? new Dictionary<string, string>()) { ["error"] = destino + ".txt" };
        // Desde la etapa 2 el archivo es el XML del CFE (desde la 4, ya firmado).
        if (etapa != Etapa.Entrada)
            archivos["xml"] = destino;
        return new ResultadoEtapa(etapa, Path.GetFileName(ruta), false, resumen, reloj(),
            etapa == Etapa.Entrada ? null : IdDe(ruta), archivos);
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
    private static string EscribirAtomico(string destino, Action<string> escribir)
    {
        var final = RutaLibre(Path.GetDirectoryName(destino)!, Path.GetFileName(destino));
        var temporal = final + ".tmp";
        escribir(temporal);
        File.Move(temporal, final);
        return final;
    }

    /// <summary>"111-A-0000001.xml" → "111-A-0000001".</summary>
    private static string IdDe(string ruta) => Path.GetFileNameWithoutExtension(ruta);

    private sealed record Salida(string Mensaje, string? IdCfe, IReadOnlyDictionary<string, string>? Archivos);

    private sealed class ErrorEnEtapa(string mensaje, IReadOnlyList<string> detalle, IReadOnlyDictionary<string, string>? archivos = null) : Exception(mensaje)
    {
        public IReadOnlyList<string> Detalle { get; } = detalle;
        public IReadOnlyDictionary<string, string>? Archivos { get; } = archivos;
    }
}

/// <summary>Faltan los XSD: el archivo queda esperando en su carpeta (no es un error del comprobante).</summary>
public sealed class FaltanEsquemasException(string mensaje) : Exception(mensaje);

public static class Archivo
{
    public static string CarpetaDelMes(string raizArchivo, string tipo, DateOnly fecha) =>
        Path.Combine(raizArchivo, tipo, fecha.Year.ToString("0000"), fecha.Month.ToString("00"));
}
