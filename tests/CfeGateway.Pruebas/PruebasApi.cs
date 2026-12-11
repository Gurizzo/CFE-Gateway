using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CfeGateway.Nucleo;
using CfeGateway.Servicio;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace CfeGateway.Pruebas;

/// <summary>
/// Levanta el servicio completo en memoria (API + vigilante de carpetas) con una configuración temporal.
/// Las peticiones con la cabecera X-Prueba-Local se tratan como hechas desde la misma PC (para /admin).
/// </summary>
public class FabricaGateway : WebApplicationFactory<Program>
{
    public const string ClaveDemo = ClienteApi.ClaveDemo;
    public const string ClaveOtro = "clave-de-otro-cliente-de-prueba-0001";

    private readonly CarpetaTemporal carpeta = new();

    public FabricaGateway() : this(null)
    {
    }

    /// <param name="urlApi">Dirección de la API en la configuración (null: la de por defecto, en esta PC).</param>
    protected FabricaGateway(string? urlApi)
    {
        Configuracion = carpeta.Configuracion();
        if (urlApi is not null)
            Configuracion.UrlApi = urlApi;
        Configuracion.Clientes = [ClienteApi.Demo(), new ClienteApi { Nombre = "otro", ClaveHash = ClienteApi.Hash(ClaveOtro) }];
        Configuracion.TamanioMaximoEntrada = 200_000;
        ArchivoConfiguracion = Path.Combine(carpeta.Ruta, "configuracion.json");
        Configuracion.Guardar(ArchivoConfiguracion);
    }

    public ConfiguracionPipeline Configuracion { get; }
    public string ArchivoConfiguracion { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Gateway:ArchivoConfiguracion", ArchivoConfiguracion);
        builder.ConfigureServices(servicios => servicios.AddSingleton<IStartupFilter, FiltroLocal>());
    }

    public HttpClient Cliente(string? clave = ClaveDemo)
    {
        var cliente = CreateClient();
        if (clave is not null)
            cliente.DefaultRequestHeaders.Add(ApiGateway.CabeceraClave, clave);
        return cliente;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            carpeta.Dispose();
    }

    private sealed class FiltroLocal : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> siguiente) => app =>
        {
            app.Use((contexto, proximo) =>
            {
                if (contexto.Request.Headers.ContainsKey("X-Prueba-Local"))
                    contexto.Connection.RemoteIpAddress = IPAddress.Loopback;
                return proximo(contexto);
            });
            siguiente(app);
        };
    }
}

public class PruebasApi(FabricaGateway fabrica) : IClassFixture<FabricaGateway>
{
    private static readonly JsonSerializerOptions Json = Nucleo.Modelo.EntradaComprobante.OpcionesJson;

    private static StringContent ComoJson(string json) => new(json, Encoding.UTF8, "application/json");

    private static StringContent Ejemplo(string nombre) => ComoJson(EjemplosDemo.Leer(nombre));

    private static async Task<RespuestaSolicitud> Leer(HttpResponseMessage respuesta) =>
        (await respuesta.Content.ReadFromJsonAsync<RespuestaSolicitud>(Json))!;

    [Fact]
    public async Task SaludResponde_SinClave()
    {
        var respuesta = await fabrica.Cliente(clave: null).GetAsync("/salud");
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Contains("\"ok\"", await respuesta.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("una-clave-que-no-existe")]
    [InlineData("DEMO-CLAVE-DE-EJEMPLO-NO-USAR-EN-PRODUCCION")]
    public async Task SinClaveValida_Responde401(string? clave)
    {
        var cliente = fabrica.Cliente(clave: null);
        if (clave is not null)
            cliente.DefaultRequestHeaders.TryAddWithoutValidation(ApiGateway.CabeceraClave, clave);

        var post = await cliente.PostAsync("/cfe", Ejemplo("01-e-ticket-almacen.json"));
        var get = await cliente.GetAsync("/cfe/cualquiera");
        var validar = await cliente.PostAsync("/validar", new StringContent("<a/>", Encoding.UTF8, "application/xml"));

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, validar.StatusCode);
        Assert.Contains("ApiKey", post.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public void BuscarCliente_ComparaLaClaveExacta()
    {
        var clientes = fabrica.Configuracion.Clientes.Append(new ClienteApi { Nombre = "sin-clave", ClaveHash = "" }).ToList();
        Assert.Equal("demo", ApiGateway.BuscarCliente(ClienteApi.ClaveDemo, clientes)?.Nombre);
        Assert.Equal("otro", ApiGateway.BuscarCliente(FabricaGateway.ClaveOtro, clientes)?.Nombre);
        Assert.Null(ApiGateway.BuscarCliente("", clientes));
        Assert.Null(ApiGateway.BuscarCliente(ClienteApi.ClaveDemo + " ", clientes));
        Assert.Null(ApiGateway.BuscarCliente(ClienteApi.ClaveDemo, clientes, admitirDemo: false));
        Assert.Equal("otro", ApiGateway.BuscarCliente(FabricaGateway.ClaveOtro, clientes, admitirDemo: false)?.Nombre);
    }

    [Fact]
    public async Task PostCfe_ProcesaTodoYGetDevuelveXmlPdfYAcuse()
    {
        var cliente = fabrica.Cliente();
        var respuesta = await cliente.PostAsync("/cfe", Ejemplo("02-e-factura-servicios.json"));

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var creada = await Leer(respuesta);
        Assert.Equal(EstadosSolicitud.Archivado, creada.Estado);
        Assert.Matches(@"^111-A-\d{7}$", creada.IdCfe);
        Assert.Equal($"/cfe/{creada.Id}", respuesta.Headers.Location!.OriginalString);
        Assert.Null(creada.XmlFirmado); // el POST no trae el contenido; el GET sí
        Assert.Contains("SIMULACIÓN", creada.Aviso);

        var completa = (await cliente.GetFromJsonAsync<RespuestaSolicitud>($"/cfe/{creada.Id}", Json))!;
        Assert.Equal(5, completa.Historial.Count);
        Assert.Contains("<Signature xmlns=\"http://www.w3.org/2000/09/xmldsig#\"", completa.XmlFirmado);
        Assert.Contains("ACKCFE", completa.Acuse);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(Convert.FromBase64String(completa.PdfBase64!)[..4]));
        Assert.DoesNotContain(fabrica.Configuracion.CarpetaRaiz, JsonSerializer.Serialize(completa, Json)); // sin rutas del servidor

        var pdf = await cliente.GetAsync(completa.Enlaces.Pdf);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        var xml = await cliente.GetStringAsync(completa.Enlaces.Xml);
        Assert.Equal(completa.XmlFirmado, xml);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync(completa.Enlaces.Acuse)).StatusCode);
    }

    [Fact]
    public async Task ElXmlDevueltoPasaLaValidacionYUnoAlteradoNo()
    {
        var cliente = fabrica.Cliente();
        var creada = await Leer(await cliente.PostAsync("/cfe", Ejemplo("04-e-ticket-con-cedula.json")));
        var xml = await cliente.GetStringAsync($"/cfe/{creada.Id}/xml");

        var bueno = await (await cliente.PostAsync("/validar", new StringContent(xml, Encoding.UTF8, "application/xml"))).Content.ReadAsStringAsync();
        using (var informe = JsonDocument.Parse(bueno))
        {
            Assert.True(informe.RootElement.GetProperty("esValido").GetBoolean(), bueno);
            Assert.Contains("CERTIFICADO DE PRUEBA", informe.RootElement.GetProperty("firma").GetProperty("certificado").GetProperty("sujeto").GetString());
        }

        var alterado = System.Text.RegularExpressions.Regex.Replace(xml, "<MntPagar>[^<]+</MntPagar>", "<MntPagar>0.01</MntPagar>");
        var malo = await (await cliente.PostAsync("/validar", new StringContent(alterado, Encoding.UTF8, "text/xml"))).Content.ReadAsStringAsync();
        using var informeMalo = JsonDocument.Parse(malo);
        Assert.False(informeMalo.RootElement.GetProperty("esValido").GetBoolean());
        Assert.False(informeMalo.RootElement.GetProperty("firma").GetProperty("valida").GetBoolean());
    }

    [Fact]
    public async Task UnCfeRechazadoPorLaDgiSimuladaTraeElAcuseConElMotivo()
    {
        var cliente = fabrica.Cliente();
        var respuesta = await Leer(await cliente.PostAsync("/cfe", Ejemplo("07-rechazo-monto-excesivo.json")));

        Assert.Equal(EstadosSolicitud.Rechazado, respuesta.Estado);
        Assert.Equal(4, respuesta.Etapa);
        var completa = (await cliente.GetFromJsonAsync<RespuestaSolicitud>($"/cfe/{respuesta.Id}", Json))!;
        Assert.Contains("E06", completa.Acuse);
        Assert.NotNull(completa.XmlFirmado);
        Assert.Null(completa.PdfBase64);
    }

    [Fact]
    public async Task UnComprobanteConDatosInvalidosTerminaEnError()
    {
        var respuesta = await Leer(await fabrica.Cliente().PostAsync("/cfe", Ejemplo("05-error-rut-invalido.json")));
        Assert.Equal(EstadosSolicitud.Error, respuesta.Estado);
        Assert.Equal(1, respuesta.Etapa);
        Assert.Contains("RUT", respuesta.Mensaje);
        Assert.Null(respuesta.Enlaces.Xml);
    }

    [Fact]
    public async Task JsonMalArmado_Responde400SinGastarNumero()
    {
        var antes = Directory.GetFiles(fabrica.Configuracion.RutaEntrada).Length;
        var respuesta = await fabrica.Cliente().PostAsync("/cfe", ComoJson("{\"tipoCfe\": 111, "));
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal("application/problem+json", respuesta.Content.Headers.ContentType!.MediaType);
        Assert.Equal(antes, Directory.GetFiles(fabrica.Configuracion.RutaEntrada).Length);
    }

    [Fact]
    public async Task FormatoNoSoportado_Responde415()
    {
        var respuesta = await fabrica.Cliente().PostAsync("/cfe", new StringContent("a;b;c", Encoding.UTF8, "text/csv"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, respuesta.StatusCode);
    }

    [Fact]
    public async Task ContenidoDemasiadoGrande_Responde413()
    {
        var grande = new string(' ', 300_000);
        var cfe = await fabrica.Cliente().PostAsync("/cfe", ComoJson("{" + grande + "}"));
        var validar = await fabrica.Cliente().PostAsync("/validar", new StringContent("<a>" + grande + "</a>", Encoding.UTF8, "application/xml"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, cfe.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, validar.StatusCode);
    }

    [Fact]
    public async Task CadaClienteVeSoloSusSolicitudes()
    {
        var creada = await Leer(await fabrica.Cliente().PostAsync("/cfe?esperar=false", Ejemplo("01-e-ticket-almacen.json")));
        var otro = fabrica.Cliente(FabricaGateway.ClaveOtro);

        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"/cfe/{creada.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"/cfe/{creada.Id}/pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fabrica.Cliente().GetAsync("/cfe/20261211-000000-noexiste")).StatusCode);
    }

    [Fact]
    public async Task SinEsperar_Responde202YDespuesSeConsulta()
    {
        var cliente = fabrica.Cliente();
        var respuesta = await cliente.PostAsync("/cfe?esperar=false", Ejemplo("03-e-factura-dolares.json"));
        Assert.Equal(HttpStatusCode.Accepted, respuesta.StatusCode);
        var id = (await Leer(respuesta)).Id;

        RespuestaSolicitud? estado = null;
        for (var intento = 0; intento < 100 && estado?.Estado != EstadosSolicitud.Archivado; intento++)
        {
            await Task.Delay(100);
            estado = await cliente.GetFromJsonAsync<RespuestaSolicitud>($"/cfe/{id}?incluirContenido=false", Json);
        }
        Assert.Equal(EstadosSolicitud.Archivado, estado!.Estado);
        Assert.Null(estado.PdfBase64);
        Assert.NotNull(estado.Enlaces.Pdf);
    }

    [Fact]
    public async Task Admin_ExigeEstaPcYLaClaveDeAdministracion()
    {
        var clave = (await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(fabrica.ArchivoConfiguracion)!, ServicioGateway.NombreArchivoClaveAdmin))).Trim();
        var cliente = fabrica.Cliente(clave: null);

        // TestServer no tiene IP remota: sin la marca de "local" se trata como de afuera.
        var deAfuera = new HttpRequestMessage(HttpMethod.Get, "/admin/estado");
        deAfuera.Headers.Add(ApiGateway.CabeceraAdmin, clave);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.SendAsync(deAfuera)).StatusCode);

        var sinClave = new HttpRequestMessage(HttpMethod.Get, "/admin/estado");
        sinClave.Headers.Add("X-Prueba-Local", "1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.SendAsync(sinClave)).StatusCode);

        var conClaveDeCliente = new HttpRequestMessage(HttpMethod.Get, "/admin/estado");
        conClaveDeCliente.Headers.Add("X-Prueba-Local", "1");
        conClaveDeCliente.Headers.Add(ApiGateway.CabeceraAdmin, ClienteApi.ClaveDemo);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.SendAsync(conClaveDeCliente)).StatusCode);

        var bien = new HttpRequestMessage(HttpMethod.Get, "/admin/estado");
        bien.Headers.Add("X-Prueba-Local", "1");
        bien.Headers.Add(ApiGateway.CabeceraAdmin, clave);
        var respuesta = await cliente.SendAsync(bien);
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var estado = (await respuesta.Content.ReadFromJsonAsync<EstadoGateway>(Json))!;
        Assert.True(estado.EnMarcha);
        Assert.True(estado.HayClienteDemo);
        Assert.Contains(estado.Carpetas, c => c.Clave == "validacion");
    }

    [Fact]
    public async Task OpenApiDocumentaLaClaveYNoMuestraAdmin()
    {
        var documento = await fabrica.Cliente(clave: null).GetStringAsync("/openapi/v1.json");
        Assert.Contains("\"/cfe\"", documento);
        Assert.Contains("\"/validar\"", documento);
        Assert.Contains("X-Api-Key", documento);
        Assert.DoesNotContain("/admin", documento);
        Assert.Contains(ClienteApi.ClaveDemo, documento); // API solo local y con demo: se documenta la clave de prueba
        var swagger = await fabrica.Cliente(clave: null).GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
    }
}

/// <summary>El mismo servicio, pero con la API escuchando en todas las interfaces (fuera de esta PC).</summary>
public sealed class FabricaGatewayPublica() : FabricaGateway("http://0.0.0.0:5080");

public class PruebasApiPublica(FabricaGatewayPublica fabrica) : IClassFixture<FabricaGatewayPublica>
{
    [Fact]
    public async Task FueraDeEstaPcSeIgnoraElClienteDeDemo()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await fabrica.Cliente(ClienteApi.ClaveDemo).GetAsync("/cfe/inexistente")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fabrica.Cliente(FabricaGateway.ClaveOtro).GetAsync("/cfe/inexistente")).StatusCode);
    }

    [Fact]
    public async Task FueraDeEstaPcNoHaySwaggerNiOpenApi()
    {
        var cliente = fabrica.Cliente(clave: null);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync("/swagger/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync("/openapi/v1.json")).StatusCode);
    }
}

public class PruebasClientesYConfiguracion
{
    [Theory]
    [InlineData("http://localhost:5080", true)]
    [InlineData("http://127.0.0.1:5080", true)]
    [InlineData("http://[::1]:5080", true)]
    [InlineData("http://localhost:5080;http://127.0.0.1:5081", true)]
    [InlineData("http://0.0.0.0:5080", false)]
    [InlineData("http://+:5080", false)]
    [InlineData("http://*:5080", false)]
    [InlineData("http://servidor-ejemplo:5080", false)]
    [InlineData("http://localhost:5080;http://0.0.0.0:5081", false)]
    [InlineData("", false)]
    public void EsSoloLocalReconoceLoopback(string urls, bool esperado) =>
        Assert.Equal(esperado, ConfiguracionPipeline.EsSoloLocal(urls));

    [Fact]
    public void LaClaveSeGuardaComoHashYLasViejasSeMigran()
    {
        using var carpeta = new CarpetaTemporal();
        var archivo = Path.Combine(carpeta.Ruta, "config", "configuracion.json");
        Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
        const string vieja = "clave-vieja-en-claro-de-prueba-0001";
        File.WriteAllText(archivo, $$"""{"clientes":[{"nombre":"viejo","clave":"{{vieja}}"}]}""");

        var datos = ConfiguracionPipeline.Cargar(archivo);
        Assert.Equal(ClienteApi.Hash(vieja), datos.Clientes[0].ClaveHash);
        Assert.DoesNotContain(vieja, File.ReadAllText(archivo));
        Assert.Equal("viejo", ApiGateway.BuscarCliente(vieja, datos.Clientes)?.Nombre);

        var nueva = ServicioGateway.CrearCliente(archivo, "nuevo");
        Assert.StartsWith("cfe_", nueva);
        Assert.DoesNotContain(nueva, File.ReadAllText(archivo));
        Assert.Equal("nuevo", ApiGateway.BuscarCliente(nueva, ConfiguracionPipeline.Cargar(archivo).Clientes)?.Nombre);
        Assert.Throws<InvalidOperationException>(() => ServicioGateway.CrearCliente(archivo, "NUEVO"));
    }

    [Fact]
    public void LaCarpetaDeConfiguracionNoHeredaPermisosDeUsuarios()
    {
        if (OperatingSystem.IsWindows())
            RevisarPermisos();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RevisarPermisos()
    {
        using var carpeta = new CarpetaTemporal();
        var protegida = Path.Combine(carpeta.Ruta, "datos-app");
        new ConfiguracionPipeline().Guardar(Path.Combine(protegida, "configuracion.json"));

        var acl = System.IO.FileSystemAclExtensions.GetAccessControl(new DirectoryInfo(protegida));
        Assert.True(acl.AreAccessRulesProtected);
        var permitidos = new HashSet<string>
        {
            new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null).Value,
            new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null).Value,
            System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value,
        };
        var reglas = acl.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))
            .Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
        Assert.NotEmpty(reglas);
        foreach (var regla in reglas)
            Assert.Contains(regla.IdentityReference.Value, permitidos);
    }
}
