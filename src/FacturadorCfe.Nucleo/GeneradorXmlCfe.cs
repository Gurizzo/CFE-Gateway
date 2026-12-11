using System.Globalization;
using System.Xml.Linq;
using FacturadorCfe.Nucleo.Modelo;

namespace FacturadorCfe.Nucleo;

/// <summary>Tipo, serie, número y fecha de un CFE: identifican el comprobante y nombran sus archivos.</summary>
public sealed record IdentificadorCfe(int Tipo, string Serie, int Numero, DateOnly Fecha)
{
    /// <summary>Por ejemplo "111-A-0000001".</summary>
    public string NombreBase => $"{Tipo}-{Serie}-{Numero:0000000}";
}

/// <summary>Arma el XML del CFE según los XSD de DGI (CFEType.xsd, espacio de nombres http://cfe.dgi.gub.uy).</summary>
public static class GeneradorXmlCfe
{
    public static readonly XNamespace Ns = "http://cfe.dgi.gub.uy";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static (XDocument Documento, IdentificadorCfe Id) Generar(
        EntradaComprobante entrada, ConstanciaCae constancia, int numero, DateTimeOffset momento)
    {
        ValidarReglas(entrada, constancia);

        var lineas = CalculadoraDeTotales.CalcularLineas(entrada.Lineas);
        var totales = CalculadoraDeTotales.CalcularTotales(lineas, entrada.PreciosIncluyenIva);
        if (entrada.TotalEsperado is { } esperado && esperado != totales.MontoAPagar)
            throw new ErrorDeComprobante(
                $"El total calculado ({totales.MontoAPagar.ToString("0.00", Inv)}) no coincide con totalEsperado ({esperado.ToString("0.00", Inv)}).");

        var tipo = entrada.TipoCfe;
        var esFactura = tipo == TiposCfe.EFactura;

        var idDoc = new XElement(Ns + "IdDoc",
            new XElement(Ns + "TipoCFE", tipo),
            new XElement(Ns + "Serie", constancia.Serie),
            new XElement(Ns + "Nro", numero),
            new XElement(Ns + "FchEmis", Fecha(entrada.Fecha)),
            entrada.PreciosIncluyenIva ? new XElement(Ns + "MntBruto", 1) : null,
            new XElement(Ns + "FmaPago", EsCredito(entrada) ? 2 : 1),
            entrada.FechaVencimiento is { } vence ? new XElement(Ns + "FchVenc", Fecha(vence)) : null);

        var e = entrada.Emisor;
        var emisor = new XElement(Ns + "Emisor",
            new XElement(Ns + "RUCEmisor", e.Rut),
            new XElement(Ns + "RznSoc", e.RazonSocial),
            string.IsNullOrWhiteSpace(e.NombreComercial) ? null : new XElement(Ns + "NomComercial", e.NombreComercial),
            new XElement(Ns + "CdgDGISucur", e.CodigoSucursal),
            new XElement(Ns + "DomFiscal", e.DomicilioFiscal),
            new XElement(Ns + "Ciudad", e.Ciudad),
            new XElement(Ns + "Departamento", e.Departamento));

        var t = totales;
        var totalesXml = new XElement(Ns + "Totales",
            new XElement(Ns + "TpoMoneda", entrada.Moneda.ToUpperInvariant()),
            entrada.Moneda.ToUpperInvariant() != "UYU" ? new XElement(Ns + "TpoCambio", entrada.TipoCambio!.Value.ToString("0.000", Inv)) : null,
            t.MontoNoGravado != 0 ? new XElement(Ns + "MntNoGrv", Monto(t.MontoNoGravado)) : null,
            t.NetoTasaMinima != 0 ? new XElement(Ns + "MntNetoIvaTasaMin", Monto(t.NetoTasaMinima)) : null,
            t.NetoTasaBasica != 0 ? new XElement(Ns + "MntNetoIVATasaBasica", Monto(t.NetoTasaBasica)) : null,
            t.NetoTasaMinima != 0 ? new XElement(Ns + "IVATasaMin", CalculadoraDeTotales.TasaMinima.ToString("0.000", Inv)) : null,
            t.NetoTasaBasica != 0 ? new XElement(Ns + "IVATasaBasica", CalculadoraDeTotales.TasaBasica.ToString("0.000", Inv)) : null,
            t.NetoTasaMinima != 0 ? new XElement(Ns + "MntIVATasaMin", Monto(t.IvaTasaMinima)) : null,
            t.NetoTasaBasica != 0 ? new XElement(Ns + "MntIVATasaBasica", Monto(t.IvaTasaBasica)) : null,
            new XElement(Ns + "MntTotal", Monto(t.MontoTotal)),
            new XElement(Ns + "CantLinDet", t.CantidadLineas),
            new XElement(Ns + "MntPagar", Monto(t.MontoAPagar)));

        var detalle = new XElement(Ns + "Detalle", lineas.Select(l => new XElement(Ns + "Item",
            new XElement(Ns + "NroLinDet", l.NumeroLinea),
            new XElement(Ns + "IndFact", (int)l.Indicador),
            new XElement(Ns + "NomItem", l.Nombre),
            l.Descripcion is null ? null : new XElement(Ns + "DscItem", l.Descripcion),
            new XElement(Ns + "Cantidad", l.Cantidad.ToString("0.###", Inv)),
            new XElement(Ns + "UniMed", l.Unidad),
            new XElement(Ns + "PrecioUnitario", l.PrecioUnitario.ToString("0.00####", Inv)),
            l.DescuentoPorcentaje is { } pct ? new XElement(Ns + "DescuentoPct", pct.ToString("0.000", Inv)) : null,
            l.DescuentoPorcentaje is not null ? new XElement(Ns + "DescuentoMonto", Monto(l.DescuentoMonto)) : null,
            new XElement(Ns + "MontoItem", Monto(l.MontoItem)))));

        var cae = new XElement(Ns + "CAEData",
            new XElement(Ns + "CAE_ID", constancia.NumeroCae),
            new XElement(Ns + "DNro", constancia.Desde),
            new XElement(Ns + "HNro", constancia.Hasta),
            new XElement(Ns + "FecVenc", Fecha(constancia.Vencimiento)));

        var comprobante = new XElement(Ns + TiposCfe.ElementoXml(tipo),
            // TmstFirma provisorio: la etapa de firma lo pone en la hora real de la firma.
            new XElement(Ns + "TmstFirma", HoraUruguay.FormatoDgi(momento)),
            new XElement(Ns + "Encabezado", idDoc, emisor, Receptor(entrada.Receptor, esFactura), totalesXml),
            detalle,
            cae);

        var documento = new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement(Ns + "CFE", new XAttribute("version", "1.0"), comprobante));
        return (documento, new IdentificadorCfe(tipo, constancia.Serie, numero, entrada.Fecha));
    }

    private static XElement? Receptor(EntradaReceptor? r, bool esFactura)
    {
        if (r is null)
            return null;
        var pais = (string.IsNullOrWhiteSpace(r.Pais) ? "UY" : r.Pais).ToUpperInvariant();
        var tipoDoc = CodigoTipoDocumento(r.TipoDocumento);
        // Documentos uruguayos (RUT, CI) van en DocRecep; los extranjeros en DocRecepExt (solo e-Ticket).
        var documentoLocal = esFactura || tipoDoc is 2 or 3;
        return new XElement(Ns + "Receptor",
            new XElement(Ns + "TipoDocRecep", tipoDoc),
            new XElement(Ns + "CodPaisRecep", pais),
            new XElement(Ns + (documentoLocal ? "DocRecep" : "DocRecepExt"), r.Documento),
            Opcional("RznSocRecep", r.RazonSocial),
            Opcional("DirRecep", r.Direccion),
            Opcional("CiudadRecep", r.Ciudad),
            Opcional("DeptoRecep", r.Departamento));
    }

    private static XElement? Opcional(string nombre, string? valor) =>
        string.IsNullOrWhiteSpace(valor) ? null : new XElement(Ns + nombre, valor.Trim());

    /// <summary>Tipo de documento del receptor (DocType de DGITypes.xsd).</summary>
    public static int CodigoTipoDocumento(string tipo) => tipo.Trim().ToLowerInvariant() switch
    {
        "rut" or "ruc" => 2,
        "ci" or "cedula" or "cédula" => 3,
        "otro" or "otros" => 4,
        "pasaporte" => 5,
        "dni" => 6,
        "nife" => 7,
        _ => throw new ErrorDeComprobante($"Tipo de documento \"{tipo}\" desconocido (rut, ci, otro, pasaporte, dni o nife)."),
    };

    private static bool EsCredito(EntradaComprobante entrada) => entrada.FormaPago.Trim().ToLowerInvariant() switch
    {
        "contado" => false,
        "credito" or "crédito" => true,
        _ => throw new ErrorDeComprobante($"Forma de pago \"{entrada.FormaPago}\" desconocida: usá \"contado\" o \"credito\"."),
    };

    /// <summary>Reglas del Formato de los CFE que el XSD no cubre (dígitos verificadores, combinaciones).</summary>
    private static void ValidarReglas(EntradaComprobante entrada, ConstanciaCae constancia)
    {
        if (!TiposCfe.EsSoportado(entrada.TipoCfe))
            throw new ErrorDeComprobante($"Tipo de CFE {entrada.TipoCfe} no soportado. Por ahora: 101 (e-Ticket) y 111 (e-Factura).");
        if (entrada.Fecha == default)
            throw new ErrorDeComprobante("Falta la fecha del comprobante.");
        if (entrada.Fecha > constancia.Vencimiento)
            throw new ErrorDeComprobante($"La fecha {entrada.Fecha:dd/MM/yyyy} es posterior al vencimiento del CAE ({constancia.Vencimiento:dd/MM/yyyy}).");
        if (!Documentos.EsRutValido(entrada.Emisor.Rut))
            throw new ErrorDeComprobante($"El RUT del emisor \"{entrada.Emisor.Rut}\" no es válido (12 dígitos con dígito verificador).");
        if (string.IsNullOrWhiteSpace(entrada.Emisor.RazonSocial))
            throw new ErrorDeComprobante("Falta la razón social del emisor.");
        if (entrada.Moneda.ToUpperInvariant() != "UYU" && entrada.TipoCambio is not > 0)
            throw new ErrorDeComprobante($"La moneda es {entrada.Moneda}: falta el tipo de cambio.");
        _ = EsCredito(entrada);

        var r = entrada.Receptor;
        if (entrada.TipoCfe == TiposCfe.EFactura)
        {
            if (r is null || CodigoTipoDocumento(r.TipoDocumento) != 2 || !Documentos.EsRutValido(r.Documento))
                throw new ErrorDeComprobante("La e-Factura necesita un receptor con RUT válido (tipoDocumento \"rut\").");
            if ((r.Pais ?? "UY").ToUpperInvariant() != "UY")
                throw new ErrorDeComprobante("En la e-Factura el receptor es uruguayo (país UY).");
            if (string.IsNullOrWhiteSpace(r.RazonSocial))
                throw new ErrorDeComprobante("Falta la razón social del receptor.");
        }
        else if (r is not null)
        {
            var tipoDoc = CodigoTipoDocumento(r.TipoDocumento);
            var uruguayo = (r.Pais ?? "UY").ToUpperInvariant() == "UY";
            if (tipoDoc == 2 && !Documentos.EsRutValido(r.Documento))
                throw new ErrorDeComprobante($"El RUT del receptor \"{r.Documento}\" no es válido.");
            if (tipoDoc == 3 && uruguayo && !Documentos.EsCiValida(r.Documento))
                throw new ErrorDeComprobante($"La cédula del receptor \"{r.Documento}\" no es válida (dígito verificador).");
        }
    }

    private static string Fecha(DateOnly fecha) => fecha.ToString("yyyy-MM-dd", Inv);
    private static string Monto(decimal monto) => monto.ToString("0.00", Inv);
}
