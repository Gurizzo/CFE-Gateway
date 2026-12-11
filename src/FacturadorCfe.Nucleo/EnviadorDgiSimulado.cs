using System.Globalization;
using System.Xml.Linq;
using System.Xml.Schema;

namespace FacturadorCfe.Nucleo;

public sealed record MotivoRechazo(string Codigo, string Glosa);

public sealed record AcuseSimulado(
    IdentificadorCfe Id,
    bool Aceptado,
    IReadOnlyList<MotivoRechazo> Motivos,
    DateTimeOffset Recibido,
    long IdRespuesta,
    long NumeroCae)
{
    /// <summary>AE = aceptado, BE = rechazado (EstadoACKCFEType de DGITypes.xsd).</summary>
    public string Estado => Aceptado ? "AE" : "BE";
}

/// <summary>
/// SIMULA la recepción de DGI. No se conecta a ningún servicio: revisa localmente lo mismo que
/// controla DGI según los motivos de rechazo de ACKCFE_DGI.xsd y arma un acuse falso.
/// </summary>
public sealed class EnviadorDgiSimulado(ConfiguracionPipeline configuracion, XmlSchemaSet esquemas, RegistroDeEnvios registro)
{
    public static readonly XNamespace NsAcuse = "urn:facturador-cfe:acuse-simulado";

    public AcuseSimulado Enviar(string rutaXml, DateTimeOffset momento)
    {
        var documento = FirmadorCfe.Cargar(rutaXml);
        var motivos = new List<MotivoRechazo>();

        if (!FirmadorCfe.Verificar(documento, out _))
            motivos.Add(new("E04", "Firma electrónica no es válida"));

        var validacion = ValidadorCfe.ValidarArchivo(rutaXml, esquemas, exigirFirma: true);
        if (!validacion.EsValido)
            motivos.Add(new("E05", "No cumple validaciones de Formato comprobantes"));

        DatosCfe datos;
        try
        {
            datos = LectorCfe.Leer(rutaXml);
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or NullReferenceException)
        {
            throw new InvalidOperationException($"No se pudo leer el CFE para enviarlo: {ex.Message}", ex);
        }

        var constancia = configuracion.Constancias.FirstOrDefault(c => c.TipoCfe == datos.Id.Tipo && c.NumeroCae == datos.NumeroCae);
        if (constancia is null || constancia.Serie != datos.Id.Serie || datos.Id.Numero < constancia.Desde || datos.Id.Numero > constancia.Hasta)
            motivos.Add(new("E03", "Tipo y Nº de CFE no se corresponden con el CAE"));
        else if (DateOnly.FromDateTime(datos.TmstFirma.Date) > constancia.Vencimiento)
            motivos.Add(new("E07", "Fecha Firma de CFE no se corresponde con fecha CAE"));

        if (datos.MontoTotal > configuracion.MontoHabitualMaximo)
            motivos.Add(new("E06", "Importe informado en el CFE excede montos habituales"));

        if (motivos.Count == 0 && !registro.Registrar(datos.RucEmisor, datos.Id.Tipo, datos.Id.Serie, datos.Id.Numero))
            motivos.Add(new("E02", "Tipo y Nº de CFE ya existe en los registros"));

        // Número de respuesta inventado, estable para el mismo CFE.
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(datos.RucEmisor + datos.Id.NombreBase));
        var idRespuesta = 9_000_000_000L + (long)(BitConverter.ToUInt32(hash) % 999_999_999u);
        return new AcuseSimulado(datos.Id, motivos.Count == 0, motivos, momento, idRespuesta, datos.NumeroCae);
    }

    /// <summary>XML del acuse. Toma los nombres de ACKCFE_DGI.xsd, pero en un espacio de nombres propio y sin firma: no imita un acuse real.</summary>
    public static XDocument ComoXml(AcuseSimulado acuse, string rucEmisor)
    {
        var inv = CultureInfo.InvariantCulture;
        return new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XComment(" SIMULACIÓN – SIN VALIDEZ FISCAL. Acuse generado localmente por Facturador CFE: no hubo conexión con DGI. "),
            new XElement(NsAcuse + "AcuseSimulado",
                new XAttribute("simulado", "true"),
                new XElement(NsAcuse + "Caratula",
                    new XElement(NsAcuse + "RUCEmisor", rucEmisor),
                    new XElement(NsAcuse + "IDRespuesta", acuse.IdRespuesta),
                    new XElement(NsAcuse + "FecHRecibido", HoraUruguay.FormatoDgi(acuse.Recibido)),
                    new XElement(NsAcuse + "CantCFEAceptados", acuse.Aceptado ? 1 : 0),
                    new XElement(NsAcuse + "CantCFERechazados", acuse.Aceptado ? 0 : 1)),
                new XElement(NsAcuse + "ACKCFE_Det",
                    new XElement(NsAcuse + "TipoCFE", acuse.Id.Tipo),
                    new XElement(NsAcuse + "Serie", acuse.Id.Serie),
                    new XElement(NsAcuse + "NroCFE", acuse.Id.Numero),
                    new XElement(NsAcuse + "FechaCFE", acuse.Id.Fecha.ToString("yyyy-MM-dd", inv)),
                    new XElement(NsAcuse + "Estado", acuse.Estado),
                    acuse.Motivos.Select(m => new XElement(NsAcuse + "MotivosRechazoCF",
                        new XElement(NsAcuse + "Motivo", m.Codigo),
                        new XElement(NsAcuse + "Glosa", m.Glosa)))),
                new XElement(NsAcuse + "CAE",
                    new XAttribute("simulado", "true"),
                    $"{acuse.NumeroCae} (SIMULADO)")));
    }

    public static bool LeerAceptado(string rutaAcuse)
    {
        var documento = XDocument.Load(rutaAcuse);
        return documento.Descendants(NsAcuse + "Estado").FirstOrDefault()?.Value == "AE";
    }
}
