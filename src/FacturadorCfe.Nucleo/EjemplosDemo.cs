using System.Reflection;

namespace FacturadorCfe.Nucleo;

/// <summary>Comprobantes de ejemplo (datos inventados) que el "Modo demo" copia a la carpeta de entrada.</summary>
public static class EjemplosDemo
{
    private const string Prefijo = "Ejemplos.";

    public static IReadOnlyList<string> Nombres() =>
        typeof(EjemplosDemo).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefijo, StringComparison.Ordinal))
            .Select(n => n[Prefijo.Length..])
            .Order()
            .ToList();

    public static string Leer(string nombre)
    {
        using var flujo = typeof(EjemplosDemo).Assembly.GetManifestResourceStream(Prefijo + nombre)
                          ?? throw new FileNotFoundException($"No existe el ejemplo {nombre}.");
        using var lector = new StreamReader(flujo);
        return lector.ReadToEnd();
    }

    /// <summary>Copia los ejemplos a la carpeta (con un .tmp y renombre, para que el vigilante no los lea a medias).</summary>
    public static int CopiarA(string carpetaEntrada)
    {
        Directory.CreateDirectory(carpetaEntrada);
        var sello = DateTime.Now.ToString("HHmmss");
        var nombres = Nombres();
        foreach (var nombre in nombres)
        {
            var destino = Path.Combine(carpetaEntrada, $"demo-{sello}-{nombre}");
            File.WriteAllText(destino + ".tmp", Leer(nombre));
            File.Move(destino + ".tmp", destino, overwrite: true);
        }
        return nombres.Count;
    }
}
