using System.Security.Cryptography;
using System.Text.Json;
using CfeGateway.Nucleo.Modelo;

namespace CfeGateway.Nucleo;

public static class EstadosSolicitud
{
    public const string Recibido = "recibido";
    public const string EnProceso = "en-proceso";
    /// <summary>Aceptado por la DGI simulada, con PDF y archivado.</summary>
    public const string Archivado = "archivado";
    /// <summary>La DGI simulada lo rechazó (etapa 4).</summary>
    public const string Rechazado = "rechazado";
    /// <summary>Falló en otra etapa (datos, XSD, firma, PDF).</summary>
    public const string Error = "error";

    public static bool EsFinal(string estado) => estado is Archivado or Rechazado or Error;
}

public sealed record PasoSolicitud(DateTimeOffset Momento, int Etapa, string NombreEtapa, bool Exito, string Mensaje);

/// <summary>Un comprobante que entró al gateway (por la API o por la carpeta de entrada) y su recorrido.</summary>
public sealed class Solicitud
{
    public string Id { get; set; } = "";
    public string Cliente { get; set; } = "";
    /// <summary>"api" o "carpetas".</summary>
    public string Canal { get; set; } = "";
    public string Formato { get; set; } = "";
    /// <summary>Nombre del archivo en la carpeta de entrada.</summary>
    public string ArchivoEntrada { get; set; } = "";
    public DateTimeOffset Recibido { get; set; }
    public DateTimeOffset Actualizado { get; set; }
    public string Estado { get; set; } = EstadosSolicitud.Recibido;
    /// <summary>"111-A-0000001" cuando ya tiene número.</summary>
    public string? IdCfe { get; set; }
    public int Etapa { get; set; }
    public string Mensaje { get; set; } = "";
    public Dictionary<string, string> Archivos { get; set; } = [];
    public List<PasoSolicitud> Historial { get; set; } = [];
}

/// <summary>
/// Sigue cada solicitud de punta a punta. Escucha los resultados del pipeline y guarda una ficha JSON
/// por solicitud en estado/solicitudes. Los archivos de las etapas 2 a 5 se reconocen por el id del CFE.
/// </summary>
public sealed class RegistroDeSolicitudes
{
    private readonly string carpeta;
    private readonly Func<DateTimeOffset> reloj;
    private readonly Lock candado = new();
    private readonly Dictionary<string, Solicitud> porId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> porArchivoEntrada = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> porIdCfe = new(StringComparer.OrdinalIgnoreCase);

    public RegistroDeSolicitudes(string carpetaEstado, Func<DateTimeOffset>? reloj = null)
    {
        carpeta = Path.Combine(carpetaEstado, "solicitudes");
        this.reloj = reloj ?? HoraUruguay.Ahora;
        Directory.CreateDirectory(carpeta);
        foreach (var archivo in Directory.EnumerateFiles(carpeta, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<Solicitud>(File.ReadAllText(archivo), EntradaComprobante.OpcionesJson) is { Id.Length: > 0 } s)
                    Indexar(s);
            }
            catch (JsonException)
            {
                // Una ficha dañada no impide arrancar.
            }
        }
    }

    /// <summary>Id corto, ordenable y difícil de adivinar: 20261211-153000-3f9a1c2b.</summary>
    public string NuevoId() =>
        $"{reloj():yyyyMMdd-HHmmss}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4))}";

    /// <summary>Anota una solicitud que llegó por la API, antes de dejar el archivo en la entrada.</summary>
    public Solicitud Registrar(string id, string cliente, string canal, string formato, string archivoEntrada)
    {
        var ahora = reloj();
        var solicitud = new Solicitud
        {
            Id = id, Cliente = cliente, Canal = canal, Formato = formato, ArchivoEntrada = archivoEntrada,
            Recibido = ahora, Actualizado = ahora, Estado = EstadosSolicitud.Recibido, Mensaje = "Recibido.",
        };
        lock (candado)
        {
            Indexar(solicitud);
            Guardar(solicitud);
        }
        return Copia(solicitud);
    }

    /// <summary>Actualiza la solicitud con lo que pasó en una etapa. Devuelve la solicitud (copia) o null si no se reconoce.</summary>
    public Solicitud? Anotar(ResultadoEtapa resultado)
    {
        lock (candado)
        {
            var solicitud = Buscar(resultado);
            if (solicitud is null)
                return null;
            if (resultado.IdCfe is { Length: > 0 } idCfe)
            {
                solicitud.IdCfe = idCfe;
                porIdCfe[idCfe] = solicitud.Id;
            }
            foreach (var (clave, ruta) in resultado.Archivos ?? new Dictionary<string, string>())
                if (clave != "entrada")
                    solicitud.Archivos[clave] = ruta;
            if (resultado.Exito)
                solicitud.Archivos.Remove("error");

            solicitud.Etapa = (int)resultado.Etapa;
            solicitud.Mensaje = resultado.Mensaje;
            solicitud.Actualizado = resultado.Momento;
            solicitud.Estado = resultado switch
            {
                { Exito: true, Etapa: Etapa.Pdf } => EstadosSolicitud.Archivado,
                { Exito: true } => EstadosSolicitud.EnProceso,
                { Etapa: Etapa.Enviar } => EstadosSolicitud.Rechazado,
                _ => EstadosSolicitud.Error,
            };
            solicitud.Historial.Add(new PasoSolicitud(resultado.Momento, (int)resultado.Etapa,
                ProcesadorDePipeline.Nombre(resultado.Etapa), resultado.Exito, resultado.Mensaje));
            Guardar(solicitud);
            return Copia(solicitud);
        }
    }

    public Solicitud? Obtener(string id)
    {
        lock (candado)
            return porId.TryGetValue(id, out var s) ? Copia(s) : null;
    }

    public IReadOnlyList<Solicitud> Ultimas(int cantidad)
    {
        lock (candado)
            return porId.Values.OrderByDescending(s => s.Actualizado).Take(cantidad).Select(Copia).ToList();
    }

    private Solicitud? Buscar(ResultadoEtapa resultado)
    {
        if (resultado.Etapa == Etapa.Entrada)
        {
            if (porArchivoEntrada.TryGetValue(resultado.Archivo, out var id) && porId.TryGetValue(id, out var deApi)
                && !EstadosSolicitud.EsFinal(deApi.Estado))
                return deApi;
            // Un archivo que alguien dejó directamente en la carpeta de entrada.
            var ahora = reloj();
            var nueva = new Solicitud
            {
                Id = NuevoId(), Cliente = "carpetas", Canal = "carpetas", Formato = Path.GetExtension(resultado.Archivo).TrimStart('.'),
                ArchivoEntrada = resultado.Archivo, Recibido = ahora, Actualizado = ahora,
            };
            Indexar(nueva);
            return nueva;
        }
        var idCfe = resultado.IdCfe ?? Path.GetFileNameWithoutExtension(resultado.Archivo);
        return porIdCfe.TryGetValue(idCfe, out var idSolicitud) && porId.TryGetValue(idSolicitud, out var s) ? s : null;
    }

    private void Indexar(Solicitud s)
    {
        porId[s.Id] = s;
        if (s.ArchivoEntrada.Length > 0)
            porArchivoEntrada[s.ArchivoEntrada] = s.Id;
        if (s.IdCfe is { Length: > 0 })
            porIdCfe[s.IdCfe] = s.Id;
    }

    private void Guardar(Solicitud s)
    {
        var ruta = Path.Combine(carpeta, s.Id + ".json");
        File.WriteAllText(ruta + ".tmp", JsonSerializer.Serialize(s, EntradaComprobante.OpcionesJson));
        File.Move(ruta + ".tmp", ruta, overwrite: true);
    }

    private static Solicitud Copia(Solicitud s) =>
        JsonSerializer.Deserialize<Solicitud>(JsonSerializer.Serialize(s, EntradaComprobante.OpcionesJson), EntradaComprobante.OpcionesJson)!;
}
