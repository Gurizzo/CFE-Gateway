using CfeGateway.Nucleo;
using CfeGateway.Servicio;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.OpenApi;

// CFE-Gateway: atiende la API web y vigila las carpetas. Corre como servicio de Windows
// (sc.exe create … binPath= "…\CfeGateway.Servicio.exe") o en consola para desarrollo.
// Tildes bien en la consola. Como servicio de Windows no hay consola: se ignora.
try { Console.OutputEncoding = System.Text.Encoding.UTF8; }
catch (IOException) { }
// CfeGateway.Servicio.exe nuevo-cliente <nombre> [--Gateway:ArchivoConfiguracion=…]: crea un cliente de la API
// con una clave al azar. En la configuración queda solo el hash; la clave se muestra esta única vez.
if (args is ["nuevo-cliente", ..])
{
    var opcionesCliente = new ConfigurationBuilder().AddCommandLine(args.Skip(2).ToArray()).Build();
    var archivo = ServicioGateway.RutaDelArchivo(opcionesCliente);
    try
    {
        var nombre = args.Length > 1 ? args[1] : "";
        var clave = ServicioGateway.CrearCliente(archivo, nombre);
        Console.WriteLine($"Cliente «{nombre}» creado en {archivo}.");
        Console.WriteLine("Clave (se muestra SOLO esta vez; guardala ahora, en la configuración queda únicamente su hash):");
        Console.WriteLine(clave);
        return 0;
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"No se pudo crear el cliente: {ex.Message}");
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
builder.Host.UseWindowsService(opciones => opciones.ServiceName = "CFE-Gateway");

// La dirección sale de la configuración del gateway, salvo que se pase --urls o ASPNETCORE_URLS.
if (string.IsNullOrEmpty(builder.Configuration["urls"]))
    builder.WebHost.UseUrls(ConfiguracionPipeline.Cargar(ServicioGateway.RutaDelArchivo(builder.Configuration)).UrlApi);

builder.Services.AddSingleton<ServicioGateway>();
builder.Services.AddHostedService<TrabajadorGateway>();
builder.Services.AddOptions<KestrelServerOptions>()
    .Configure<ServicioGateway>((kestrel, servicio) => kestrel.Limits.MaxRequestBodySize = servicio.Configuracion.TamanioMaximoEntrada);
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(opciones =>
    opciones.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull);
builder.Services.AddOpenApi(opciones => opciones.AddDocumentTransformer((documento, contexto, _) =>
{
    var servicio = contexto.ApplicationServices.GetRequiredService<ServicioGateway>();
    documento.Info = new OpenApiInfo
    {
        Title = "CFE-Gateway",
        Version = "v1",
        Description = "Gateway de comprobantes fiscales electrónicos de Uruguay (SIMULACIÓN – SIN VALIDEZ FISCAL). " +
                      "Recibe el comprobante, arma el XML, lo valida con los XSD de DGI, lo firma, simula el envío y genera el PDF.",
    };
    documento.Components ??= new OpenApiComponents();
    documento.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
    documento.Components.SecuritySchemes["ClaveApi"] = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Name = ApiGateway.CabeceraClave,
        // La clave de demo solo se muestra si el cliente de demo está habilitado (API solo en esta PC).
        Description = servicio.DemoHabilitado
            ? $"Clave del cliente. En la demo: {ClienteApi.ClaveDemo} (pública, solo para probar)."
            : "Clave del cliente.",
    };
    documento.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("ClaveApi", documento)] = [] }];
    return Task.CompletedTask;
}));

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
// Swagger y el documento OpenAPI solo si la API escucha únicamente en esta PC.
static bool SoloLocal(HttpContext contexto) => contexto.RequestServices.GetRequiredService<ServicioGateway>().ApiSoloLocal;
app.UseWhen(SoloLocal, rama => rama.UseSwaggerUI(opciones =>
{
    opciones.SwaggerEndpoint("/openapi/v1.json", "CFE-Gateway v1");
    opciones.RoutePrefix = "swagger";
    opciones.DocumentTitle = "CFE-Gateway – API";
}));
app.MapOpenApi().AddEndpointFilter(async (contexto, siguiente) =>
    SoloLocal(contexto.HttpContext) ? await siguiente(contexto) : Results.NotFound());
ApiGateway.Mapear(app);
app.Run();
return 0;

/// <summary>Para las pruebas de integración (WebApplicationFactory).</summary>
public partial class Program;
