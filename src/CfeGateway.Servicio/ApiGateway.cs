using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CfeGateway.Nucleo;
using CfeGateway.Nucleo.Entradas;
using CfeGateway.Nucleo.Modelo;

namespace CfeGateway.Servicio;

public sealed record EnlacesSolicitud(string Estado, string? Xml, string? Pdf, string? Acuse);

/// <summary>Lo que la API devuelve de una solicitud. No incluye rutas del servidor.</summary>
public sealed record RespuestaSolicitud(
    string Id,
    string Estado,
    string? IdCfe,
    int Etapa,
    string Mensaje,
    DateTimeOffset Recibido,
    DateTimeOffset Actualizado,
    IReadOnlyList<PasoSolicitud> Historial,
    EnlacesSolicitud Enlaces,
    string? XmlFirmado = null,
    string? Acuse = null,
    string? PdfBase64 = null)
{
    public string Aviso => "SIMULACIÓN – SIN VALIDEZ FISCAL: envío a DGI simulado, CAE inventado y firma con certificado de prueba.";
}

public sealed record CambioDeConfiguracion(string CarpetaRaiz);

public static class ApiGateway
{
    public const string CabeceraClave = "X-Api-Key";
    public const string CabeceraAdmin = "X-Admin-Clave";
    private const string ClaveCliente = "cfe-gateway.cliente";
    private static readonly TimeSpan EsperaMaxima = TimeSpan.FromSeconds(30);

    public static void Mapear(WebApplication app)
    {
        app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
        app.MapGet("/salud", (ServicioGateway s) => Results.Ok(new
        {
            estado = "ok",
            version = typeof(ApiGateway).Assembly.GetName().Version?.ToString(3),
            enMarcha = s.Actual.EnMarcha,
            xsdDisponibles = EsquemasDgi.EstanDisponibles(s.Configuracion.CarpetaXsd),
        })).WithTags("Servicio").WithSummary("Estado del servicio (sin clave).");

        var api = app.MapGroup("").AddEndpointFilter(ExigirClaveDeCliente).WithTags("Comprobantes");

        // Los Content-Type aceptados salen de los adaptadores de entrada registrados.
        var tipos = RegistroDeAdaptadores.PorDefecto.Todos.SelectMany(x => x.TiposDeContenido).ToArray();
        api.MapPost("/cfe", RecibirAsync)
            .Accepts<EntradaComprobante>(tipos[0], tipos[1..])
            .Produces<RespuestaSolicitud>(StatusCodes.Status201Created)
            .Produces<RespuestaSolicitud>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .WithSummary("Recibe un comprobante (JSON) y lo procesa: XML, XSD, firma, envío simulado y PDF.")
            .WithDescription("Por defecto espera hasta 30 s a que termine y devuelve 201 con el resultado; con esperar=false, o si tarda más, devuelve 202 y se consulta con GET /cfe/{id}.");

        api.MapGet("/cfe/{id}", Obtener)
            .Produces<RespuestaSolicitud>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Estado de una solicitud, con el XML firmado, el acuse simulado y el PDF (en base64) cuando están.");

        api.MapGet("/cfe/{id}/xml", (string id, HttpContext c, ServicioGateway s) => Archivo(id, "xml", "application/xml", c, s))
            .WithSummary("XML firmado del CFE.");
        api.MapGet("/cfe/{id}/pdf", (string id, HttpContext c, ServicioGateway s) => Archivo(id, "pdf", "application/pdf", c, s))
            .WithSummary("PDF de la representación impresa (simulación).");
        api.MapGet("/cfe/{id}/acuse", (string id, HttpContext c, ServicioGateway s) => Archivo(id, "acuse", "application/xml", c, s))
            .WithSummary("Acuse de recibo SIMULADO de DGI.");

        api.MapPost("/validar", ValidarAsync)
            .Accepts<string>("application/xml", "text/xml")
            .Produces<InformeDeValidacion>()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .WithTags("Validación")
            .WithSummary("Revisa un XML: si cumple el XSD de DGI y si la firma XMLDSig es válida. No lo procesa ni lo archiva.");

        var admin = app.MapGroup("/admin").AddEndpointFilter(ExigirAdministrador).ExcludeFromDescription();
        admin.MapGet("/estado", (ServicioGateway s) => Results.Ok(s.Actual.Estado()));
        admin.MapGet("/solicitudes", (ServicioGateway s, int? cantidad) => Results.Ok(s.Actual.Solicitudes.Ultimas(Math.Clamp(cantidad ?? 50, 1, 500))));
        admin.MapPost("/demo", (ServicioGateway s) => Results.Ok(new { copiados = s.Actual.CargarDemo() }));
        admin.MapPost("/pausar", (ServicioGateway s) => { s.Detener(); return Results.Ok(new { enMarcha = false }); });
        admin.MapPost("/reanudar", (ServicioGateway s) => { s.Iniciar(); return Results.Ok(new { enMarcha = true }); });
        admin.MapPost("/xsd", async (ServicioGateway s, CancellationToken token) =>
        {
            try
            {
                await s.Actual.DescargarXsdAsync(token);
                return Results.Ok(new { descargados = true, version = EsquemasDgi.Version });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException)
            {
                return Results.Problem($"No se pudieron descargar los XSD de DGI: {ex.Message}", statusCode: StatusCodes.Status502BadGateway);
            }
        });
        admin.MapPut("/configuracion", (CambioDeConfiguracion cambio, ServicioGateway s) =>
        {
            if (string.IsNullOrWhiteSpace(cambio.CarpetaRaiz) || !Path.IsPathFullyQualified(cambio.CarpetaRaiz))
                return Results.Problem("La carpeta raíz tiene que ser una ruta completa.", statusCode: StatusCodes.Status400BadRequest);
            s.CambiarRaiz(cambio.CarpetaRaiz);
            return Results.Ok(s.Actual.Estado());
        });
    }

    private static async Task<IResult> RecibirAsync(HttpContext contexto, ServicioGateway servicio, bool? esperar, CancellationToken token)
    {
        var gateway = servicio.Actual;
        var adaptador = gateway.Adaptadores.PorTipoDeContenido(contexto.Request.ContentType);
        if (adaptador is null)
            return Results.Problem($"Formato no soportado: \"{contexto.Request.ContentType}\". Formatos: " +
                                   string.Join(", ", gateway.Adaptadores.Todos.SelectMany(a => a.TiposDeContenido)) + ".",
                statusCode: StatusCodes.Status415UnsupportedMediaType);

        var contenido = await LeerCuerpoAsync(contexto.Request, servicio.Configuracion.TamanioMaximoEntrada, token);
        if (contenido is null)
            return MuyGrande(servicio);

        Solicitud solicitud;
        try
        {
            solicitud = gateway.Recibir(contenido, adaptador, Cliente(contexto), "api");
        }
        catch (Exception ex) when (ex is ErrorDeComprobante or JsonException or FormatException)
        {
            return Results.Problem(ex.Message, title: "El comprobante está mal armado.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (esperar != false)
            solicitud = await gateway.EsperarFinAsync(solicitud.Id, EsperaMaxima, token) ?? solicitud;
        var respuesta = Armar(solicitud, incluirContenido: false);
        var ubicacion = $"/cfe/{solicitud.Id}";
        return EstadosSolicitud.EsFinal(solicitud.Estado)
            ? Results.Created(ubicacion, respuesta)
            : Results.Accepted(ubicacion, respuesta);
    }

    private static IResult Obtener(string id, HttpContext contexto, ServicioGateway servicio, bool? incluirContenido)
    {
        var solicitud = DelCliente(id, contexto, servicio);
        return solicitud is null
            ? NoExiste(id)
            : Results.Ok(Armar(solicitud, incluirContenido != false));
    }

    private static IResult Archivo(string id, string clave, string tipo, HttpContext contexto, ServicioGateway servicio)
    {
        var solicitud = DelCliente(id, contexto, servicio);
        if (solicitud is null)
            return NoExiste(id);
        var ruta = RutaDisponible(solicitud, clave);
        return ruta is null
            ? Results.Problem($"La solicitud {id} todavía no tiene {clave}.", statusCode: StatusCodes.Status404NotFound)
            : Results.File(ruta, tipo, $"{solicitud.IdCfe ?? id}{(clave == "acuse" ? ".acuse.xml" : "." + clave)}");
    }

    private static async Task<IResult> ValidarAsync(HttpContext contexto, ServicioGateway servicio, ILogger<ServicioGateway> registro, CancellationToken token)
    {
        var contenido = await LeerCuerpoAsync(contexto.Request, servicio.Configuracion.TamanioMaximoEntrada, token);
        if (contenido is null)
            return MuyGrande(servicio);
        try
        {
            using var flujo = new MemoryStream(contenido, writable: false);
            return Results.Ok(servicio.Actual.ValidarXml(flujo, "petición"));
        }
        catch (FileNotFoundException ex)
        {
            // La ruta queda solo en el registro del servicio: no se le muestra al cliente.
            registro.LogWarning("POST /validar sin XSD: {Motivo}", ex.Message);
            return Results.Problem("Faltan los XSD de DGI en el servidor.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    // ---- Armado de respuestas ----

    private static RespuestaSolicitud Armar(Solicitud s, bool incluirContenido)
    {
        var baseUrl = $"/cfe/{s.Id}";
        var xml = RutaDisponible(s, "xml");
        var pdf = RutaDisponible(s, "pdf");
        var acuse = RutaDisponible(s, "acuse");
        return new RespuestaSolicitud(
            s.Id, s.Estado, s.IdCfe, s.Etapa, s.Mensaje, s.Recibido, s.Actualizado, s.Historial,
            new EnlacesSolicitud(baseUrl, xml is null ? null : baseUrl + "/xml", pdf is null ? null : baseUrl + "/pdf", acuse is null ? null : baseUrl + "/acuse"),
            incluirContenido && xml is not null ? File.ReadAllText(xml, Encoding.UTF8) : null,
            incluirContenido && acuse is not null ? File.ReadAllText(acuse, Encoding.UTF8) : null,
            incluirContenido && pdf is not null ? Convert.ToBase64String(File.ReadAllBytes(pdf)) : null);
    }

    /// <summary>El XML se entrega solo cuando ya está firmado (archivado o rechazado por la DGI simulada).</summary>
    private static string? RutaDisponible(Solicitud s, string clave)
    {
        if (clave == "xml" && s.Estado is not (EstadosSolicitud.Archivado or EstadosSolicitud.Rechazado))
            return null;
        return s.Archivos.TryGetValue(clave, out var ruta) && File.Exists(ruta) ? ruta : null;
    }

    private static Solicitud? DelCliente(string id, HttpContext contexto, ServicioGateway servicio)
    {
        var solicitud = servicio.Actual.Solicitudes.Obtener(id);
        // Cada cliente ve solo lo suyo: lo ajeno responde igual que lo inexistente.
        return solicitud is not null && solicitud.Cliente == Cliente(contexto) ? solicitud : null;
    }

    private static IResult NoExiste(string id) =>
        Results.Problem($"No existe la solicitud {id}.", statusCode: StatusCodes.Status404NotFound);

    private static IResult MuyGrande(ServicioGateway s) =>
        Results.Problem($"El contenido supera el máximo de {s.Configuracion.TamanioMaximoEntrada:N0} bytes.", statusCode: StatusCodes.Status413PayloadTooLarge);

    /// <summary>Lee el cuerpo con tope (además del límite de Kestrel). Null si se pasa.</summary>
    private static async Task<byte[]?> LeerCuerpoAsync(HttpRequest pedido, long maximo, CancellationToken token)
    {
        if (pedido.ContentLength > maximo)
            return null;
        using var memoria = new MemoryStream();
        var bufer = new byte[81920];
        int leidos;
        try
        {
            while ((leidos = await pedido.Body.ReadAsync(bufer, token)) > 0)
            {
                if (memoria.Length + leidos > maximo)
                    return null;
                memoria.Write(bufer, 0, leidos);
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return null;
        }
        return memoria.ToArray();
    }

    // ---- Autenticación ----

    private static string Cliente(HttpContext contexto) => (string)contexto.Items[ClaveCliente]!;

    /// <summary>Cabecera X-Api-Key con la clave de un cliente de la configuración.</summary>
    private static async ValueTask<object?> ExigirClaveDeCliente(EndpointFilterInvocationContext contexto, EndpointFilterDelegate siguiente)
    {
        var http = contexto.HttpContext;
        var servicio = http.RequestServices.GetRequiredService<ServicioGateway>();
        var cliente = BuscarCliente(http.Request.Headers[CabeceraClave].ToString(), servicio.Configuracion.Clientes, admitirDemo: servicio.ApiSoloLocal);
        if (cliente is null)
        {
            http.Response.Headers.WWWAuthenticate = $"ApiKey header=\"{CabeceraClave}\"";
            return Results.Problem($"Falta la cabecera {CabeceraClave} o la clave no es válida.", statusCode: StatusCodes.Status401Unauthorized);
        }
        http.Items[ClaveCliente] = cliente.Nombre;
        return await siguiente(contexto);
    }

    /// <param name="admitirDemo">false cuando la API escucha fuera de esta PC: la clave de demo es pública.</param>
    public static ClienteApi? BuscarCliente(string clave, IEnumerable<ClienteApi> clientes, bool admitirDemo = true)
    {
        if (string.IsNullOrEmpty(clave))
            return null;
        var recibida = SHA256.HashData(Encoding.UTF8.GetBytes(clave));
        ClienteApi? encontrado = null;
        // Se comparan todas, en tiempo constante, para no dar pistas por el tiempo de respuesta.
        foreach (var cliente in clientes)
        {
            if (cliente.ClaveHash.Length != 64 || (cliente.EsDemo && !admitirDemo))
                continue;
            byte[] guardada;
            try { guardada = Convert.FromHexString(cliente.ClaveHash); }
            catch (FormatException) { continue; }
            if (CryptographicOperations.FixedTimeEquals(recibida, guardada))
                encontrado ??= cliente;
        }
        return encontrado;
    }

    /// <summary>/admin: solo desde esta PC y con la clave de administración (la cabecera propia frena pedidos de otras páginas web).</summary>
    private static async ValueTask<object?> ExigirAdministrador(EndpointFilterInvocationContext contexto, EndpointFilterDelegate siguiente)
    {
        var http = contexto.HttpContext;
        var servicio = http.RequestServices.GetRequiredService<ServicioGateway>();
        var ip = http.Connection.RemoteIpAddress;
        if (ip is null || !IPAddress.IsLoopback(ip))
            return Results.Problem("La administración solo se puede usar desde la misma PC.", statusCode: StatusCodes.Status403Forbidden);
        var recibida = Encoding.UTF8.GetBytes(http.Request.Headers[CabeceraAdmin].ToString());
        var esperada = Encoding.UTF8.GetBytes(servicio.ClaveAdministracion);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(recibida), SHA256.HashData(esperada)))
            return Results.Problem($"Falta la cabecera {CabeceraAdmin} o no es válida.", statusCode: StatusCodes.Status401Unauthorized);
        return await siguiente(contexto);
    }
}
