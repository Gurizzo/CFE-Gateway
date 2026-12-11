using System.Text;
using CfeGateway.Nucleo.Modelo;

namespace CfeGateway.Nucleo.Entradas;

/// <summary>
/// Convierte lo que manda un cliente (en un formato dado) al comprobante del gateway.
/// Los canales (API web, carpetas) no saben de formatos: le piden al <see cref="RegistroDeAdaptadores"/>
/// el adaptador que corresponde a la extensión del archivo o al Content-Type de la petición.
/// </summary>
/// <remarks>
/// Para sumar un formato nuevo (por ejemplo CSV o Excel): una clase que implemente esta interfaz
/// y agregarla en <see cref="RegistroDeAdaptadores.PorDefecto"/>. El resto del recorrido no cambia.
/// </remarks>
public interface IAdaptadorDeEntrada
{
    /// <summary>Nombre corto del formato ("json", "csv"…).</summary>
    string Formato { get; }

    /// <summary>Extensiones de archivo que atiende, con punto (".json").</summary>
    IReadOnlyList<string> Extensiones { get; }

    /// <summary>Content-Types de la API que atiende ("application/json").</summary>
    IReadOnlyList<string> TiposDeContenido { get; }

    /// <summary>Lee el contenido. Si está mal armado lanza <see cref="ErrorDeComprobante"/> o la excepción del formato.</summary>
    EntradaComprobante Leer(Stream contenido);
}

/// <summary>El formato propio del gateway: un JSON por comprobante (ver README).</summary>
public sealed class AdaptadorJson : IAdaptadorDeEntrada
{
    public string Formato => "json";
    public IReadOnlyList<string> Extensiones { get; } = [".json"];
    public IReadOnlyList<string> TiposDeContenido { get; } = ["application/json", "text/json"];

    public EntradaComprobante Leer(Stream contenido)
    {
        using var lector = new StreamReader(contenido, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return EntradaComprobante.Leer(lector.ReadToEnd());
    }
}

// Lugar para adaptadores futuros (no implementados todavía):
// - AdaptadorCsv: ".csv" / "text/csv", una línea por ítem con las columnas del comprobante.
// - AdaptadorExcel: ".xlsx", con una librería de licencia libre (por ejemplo ClosedXML, MIT).

/// <summary>Elige el adaptador por extensión o por Content-Type.</summary>
public sealed class RegistroDeAdaptadores(IEnumerable<IAdaptadorDeEntrada> adaptadores)
{
    private readonly IReadOnlyList<IAdaptadorDeEntrada> lista = adaptadores.ToList();

    public static RegistroDeAdaptadores PorDefecto { get; } = new([new AdaptadorJson()]);

    public IReadOnlyList<IAdaptadorDeEntrada> Todos => lista;

    public IEnumerable<string> Extensiones => lista.SelectMany(a => a.Extensiones).Distinct(StringComparer.OrdinalIgnoreCase);

    public IAdaptadorDeEntrada? PorExtension(string rutaOExtension)
    {
        var extension = Path.GetExtension(rutaOExtension);
        if (extension.Length == 0)
            extension = rutaOExtension;
        return lista.FirstOrDefault(a => a.Extensiones.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Acepta "application/json; charset=utf-8".</summary>
    public IAdaptadorDeEntrada? PorTipoDeContenido(string? tipo)
    {
        var limpio = tipo?.Split(';')[0].Trim();
        return string.IsNullOrEmpty(limpio)
            ? null
            : lista.FirstOrDefault(a => a.TiposDeContenido.Contains(limpio, StringComparer.OrdinalIgnoreCase));
    }
}
