using CfeGateway.Nucleo;
using CfeGateway.Servicio;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.OpenApi;

// CFE-Gateway: atiende la API web y vigila las carpetas. Corre como servicio de Windows
// (sc.exe create … binPath= "…\CfeGateway.Servicio.exe") o en consola para desarrollo.
// Tildes bien en la consola. Como servicio de Windows no hay consola: se ignora.
try { Console.OutputEncoding = System.Text.Encoding.UTF8; }
catch (IOException) { }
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
builder.Services.AddOpenApi(opciones => opciones.AddDocumentTransformer((documento, _, _) =>
{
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
        Description = $"Clave del cliente. En la demo: {ClienteApi.ClaveDemo} (pública, solo para probar).",
    };
    documento.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("ClaveApi", documento)] = [] }];
    return Task.CompletedTask;
}));

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapOpenApi();
app.UseSwaggerUI(opciones =>
{
    opciones.SwaggerEndpoint("/openapi/v1.json", "CFE-Gateway v1");
    opciones.RoutePrefix = "swagger";
    opciones.DocumentTitle = "CFE-Gateway – API";
});
ApiGateway.Mapear(app);
app.Run();

/// <summary>Para las pruebas de integración (WebApplicationFactory).</summary>
public partial class Program;
