using System.IO.Compression;
using System.Xml;
using System.Xml.Schema;

namespace FacturadorCfe.Nucleo;

/// <summary>
/// Esquemas XSD oficiales de DGI. No se incluyen en el repositorio porque DGI no publica una licencia
/// que permita redistribuirlos: se descargan del portal de e-Factura o el usuario los copia a mano.
/// </summary>
public static class EsquemasDgi
{
    public const string Version = "1.44.2";
    public const string UrlDescarga = "https://www.efactura.dgi.gub.uy/files/xsds_fe_1_44_2-zip?es";

    /// <summary>Archivos necesarios para validar un CFE.</summary>
    public static readonly string[] ArchivosNecesarios =
        ["CFEDGI.xsd", "CFEType.xsd", "DGITypes.xsd", "xmldsig-core-schema.xsd", "xenc-schema.xsd"];

    private static readonly Lock Candado = new();
    private static readonly Dictionary<string, XmlSchemaSet> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static bool EstanDisponibles(string carpeta) =>
        ArchivosNecesarios.All(a => File.Exists(Path.Combine(carpeta, a)));

    public static string Faltantes(string carpeta) =>
        string.Join(", ", ArchivosNecesarios.Where(a => !File.Exists(Path.Combine(carpeta, a))));

    /// <summary>Descarga el zip oficial y extrae solo los .xsd (y version.txt) en la carpeta.</summary>
    public static async Task DescargarAsync(string carpeta, CancellationToken cancelacion = default)
    {
        Directory.CreateDirectory(carpeta);
        using var cliente = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        cliente.DefaultRequestHeaders.UserAgent.ParseAdd("FacturadorCFE/1.0");
        var bytes = await cliente.GetByteArrayAsync(UrlDescarga, cancelacion);
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        foreach (var entrada in zip.Entries)
        {
            var nombre = Path.GetFileName(entrada.FullName);
            var sirve = nombre.EndsWith(".xsd", StringComparison.OrdinalIgnoreCase) || nombre.Equals("version.txt", StringComparison.OrdinalIgnoreCase);
            if (nombre.Length == 0 || !sirve)
                continue;
            // Solo el nombre del archivo: nada de rutas del zip (evita escribir fuera de la carpeta).
            entrada.ExtractToFile(Path.Combine(carpeta, nombre), overwrite: true);
        }
        if (!EstanDisponibles(carpeta))
            throw new InvalidOperationException($"El zip de DGI no trajo: {Faltantes(carpeta)}.");
        lock (Candado)
            Cache.Remove(carpeta);
    }

    /// <summary>Conjunto de esquemas compilado con la raíz &lt;CFE&gt; (CFEDGI.xsd).</summary>
    public static XmlSchemaSet Cargar(string carpeta)
    {
        lock (Candado)
        {
            if (Cache.TryGetValue(carpeta, out var existente))
                return existente;
            if (!EstanDisponibles(carpeta))
                throw new FileNotFoundException(
                    $"Faltan los XSD de DGI en {carpeta} ({Faltantes(carpeta)}). Descargalos desde la app o copiá el zip oficial v{Version}.");

            var lectura = new XmlReaderSettings
            {
                // xmldsig-core-schema.xsd trae un DTD interno: se procesa, pero sin bajar nada de internet.
                DtdProcessing = DtdProcessing.Parse,
                XmlResolver = new ResolvedorLocal(carpeta),
            };
            var conjunto = new XmlSchemaSet { XmlResolver = new ResolvedorLocal(carpeta) };
            using (var lector = XmlReader.Create(Path.Combine(carpeta, "CFEDGI.xsd"), lectura))
                conjunto.Add("http://cfe.dgi.gub.uy", lector);
            conjunto.Compile();
            Cache[carpeta] = conjunto;
            return conjunto;
        }
    }

    /// <summary>Resuelve includes e imports solo dentro de la carpeta de los XSD; lo remoto queda vacío.</summary>
    private sealed class ResolvedorLocal(string carpeta) : XmlUrlResolver
    {
        private readonly string raiz = Path.GetFullPath(carpeta);

        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            if (absoluteUri.IsFile)
            {
                var ruta = Path.GetFullPath(absoluteUri.LocalPath);
                if (ruta.StartsWith(raiz, StringComparison.OrdinalIgnoreCase))
                    return File.OpenRead(ruta);
            }
            // DTD externo de W3C u otra cosa fuera de la carpeta: no se descarga.
            return new MemoryStream();
        }
    }
}
