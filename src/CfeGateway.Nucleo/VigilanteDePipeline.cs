using System.Threading.Channels;

namespace CfeGateway.Nucleo;

/// <summary>
/// Vigila las cinco carpetas con FileSystemWatcher y procesa los archivos de a uno, en orden.
/// Además revisa las carpetas cada pocos segundos por si Windows se perdió algún aviso.
/// </summary>
public sealed class VigilanteDePipeline : IDisposable
{
    private readonly ProcesadorDePipeline procesador;
    private readonly Channel<(Etapa Etapa, string Ruta)> cola = Channel.CreateUnbounded<(Etapa, string)>(new() { SingleReader = true });
    private readonly HashSet<string> pendientes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock candado = new();
    private readonly List<FileSystemWatcher> vigilantes = [];
    private CancellationTokenSource? cancelacion;
    private Timer? revision;
    private Task? trabajador;

    /// <summary>Se dispara (en un hilo de fondo) cada vez que un archivo termina una etapa.</summary>
    public event Action<ResultadoEtapa>? ArchivoProcesado;

    /// <summary>Avisos que no son de un comprobante (por ejemplo, faltan los XSD).</summary>
    public event Action<Etapa, string>? Aviso;

    public VigilanteDePipeline(ProcesadorDePipeline procesador) => this.procesador = procesador;

    public bool EnMarcha => trabajador is not null;

    public void Iniciar()
    {
        if (EnMarcha)
            return;
        cancelacion = new CancellationTokenSource();
        lock (candado)
            pendientes.Clear();
        foreach (var etapa in Enum.GetValues<Etapa>())
        {
            var vigilante = new FileSystemWatcher(procesador.Carpeta(etapa))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                IncludeSubdirectories = false,
            };
            foreach (var extension in procesador.Extensiones(etapa))
                vigilante.Filters.Add("*" + extension);
            vigilante.Created += (_, e) => Encolar(etapa, e.FullPath);
            vigilante.Renamed += (_, e) => Encolar(etapa, e.FullPath);
            vigilante.Changed += (_, e) => Encolar(etapa, e.FullPath);
            vigilante.Error += (_, _) => RevisarCarpetas();
            vigilante.EnableRaisingEvents = true;
            vigilantes.Add(vigilante);
        }
        trabajador = Task.Run(() => TrabajarAsync(cancelacion.Token));
        revision = new Timer(_ => RevisarCarpetas(), null, TimeSpan.Zero, TimeSpan.FromSeconds(5));
    }

    /// <summary>Encola todo lo que haya en las carpetas.</summary>
    public void RevisarCarpetas()
    {
        foreach (var etapa in Enum.GetValues<Etapa>())
        {
            var carpeta = procesador.Carpeta(etapa);
            if (!Directory.Exists(carpeta))
                continue;
            foreach (var ruta in Directory.EnumerateFiles(carpeta).Where(r => procesador.EsDeEtapa(etapa, r)).Order())
                Encolar(etapa, ruta);
        }
    }

    private void Encolar(Etapa etapa, string ruta)
    {
        if (!procesador.EsDeEtapa(etapa, ruta))
            return;
        lock (candado)
        {
            if (!pendientes.Add(ruta))
                return;
        }
        cola.Writer.TryWrite((etapa, ruta));
    }

    private async Task TrabajarAsync(CancellationToken token)
    {
        try
        {
            await foreach (var (etapa, ruta) in cola.Reader.ReadAllAsync(token))
            {
                try
                {
                    if (!File.Exists(ruta) || !await EsperarArchivoLibreAsync(ruta, token))
                        continue;
                    var resultado = procesador.Procesar(etapa, ruta);
                    ArchivoProcesado?.Invoke(resultado);
                }
                catch (FaltanEsquemasException ex)
                {
                    Aviso?.Invoke(etapa, ex.Message);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Otro programa lo tiene abierto: se reintenta en la próxima revisión.
                    Aviso?.Invoke(etapa, $"{Path.GetFileName(ruta)}: {ex.Message}");
                }
                finally
                {
                    lock (candado)
                        pendientes.Remove(ruta);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Espera a que quien copia el archivo termine de escribirlo.</summary>
    public static async Task<bool> EsperarArchivoLibreAsync(string ruta, CancellationToken token)
    {
        for (var intento = 0; intento < 40; intento++)
        {
            try
            {
                using var _ = new FileStream(ruta, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (IOException)
            {
                await Task.Delay(250, token);
            }
        }
        return false;
    }

    public void Detener()
    {
        revision?.Dispose();
        revision = null;
        foreach (var vigilante in vigilantes)
            vigilante.Dispose();
        vigilantes.Clear();
        cancelacion?.Cancel();
        try { trabajador?.Wait(TimeSpan.FromSeconds(10)); }
        catch (AggregateException) { }
        trabajador = null;
        cancelacion?.Dispose();
        cancelacion = null;
    }

    public void Dispose() => Detener();
}
