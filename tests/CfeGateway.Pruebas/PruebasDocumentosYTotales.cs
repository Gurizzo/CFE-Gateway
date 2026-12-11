using CfeGateway.Nucleo;
using CfeGateway.Nucleo.Modelo;

namespace CfeGateway.Pruebas;

public class PruebasDocumentos
{
    [Theory]
    [InlineData("210000000019")]
    [InlineData("200000000011")]
    [InlineData("219999830019")] // RUT de ejemplo que usa DGI en su documentación
    public void RutValido(string rut) => Assert.True(Documentos.EsRutValido(rut));

    [Theory]
    [InlineData("210000000018")] // dígito verificador mal
    [InlineData("21000000001")] // 11 dígitos
    [InlineData("2100000000190")]
    [InlineData("990000000014")] // departamento inexistente
    [InlineData("20000000A011")]
    [InlineData("")]
    [InlineData(null)]
    public void RutInvalido(string? rut) => Assert.False(Documentos.EsRutValido(rut));

    [Fact]
    public void DigitoVerificadorSinValorPosible() => Assert.Null(Documentos.DigitoVerificadorRut("21000002001"));

    [Theory]
    [InlineData("00000000", true)]
    [InlineData("0.000.000-0", true)]
    [InlineData("00000001", false)]
    [InlineData("00000016", true)]
    [InlineData("abc", false)]
    public void Cedula(string ci, bool esperado) => Assert.Equal(esperado, Documentos.EsCiValida(ci));
}

public class PruebasTotales
{
    private static List<LineaCalculada> Lineas(params EntradaLinea[] lineas) => CalculadoraDeTotales.CalcularLineas(lineas);

    [Fact]
    public void PreciosSinIva_IvaPorTasaSobreElNeto()
    {
        var lineas = CalculadoraDeTotales.CalcularLineas(Datos.EFactura().Lineas);
        var t = CalculadoraDeTotales.CalcularTotales(lineas, preciosIncluyenIva: false);

        Assert.Equal(4500m, t.MontoNoGravado);
        Assert.Equal(1782m, t.NetoTasaMinima); // 2 × 990 − 10 %
        Assert.Equal(23125m, t.NetoTasaBasica);
        Assert.Equal(178.20m, t.IvaTasaMinima);
        Assert.Equal(5087.50m, t.IvaTasaBasica);
        Assert.Equal(34672.70m, t.MontoTotal);
        Assert.Equal(t.MontoTotal, t.MontoAPagar);
        Assert.Equal(3, t.CantidadLineas);
    }

    [Fact]
    public void PreciosConIvaIncluido_ElTotalEsLaSumaDeLasLineas()
    {
        var lineas = Lineas(
            new EntradaLinea { Nombre = "A", Cantidad = 2, PrecioUnitario = 389.90m, Iva = "basica" },
            new EntradaLinea { Nombre = "B", Cantidad = 3, PrecioUnitario = 45m, Iva = "minima" },
            new EntradaLinea { Nombre = "C", Cantidad = 1, PrecioUnitario = 279m, Iva = "basica" });
        var t = CalculadoraDeTotales.CalcularTotales(lineas, preciosIncluyenIva: true);

        Assert.Equal(779.80m + 135m + 279m, t.MontoTotal);
        Assert.Equal(1058.80m, t.NetoTasaBasica + t.IvaTasaBasica);
        Assert.Equal(190.93m, t.IvaTasaBasica); // 1058,80 × 22 / 122 = 190,9311…
        Assert.Equal(12.27m, t.IvaTasaMinima); // 135 × 10 / 110 = 12,2727…
        // La relación del Formato de los CFE (IVA = neto × tasa) se cumple con ±0,01.
        Assert.InRange(Math.Abs(t.IvaTasaBasica - t.NetoTasaBasica * 0.22m), 0m, 0.01m);
        Assert.InRange(Math.Abs(t.IvaTasaMinima - t.NetoTasaMinima * 0.10m), 0m, 0.01m);
    }

    [Theory]
    [InlineData(0.005, 0.01)]
    [InlineData(0.015, 0.02)]
    [InlineData(2.675, 2.68)]
    [InlineData(-0.005, -0.01)]
    [InlineData(1.004999, 1.00)]
    public void RedondeoComercialADosDecimales(double valor, double esperado) =>
        Assert.Equal((decimal)esperado, CalculadoraDeTotales.Redondear((decimal)valor));

    [Fact]
    public void IvaConMedioCentavoRedondeaParaArriba()
    {
        // 0,25 × 22 % = 0,055 → 0,06
        var t = CalculadoraDeTotales.CalcularTotales(
            Lineas(new EntradaLinea { Nombre = "Chicle", Cantidad = 1, PrecioUnitario = 0.25m, Iva = "basica" }), false);
        Assert.Equal(0.06m, t.IvaTasaBasica);
        Assert.Equal(0.31m, t.MontoTotal);
    }

    [Fact]
    public void DescuentoPorLinea()
    {
        var linea = Lineas(new EntradaLinea { Nombre = "X", Cantidad = 3, PrecioUnitario = 33.33m, DescuentoPorcentaje = 15 })[0];
        Assert.Equal(15.00m, linea.DescuentoMonto); // 99,99 × 15 % = 14,9985
        Assert.Equal(84.99m, linea.MontoItem);
        Assert.Equal(IndicadorFacturacion.TasaBasica, linea.Indicador);
    }

    [Theory]
    [InlineData("basica", IndicadorFacturacion.TasaBasica)]
    [InlineData("Mínima", IndicadorFacturacion.TasaMinima)]
    [InlineData("exento", IndicadorFacturacion.Exento)]
    public void IndicadoresDeFacturacion(string iva, IndicadorFacturacion esperado) =>
        Assert.Equal(esperado, CalculadoraDeTotales.IndicadorDe(iva));

    [Fact]
    public void LineaConCantidadCeroEsError() =>
        Assert.Throws<ErrorDeComprobante>(() => Lineas(new EntradaLinea { Nombre = "X", Cantidad = 0, PrecioUnitario = 1 }));

    [Fact]
    public void IvaDesconocidoEsError() =>
        Assert.Throws<ErrorDeComprobante>(() => Lineas(new EntradaLinea { Nombre = "X", Cantidad = 1, PrecioUnitario = 1, Iva = "18" }));
}
