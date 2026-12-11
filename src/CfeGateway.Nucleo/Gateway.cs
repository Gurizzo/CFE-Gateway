using CfeGateway.Nucleo.Entradas;

namespace CfeGateway.Nucleo;

public sealed record EventoActividad(DateTimeOffset Momento, string Origen, string Archivo, bool Exito, string Mensaje, string? IdSolicitud);

public sealed record EstadoCarpeta(string Clave, string Nombre, string Ruta, int EnCarpeta, int Procesados, int Fallados, string? UltimoError);

/// <summary>Foto del gateway para la consola de administración.</summary>
public sealed record EstadoGateway(
    bool EnMarcha,
    string CarpetaRaiz,
    string CarpetaXsd,
    bool XsdDisponibles,
    string VersionXsd,
    bool HayClienteDemo,
    IReadOnlyList<EstadoCarpeta> Carpetas,
    IReadOnlyList<EventoActividad> Actividad,
    IReadOnlyList<string> Avisos);

/// <summary>
/// El corazón del servicio: une el pipeline por carpetas, el seguimiento de solicitudes y la carpeta de validación.
/// Los canales de entrada (API, carpetas) le entregan los comprobantes; no procesa nada por su cuenta fuera del vigilante.
/// </summary>
public sealed class Gateway : IDisposable
{
    private const int MaximoActividad = 200;
    private readonly Func<DateTimeOffset> reloj;
    private readonly Lock candado = new();
    private readonly LinkedList<EventoActividad> actividad = new();
    private readonly LinkedList<string> avisos = new();
    private readonly Dictionary<string, (int Procesados, int Fallados, string? UltimoError)> contadores = [];

    public Gateway(ConfiguracionPipeline configuracion, Func<DateTimeOffset>? reloj = null, RegistroDeAdaptadores? adaptadores = null)
    {
        Configuracion = configuracion;
        this.reloj = reloj ?? HoraUruguay.Ahora;
        Procesador = new ProcesadorDePipeline(configuracion, this.reloj, adaptadores);
        Solicitudes = new RegistroDeSolicitudes(configuracion.RutaEstado, this.reloj);
        Vigilante = new VigilanteDePipeline(Procesador);
        Validacion = new VigilanteDeValidacion(configuracion, this.reloj);

        Vigilante.ArchivoProcesado += AlProcesar;
        Vigilante.Aviso += (etapa, mensaje) => Avisar($"{(int)etapa}. {ProcesadorDePipeline.Nombre(etapa)}: {mensaje}");
        Validacion.Informado += AlInformar;
        Validacion.Aviso += mensaje => Avisar($"Validación: {mensaje}");
    }

    public ConfiguracionPipeline Configuracion { get; }
    public ProcesadorDePipeline Procesador { get; }
    public RegistroDeSolicitudes Solicitudes { get; }
    public VigilanteDePipeline Vigilante { get; }
    public VigilanteDeValidacion Validacion { get; }
    public RegistroDeAdaptadores Adaptadores => Procesador.Adaptadores;
    public bool EnMarcha => Vigilante.EnMarcha;

    /// <summary>Cada vez que una solicitud cambia de estado.</summary>
    public event Action<Solicitud>? SolicitudActualizada;

    public void Iniciar()
    {
        if (EnMarcha)
            return;
        Vigilante.Iniciar();
        Validacion.Iniciar();
    }

    public void Detener()
    {
        Vigilante.Detener();
        Validacion.Detener();
    }

    /// <summary>
    /// Recibe un comprobante de un canal: lo lee con el adaptador (para rechazar enseguida lo mal armado),
    /// anota la solicitud y deja el archivo en la carpeta de entrada para que siga el recorrido normal.
    /// </summary>
    public Solicitud Recibir(byte[] contenido, IAdaptadorDeEntrada adaptador, string cliente, string canal)
    {
        if (contenido.LongLength > Configuracion.TamanioMaximoEntrada)
            throw new Modelo.ErrorDeComprobante($"Supera el tamaño máximo de entrada ({Configuracion.TamanioMaximoEntrada:N0} bytes).");
        using (var flujo = new MemoryStream(contenido, writable: false))
            _ = adaptador.Leer(flujo);

        var id = Solicitudes.NuevoId();
        var nombre = id + adaptador.Extensiones[0];
        var solicitud = Solicitudes.Registrar(id, cliente, canal, adaptador.Formato, nombre);
        var destino = Path.Combine(Configuracion.RutaEntrada, nombre);
        Directory.CreateDirectory(Configuracion.RutaEntrada);
        File.WriteAllBytes(destino + ".tmp", contenido);
        File.Move(destino + ".tmp", destino);
        Registrar(new EventoActividad(reloj(), "Recepción", nombre, true, $"Recibido por {canal} de {cliente}.", id));
        return solicitud;
    }

    /// <summary>Espera a que la solicitud termine (archivada, rechazada o con error) o a que pase el tiempo.</summary>
    public async Task<Solicitud?> EsperarFinAsync(string id, TimeSpan espera, CancellationToken token = default)
    {
        var limite = DateTime.UtcNow + espera;
        while (true)
        {
            var solicitud = Solicitudes.Obtener(id);
            if (solicitud is null || EstadosSolicitud.EsFinal(solicitud.Estado) || DateTime.UtcNow >= limite)
                return solicitud;
            await Task.Delay(100, token);
        }
    }

    public InformeDeValidacion ValidarXml(Stream contenido, string nombre) =>
        ValidadorDeXml.Validar(contenido, nombre, EsquemasDgi.Cargar(Configuracion.CarpetaXsd), reloj(),
            CertificadoDePrueba.HuellaLocal(Configuracion.RutaEstado));

    /// <summary>Copia los comprobantes de ejemplo a la carpeta de entrada (canal "carpetas").</summary>
    public int CargarDemo()
    {
        var cantidad = EjemplosDemo.CopiarA(Configuracion.RutaEntrada);
        Registrar(new EventoActividad(reloj(), "Demo", "", true, $"Se copiaron {cantidad} comprobantes de ejemplo a la entrada.", null));
        return cantidad;
    }

    public async Task DescargarXsdAsync(CancellationToken token = default)
    {
        await EsquemasDgi.DescargarAsync(Configuracion.CarpetaXsd, token);
        Registrar(new EventoActividad(reloj(), "XSD", "", true, $"XSD de DGI v{EsquemasDgi.Version} descargados.", null));
        Vigilante.RevisarCarpetas();
    }

    public EstadoGateway Estado()
    {
        var c = Configuracion;
        var carpetas = new List<EstadoCarpeta>();
        lock (candado)
        {
            foreach (var etapa in Enum.GetValues<Etapa>())
            {
                var ruta = Procesador.Carpeta(etapa);
                var (procesados, fallados, ultimo) = contadores.GetValueOrDefault(etapa.ToString());
                carpetas.Add(new EstadoCarpeta(etapa.ToString().ToLowerInvariant(), $"{(int)etapa}. {ProcesadorDePipeline.Nombre(etapa)}", ruta,
                    Contar(ruta, r => Procesador.EsDeEtapa(etapa, r)), procesados, fallados, ultimo));
            }
            var (validados, invalidos, ultimoInvalido) = contadores.GetValueOrDefault("validacion");
            carpetas.Add(new EstadoCarpeta("validacion", "Validación de XML", c.RutaValidacion,
                Contar(c.RutaValidacion, r => r.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)), validados, invalidos, ultimoInvalido));
            carpetas.Add(new EstadoCarpeta("errores", "Errores", c.RutaErrores,
                Contar(c.RutaErrores, r => !r.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)), 0, 0, null));
            carpetas.Add(new EstadoCarpeta("archivo", "Archivo (PDF)", c.RutaArchivo,
                Contar(Path.Combine(c.RutaArchivo, "pdf"), r => r.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase), recursivo: true), 0, 0, null));
            return new EstadoGateway(EnMarcha, c.CarpetaRaiz, c.CarpetaXsd, EsquemasDgi.EstanDisponibles(c.CarpetaXsd), EsquemasDgi.Version,
                c.Clientes.Any(x => x.EsDemo), carpetas, [.. actividad], [.. avisos]);
        }
    }

    private void AlProcesar(ResultadoEtapa r)
    {
        var solicitud = Solicitudes.Anotar(r);
        lock (candado)
        {
            var clave = r.Etapa.ToString();
            var (procesados, fallados, ultimo) = contadores.GetValueOrDefault(clave);
            contadores[clave] = r.Exito
                ? (procesados + 1, fallados, ultimo)
                : (procesados, fallados + 1, $"{r.Momento:HH:mm:ss} · {r.Archivo}: {r.Mensaje}");
        }
        Registrar(new EventoActividad(r.Momento, $"{(int)r.Etapa}. {ProcesadorDePipeline.Nombre(r.Etapa)}", r.Archivo, r.Exito, r.Mensaje, solicitud?.Id));
        if (solicitud is not null)
            SolicitudActualizada?.Invoke(solicitud);
    }

    private void AlInformar(InformeDeValidacion informe)
    {
        lock (candado)
        {
            var (validos, invalidos, ultimo) = contadores.GetValueOrDefault("validacion");
            contadores["validacion"] = informe.EsValido
                ? (validos + 1, invalidos, ultimo)
                : (validos, invalidos + 1, $"{informe.Fecha:HH:mm:ss} · {informe.Archivo}: {informe.Conclusion}");
        }
        Registrar(new EventoActividad(informe.Fecha, "Validación", informe.Archivo, informe.EsValido, informe.Conclusion, null));
    }

    private void Registrar(EventoActividad evento)
    {
        lock (candado)
        {
            actividad.AddFirst(evento);
            while (actividad.Count > MaximoActividad)
                actividad.RemoveLast();
        }
    }

    private void Avisar(string mensaje)
    {
        lock (candado)
        {
            var texto = $"{reloj():HH:mm:ss} · {mensaje}";
            // No repetir el mismo aviso una y otra vez (la revisión corre cada 5 s).
            if (avisos.First?.Value.EndsWith(mensaje, StringComparison.Ordinal) == true)
                return;
            avisos.AddFirst(texto);
            while (avisos.Count > 20)
                avisos.RemoveLast();
        }
    }

    private static int Contar(string carpeta, Func<string, bool> filtro, bool recursivo = false)
    {
        if (!Directory.Exists(carpeta))
            return 0;
        try
        {
            return Directory.EnumerateFiles(carpeta, "*", recursivo ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).Count(filtro);
        }
        catch (IOException)
        {
            return 0;
        }
    }

    public void Dispose()
    {
        Detener();
        Vigilante.Dispose();
        Validacion.Dispose();
    }
}
