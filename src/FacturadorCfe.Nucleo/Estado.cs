using System.Text.Json;
using FacturadorCfe.Nucleo.Modelo;

namespace FacturadorCfe.Nucleo;

/// <summary>Un JSON chico en la carpeta de estado, con acceso serializado.</summary>
internal sealed class ArchivoDeEstado<T>(string ruta) where T : new()
{
    private static readonly Lock Candado = new();

    public TResultado Modificar<TResultado>(Func<T, TResultado> cambio)
    {
        lock (Candado)
        {
            var datos = File.Exists(ruta)
                ? JsonSerializer.Deserialize<T>(File.ReadAllText(ruta), EntradaComprobante.OpcionesJson) ?? new T()
                : new T();
            var resultado = cambio(datos);
            Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
            var temporal = ruta + ".tmp";
            File.WriteAllText(temporal, JsonSerializer.Serialize(datos, EntradaComprobante.OpcionesJson));
            File.Move(temporal, ruta, overwrite: true);
            return resultado;
        }
    }
}

/// <summary>Asigna números correlativos dentro del rango de cada CAE.</summary>
public sealed class NumeradorCae(string carpetaEstado)
{
    private readonly ArchivoDeEstado<Dictionary<string, int>> archivo = new(Path.Combine(carpetaEstado, "numeracion.json"));

    public int Siguiente(ConstanciaCae constancia)
    {
        var clave = $"{constancia.TipoCfe}-{constancia.Serie}-{constancia.NumeroCae}";
        return archivo.Modificar(numeros =>
        {
            var siguiente = numeros.TryGetValue(clave, out var ultimo) ? ultimo + 1 : constancia.Desde;
            if (siguiente > constancia.Hasta)
                throw new ErrorDeComprobante($"Se agotó el rango del CAE {constancia.NumeroCae} ({constancia.Desde}–{constancia.Hasta}).");
            numeros[clave] = siguiente;
            return siguiente;
        });
    }
}

/// <summary>Lo que "DGI" (simulada) ya recibió, para detectar CFE repetidos.</summary>
public sealed class RegistroDeEnvios(string carpetaEstado)
{
    private readonly ArchivoDeEstado<HashSet<string>> archivo = new(Path.Combine(carpetaEstado, "enviados-simulacion.json"));

    /// <summary>Anota el CFE; devuelve false si ya estaba.</summary>
    public bool Registrar(string ruc, int tipo, string serie, int numero) =>
        archivo.Modificar(enviados => enviados.Add($"{ruc}-{tipo}-{serie}-{numero}"));
}
