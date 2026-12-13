using System.Net;
using CfeGateway.Nucleo;

namespace CfeGateway.Pruebas;

public class PruebasActualizaciones
{
    private static readonly Version Instalada = new(1, 0, 0, 0); // como la da el ensamblado
    private static readonly DateOnly Hoy = new(2026, 12, 13);
    private const string PaginaEsperada = "https://github.com/Gurizzo/CFE-Gateway/releases/tag/v1.1.0";

    private static string Respuesta(string etiqueta, string pagina = "https://github.com/Gurizzo/CFE-Gateway/releases/tag/x",
        string borrador = "false", string previa = "false") =>
        $$"""{"html_url":"{{pagina}}","id":1,"tag_name":"{{etiqueta}}","draft":{{borrador}},"prerelease":{{previa}},"body":"Notas"}""";

    private static Func<Task<string?>> Contesta(string? texto) => () => Task.FromResult(texto);

    [Theory]
    [InlineData("1.10", "1.9", 1)]
    [InlineData("v1.10.0", "1.9.9", 1)]
    [InlineData("2.0.0", "1.99.99", 1)]
    [InlineData("1.0.1", "1.0", 1)]
    [InlineData("1.9", "1.10", -1)]
    [InlineData("V1.0", "1.0.0.0", 0)]
    public void ComparaPorNumero(string a, string b, int esperado) =>
        Assert.Equal(esperado, Math.Sign(Actualizaciones.LeerVersion(a)!.CompareTo(Actualizaciones.LeerVersion(b))));

    [Theory]
    [InlineData("demo")]
    [InlineData("v1.1.0-beta")]
    [InlineData("v1.1.0-rc.1")]
    [InlineData("v")]
    [InlineData("2026")]
    [InlineData("1.1.0\n")]
    [InlineData(" 1.1.0")]
    [InlineData("1.1.0/../../otro")]
    [InlineData("1..1")]
    [InlineData("1.2.3.4.5")]
    [InlineData("99999999999.0")]
    [InlineData("٣.٤")]
    [InlineData("")]
    [InlineData(null)]
    public void IgnoraEtiquetasQueNoSonDeUnaVersionFinal(string? etiqueta) =>
        Assert.Null(Actualizaciones.LeerVersion(etiqueta));

    [Fact]
    public void AvisaSoloDeVersionesMayoresNoDescartadas()
    {
        Assert.True(Actualizaciones.HayQueAvisar("v1.1.0", Instalada, null));
        Assert.True(Actualizaciones.HayQueAvisar("v1.10.0", new Version(1, 9), null));
        Assert.False(Actualizaciones.HayQueAvisar("v1.0.0", Instalada, null));
        Assert.False(Actualizaciones.HayQueAvisar("v1.0.0", new Version(1, 0), null));
        Assert.False(Actualizaciones.HayQueAvisar("0.9.0", Instalada, null));
        Assert.False(Actualizaciones.HayQueAvisar("demo", Instalada, null));
        Assert.False(Actualizaciones.HayQueAvisar("v1.1.0", Instalada, "1.1"));
        Assert.True(Actualizaciones.HayQueAvisar("v1.2.0", Instalada, "v1.1.0"));
    }

    [Fact]
    public void LeeElReleaseEIgnoraBorradoresYVersionesPrevias()
    {
        Assert.Equal(new AvisoDeVersion("v1.1.0", PaginaEsperada), Actualizaciones.LeerRespuesta(Respuesta("v1.1.0")));
        Assert.Null(Actualizaciones.LeerRespuesta(Respuesta("v1.1.0", borrador: "true")));
        Assert.Null(Actualizaciones.LeerRespuesta(Respuesta("v1.1.0", previa: "true")));
        Assert.Null(Actualizaciones.LeerRespuesta(Respuesta("demo")));
    }

    [Theory]
    [InlineData("https://github.com/OtroUsuario/CFE-Gateway/releases/tag/v1.1.0")]
    [InlineData("https://github.com.ejemplo.com/Gurizzo/CFE-Gateway/releases/tag/v1.1.0")]
    [InlineData("https://github.com/Gurizzo/CFE-Gateway/releases/../../../otro")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    public void UnEnlaceAjenoNuncaSeUsa(string pagina) =>
        Assert.Equal(PaginaEsperada, Actualizaciones.LeerRespuesta(Respuesta("v1.1.0", pagina))!.Pagina);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<html>portal del wifi</html>")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"message":"Not Found"}""")]
    [InlineData("""{"tag_name":"v1.1.0"}""")]
    [InlineData("""{"tag_name":110,"draft":false,"prerelease":false}""")]
    [InlineData("""{"tag_name":"\ud800","draft":false,"prerelease":false}""")]
    [InlineData("""{"tag_name":"v1.1.0","draft":false""")]
    public void UnaRespuestaInvalidaNoAvisa(string? json) => Assert.Null(Actualizaciones.LeerRespuesta(json));

    [Fact]
    public async Task ConsultaUnaSolaVezPorDiaAunqueFalle()
    {
        using var carpeta = new CarpetaTemporal();
        var archivo = Path.Combine(carpeta.Ruta, "nueva", "actualizaciones.json");
        var consultas = 0;
        Task<AvisoDeVersion?> Buscar(DateOnly dia, string? texto) => Actualizaciones.BuscarAsync(Instalada, dia, archivo,
            () => { consultas++; return Task.FromResult(texto); });

        Assert.Null(await Buscar(Hoy, null)); // sin conexión
        Assert.Null(await Buscar(Hoy, Respuesta("v1.1.0")));
        Assert.Equal(1, consultas);

        Assert.Equal("v1.1.0", (await Buscar(Hoy.AddDays(1), Respuesta("v1.1.0")))?.Etiqueta);
        Assert.Equal(2, consultas);
        // Si el reloj estaba adelantado y se corrigió, se vuelve a consultar.
        await Buscar(Hoy.AddDays(-3), null);
        Assert.Equal(3, consultas);
    }

    [Fact]
    public async Task AhoraNoCallaEsaVersionPeroNoLaSiguiente()
    {
        using var carpeta = new CarpetaTemporal();
        var archivo = Path.Combine(carpeta.Ruta, "actualizaciones.json");
        var aviso = await Actualizaciones.BuscarAsync(Instalada, Hoy, archivo, Contesta(Respuesta("v1.1.0")));
        Actualizaciones.Descartar(aviso!, archivo);

        Assert.Null(await Actualizaciones.BuscarAsync(Instalada, Hoy.AddDays(1), archivo, Contesta(Respuesta("v1.1.0"))));
        Assert.NotNull(await Actualizaciones.BuscarAsync(Instalada, Hoy.AddDays(2), archivo, Contesta(Respuesta("v1.2.0"))));
    }

    [Fact]
    public async Task UnEstadoDaniadoOImposibleDeGuardarNoRompeNada()
    {
        using var carpeta = new CarpetaTemporal();
        var archivo = Path.Combine(carpeta.Ruta, "actualizaciones.json");
        File.WriteAllText(archivo, "{ esto no es json");
        Assert.NotNull(await Actualizaciones.BuscarAsync(Instalada, Hoy, archivo, Contesta(Respuesta("v1.1.0"))));

        // Si no se puede anotar la fecha, no se consulta (si no, consultaría en cada apertura).
        var consulto = false;
        var imposible = Path.Combine(archivo, "actualizaciones.json"); // la «carpeta» es un archivo
        Assert.Null(await Actualizaciones.BuscarAsync(Instalada, Hoy, imposible,
            () => { consulto = true; return Task.FromResult<string?>(Respuesta("v1.1.0")); }));
        Assert.False(consulto);
        Actualizaciones.Descartar(new AvisoDeVersion("v1.1.0", ""), imposible);

        Assert.Null(await Actualizaciones.BuscarAsync(Instalada, Hoy.AddDays(1), archivo, () => throw new InvalidOperationException()));
    }

    [Fact]
    public async Task ConsultaLaDireccionFijaSinMandarDatos()
    {
        HttpRequestMessage? pedido = null;
        var texto = await Actualizaciones.ConsultarAsync(new ManejadorFalso((p, _) =>
        {
            pedido = p;
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent("{}") });
        }));
        Assert.Equal("{}", texto);
        Assert.Equal(HttpMethod.Get, pedido!.Method);
        Assert.Equal(Actualizaciones.UrlUltimaVersion, pedido.RequestUri!.ToString());
        Assert.Null(pedido.Content);
        Assert.Equal(new[] { "Accept", "User-Agent" }, pedido.Headers.Select(h => h.Key).Order().ToArray());
        Assert.Equal("CFE-Gateway", pedido.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task UnaRespuestaEnormeSeDescartaSinLeerlaEntera()
    {
        var infinita = new FlujoInfinito();
        Assert.Null(await Actualizaciones.ConsultarAsync(new ManejadorFalso((_, _) =>
            Task.FromResult(new HttpResponseMessage { Content = new StreamContent(infinita) }))));
        Assert.True(infinita.Entregados < 4 * Actualizaciones.TamanioMaximoBytes);
    }

    [Fact]
    public async Task SinConexionConErrorOLentaDevuelveNull()
    {
        Assert.Null(await Actualizaciones.ConsultarAsync(new ManejadorFalso((_, _) => throw new HttpRequestException("sin red"))));
        Assert.Null(await Actualizaciones.ConsultarAsync(new ManejadorFalso((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{}") }))));
        Assert.Null(await Actualizaciones.ConsultarAsync(new ManejadorFalso(async (_, cancelar) =>
        {
            await Task.Delay(Timeout.Infinite, cancelar);
            return new HttpResponseMessage();
        }), TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public void ElEstadoVaEnLaCarpetaDelUsuario() =>
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Actualizaciones.ArchivoEstadoPorDefecto);

    private sealed class ManejadorFalso(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> contestar) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken cancelar) =>
            contestar(pedido, cancelar);
    }

    private sealed class FlujoInfinito : Stream
    {
        public long Entregados { get; private set; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'a', offset, count);
            Entregados += count;
            return count;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
