using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace FacturadorCfe.Nucleo;

public sealed record ResultadoValidacion(bool EsValido, IReadOnlyList<string> Errores)
{
    public string Resumen => EsValido ? "Válido" : string.Join(Environment.NewLine, Errores);
}

/// <summary>Valida un CFE contra los XSD oficiales de DGI.</summary>
public static class ValidadorCfe
{
    /// <summary>
    /// Valida el XML. El XSD exige &lt;ds:Signature&gt; al final de &lt;CFE&gt;; como la firma es la etapa
    /// siguiente, con <paramref name="exigirFirma"/> en false se ignora únicamente ese faltante.
    /// </summary>
    public static ResultadoValidacion Validar(XDocument documento, XmlSchemaSet esquemas, bool exigirFirma)
    {
        var errores = new List<string>();
        documento.Validate(esquemas, (_, e) =>
        {
            if (!exigirFirma && EsFaltaDeFirma(e))
                return;
            var linea = e.Exception?.LineNumber > 0 ? $" (línea {e.Exception.LineNumber})" : "";
            errores.Add($"{(e.Severity == XmlSeverityType.Error ? "Error" : "Aviso")}{linea}: {e.Message}");
        }, addSchemaInfo: false);
        return new ResultadoValidacion(errores.Count == 0, errores);
    }

    public static ResultadoValidacion ValidarArchivo(string ruta, XmlSchemaSet esquemas, bool exigirFirma)
    {
        XDocument documento;
        try
        {
            documento = XDocument.Load(ruta, LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            return new ResultadoValidacion(false, [$"El archivo no es un XML bien formado: {ex.Message}"]);
        }
        return Validar(documento, esquemas, exigirFirma);
    }

    // "El elemento 'CFE' … tiene contenido incompleto. Lista de elementos posibles esperados: 'Signature' …"
    private static bool EsFaltaDeFirma(ValidationEventArgs e) =>
        e.Severity == XmlSeverityType.Error
        && e.Message.Contains("'CFE'", StringComparison.Ordinal)
        && e.Message.Contains("Signature", StringComparison.Ordinal)
        && e.Message.Contains("http://www.w3.org/2000/09/xmldsig#", StringComparison.Ordinal);
}
