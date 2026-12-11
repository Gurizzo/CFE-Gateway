using FacturadorCfe.Nucleo.Modelo;

namespace FacturadorCfe.Nucleo;

/// <summary>Tipos de CFE soportados (Formato de los CFE, Tabla A).</summary>
public static class TiposCfe
{
    public const int ETicket = 101;
    public const int EFactura = 111;

    public static bool EsSoportado(int tipo) => tipo is ETicket or EFactura;

    public static string Nombre(int tipo) => tipo switch
    {
        ETicket => "e-Ticket",
        EFactura => "e-Factura",
        _ => $"CFE {tipo}",
    };

    /// <summary>Nombre del elemento XML que contiene el comprobante dentro de &lt;CFE&gt;.</summary>
    public static string ElementoXml(int tipo) => tipo switch
    {
        ETicket => "eTck",
        EFactura => "eFact",
        _ => throw new ErrorDeComprobante($"Tipo de CFE {tipo} no soportado. Por ahora: 101 (e-Ticket) y 111 (e-Factura)."),
    };
}

/// <summary>Indicador de facturación de cada línea (Formato de los CFE, B-C4).</summary>
public enum IndicadorFacturacion
{
    Exento = 1,
    TasaMinima = 2,
    TasaBasica = 3,
}

public sealed record LineaCalculada(
    int NumeroLinea,
    IndicadorFacturacion Indicador,
    string Nombre,
    string? Descripcion,
    decimal Cantidad,
    string Unidad,
    decimal PrecioUnitario,
    decimal? DescuentoPorcentaje,
    decimal DescuentoMonto,
    decimal MontoItem);

public sealed record TotalesCalculados(
    decimal MontoNoGravado,
    decimal NetoTasaMinima,
    decimal NetoTasaBasica,
    decimal IvaTasaMinima,
    decimal IvaTasaBasica,
    decimal MontoTotal,
    decimal MontoAPagar,
    int CantidadLineas);

/// <summary>
/// Calcula montos de línea, netos, IVA y totales según el Formato de los CFE (campos B-C24 y A-C112 a A-C130).
/// Todo se redondea a 2 decimales con redondeo comercial (0,005 sube).
/// </summary>
public static class CalculadoraDeTotales
{
    public const decimal TasaMinima = 10.000m;
    public const decimal TasaBasica = 22.000m;

    public static decimal Redondear(decimal valor) => Math.Round(valor, 2, MidpointRounding.AwayFromZero);

    public static IndicadorFacturacion IndicadorDe(string iva) => iva.Trim().ToLowerInvariant() switch
    {
        "basica" or "básica" or "22" => IndicadorFacturacion.TasaBasica,
        "minima" or "mínima" or "10" => IndicadorFacturacion.TasaMinima,
        "exento" or "exenta" or "0" => IndicadorFacturacion.Exento,
        _ => throw new ErrorDeComprobante($"IVA \"{iva}\" desconocido: usá \"basica\", \"minima\" o \"exento\"."),
    };

    public static List<LineaCalculada> CalcularLineas(IReadOnlyList<EntradaLinea> lineas)
    {
        var resultado = new List<LineaCalculada>(lineas.Count);
        for (var i = 0; i < lineas.Count; i++)
        {
            var linea = lineas[i];
            if (string.IsNullOrWhiteSpace(linea.Nombre))
                throw new ErrorDeComprobante($"La línea {i + 1} no tiene nombre.");
            if (linea.Cantidad <= 0)
                throw new ErrorDeComprobante($"La línea {i + 1} tiene cantidad {linea.Cantidad}: debe ser mayor que cero.");
            if (linea.PrecioUnitario < 0)
                throw new ErrorDeComprobante($"La línea {i + 1} tiene precio negativo.");
            if (linea.DescuentoPorcentaje is < 0 or > 100)
                throw new ErrorDeComprobante($"La línea {i + 1} tiene un descuento fuera de 0–100 %.");

            // B-C24: MontoItem = Cantidad × PrecioUnitario − DescuentoMonto
            var bruto = Redondear(linea.Cantidad * linea.PrecioUnitario);
            var descuento = linea.DescuentoPorcentaje is > 0
                ? Redondear(bruto * linea.DescuentoPorcentaje.Value / 100m)
                : 0m;
            resultado.Add(new LineaCalculada(
                i + 1,
                IndicadorDe(linea.Iva),
                linea.Nombre.Trim(),
                string.IsNullOrWhiteSpace(linea.Descripcion) ? null : linea.Descripcion.Trim(),
                linea.Cantidad,
                string.IsNullOrWhiteSpace(linea.Unidad) ? "N/A" : linea.Unidad.Trim(),
                linea.PrecioUnitario,
                linea.DescuentoPorcentaje is > 0 ? linea.DescuentoPorcentaje : null,
                descuento,
                bruto - descuento));
        }
        return resultado;
    }

    /// <summary>
    /// Totales del CFE. Con precios sin IVA: IVA = neto × tasa (A-C121, A-C122).
    /// Con precios con IVA incluido (MntBruto = 1): el IVA se separa del bruto como
    /// bruto × tasa / (100 + tasa) y el neto es lo que queda, así el total coincide
    /// con la suma de las líneas al centésimo (la relación IVA = neto × tasa se cumple con ±0,01).
    /// </summary>
    public static TotalesCalculados CalcularTotales(IReadOnlyList<LineaCalculada> lineas, bool preciosIncluyenIva)
    {
        if (lineas.Count == 0)
            throw new ErrorDeComprobante("El comprobante no tiene líneas.");

        var noGravado = lineas.Where(l => l.Indicador == IndicadorFacturacion.Exento).Sum(l => l.MontoItem);
        var sumaMinima = lineas.Where(l => l.Indicador == IndicadorFacturacion.TasaMinima).Sum(l => l.MontoItem);
        var sumaBasica = lineas.Where(l => l.Indicador == IndicadorFacturacion.TasaBasica).Sum(l => l.MontoItem);

        decimal netoMinima, netoBasica, ivaMinima, ivaBasica;
        if (preciosIncluyenIva)
        {
            ivaMinima = Redondear(sumaMinima * TasaMinima / (100m + TasaMinima));
            ivaBasica = Redondear(sumaBasica * TasaBasica / (100m + TasaBasica));
            netoMinima = sumaMinima - ivaMinima;
            netoBasica = sumaBasica - ivaBasica;
        }
        else
        {
            netoMinima = sumaMinima;
            netoBasica = sumaBasica;
            ivaMinima = Redondear(netoMinima * TasaMinima / 100m);
            ivaBasica = Redondear(netoBasica * TasaBasica / 100m);
        }

        // A-C124: suma de montos netos e IVA. A-C130: monto a pagar (sin retenciones ni no facturables).
        var total = noGravado + netoMinima + netoBasica + ivaMinima + ivaBasica;
        return new TotalesCalculados(noGravado, netoMinima, netoBasica, ivaMinima, ivaBasica, total, total, lineas.Count);
    }
}
