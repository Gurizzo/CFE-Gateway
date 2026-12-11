using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using CfeGateway.Nucleo;
using CfeGateway.Nucleo.Modelo;

namespace CfeGateway.Consola;

/// <summary>
/// Habla con el servicio CFE-Gateway por su API local de administración (/admin).
/// La dirección sale del archivo de configuración compartido y la clave, de clave-admin.txt al lado.
/// </summary>
public sealed class ClienteDelServicio : IDisposable
{
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public ClienteDelServicio()
    {
        ArchivoConfiguracion = ConfiguracionPipeline.ArchivoPorDefecto;
        Url = ConfiguracionPipeline.Cargar(ArchivoConfiguracion).UrlApi.TrimEnd('/');
        http.BaseAddress = new Uri(Url + "/");
    }

    public string ArchivoConfiguracion { get; }
    public string Url { get; }

    private string RutaClave => Path.Combine(Path.GetDirectoryName(ArchivoConfiguracion)!, "clave-admin.txt");

    public Task<EstadoGateway?> EstadoAsync(CancellationToken token = default) => Enviar<EstadoGateway>(HttpMethod.Get, "admin/estado", null, token);
    public Task DemoAsync() => Enviar<object>(HttpMethod.Post, "admin/demo", null);
    public Task DescargarXsdAsync() => Enviar<object>(HttpMethod.Post, "admin/xsd", null);
    public Task PausarAsync() => Enviar<object>(HttpMethod.Post, "admin/pausar", null);
    public Task ReanudarAsync() => Enviar<object>(HttpMethod.Post, "admin/reanudar", null);
    public Task CambiarRaizAsync(string carpeta) => Enviar<object>(HttpMethod.Put, "admin/configuracion", new { carpetaRaiz = carpeta });

    private async Task<T?> Enviar<T>(HttpMethod metodo, string ruta, object? cuerpo, CancellationToken token = default)
    {
        string claveAdmin;
        try
        {
            claveAdmin = (await File.ReadAllTextAsync(RutaClave, token)).Trim();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ServicioNoDisponibleException("El servicio todavía no se inició nunca con esta configuración (falta clave-admin.txt).");
        }
        catch (UnauthorizedAccessException)
        {
            throw new ServicioNoDisponibleException(
                $"Tu usuario no tiene permiso para leer {RutaClave}. Abrí la consola como administrador o dale permiso a tu usuario (ver INSTALAR.md).");
        }
        using var pedido = new HttpRequestMessage(metodo, ruta);
        pedido.Headers.Add("X-Admin-Clave", claveAdmin);
        if (cuerpo is not null)
            pedido.Content = JsonContent.Create(cuerpo);
        HttpResponseMessage respuesta;
        try
        {
            respuesta = await http.SendAsync(pedido, token);
        }
        catch (HttpRequestException ex)
        {
            throw new ServicioNoDisponibleException($"No responde {Url}: {ex.Message}");
        }
        using (respuesta)
        {
            if (!respuesta.IsSuccessStatusCode)
            {
                var detalle = await respuesta.Content.ReadAsStringAsync(token);
                throw new InvalidOperationException($"El servicio respondió {(int)respuesta.StatusCode}: {detalle}");
            }
            return await respuesta.Content.ReadFromJsonAsync<T>(EntradaComprobante.OpcionesJson, token);
        }
    }

    public void Dispose() => http.Dispose();
}

public sealed class ServicioNoDisponibleException(string mensaje) : Exception(mensaje);
