using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using FacturadorCfe.Nucleo;

namespace FacturadorCfe.App;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Avisar([CallerMemberName] string? propiedad = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propiedad));

    protected bool Cambiar<T>(ref T campo, T valor, [CallerMemberName] string? propiedad = null)
    {
        if (EqualityComparer<T>.Default.Equals(campo, valor))
            return false;
        campo = valor;
        Avisar(propiedad);
        return true;
    }
}

/// <summary>Tarjeta de una carpeta del recorrido: contador, último error y botón para abrirla.</summary>
public sealed class VistaCarpeta : Observable
{
    private int procesados;
    private int conError;
    private int enCarpeta;
    private string ultimoError = "";
    private string ultimoMensaje = "Sin actividad todavía.";
    private string ruta = "";

    public required string Numero { get; init; }
    public required string Titulo { get; init; }
    public required string Descripcion { get; init; }
    public required string Patron { get; init; }
    public Etapa? Etapa { get; init; }
    public bool MuestraContadores => Etapa is not null;

    public string Ruta { get => ruta; set => Cambiar(ref ruta, value); }
    public int Procesados { get => procesados; set => Cambiar(ref procesados, value); }
    public int ConError { get => conError; set => Cambiar(ref conError, value); }
    public int EnCarpeta { get => enCarpeta; set => Cambiar(ref enCarpeta, value); }

    public string UltimoError
    {
        get => ultimoError;
        set { if (Cambiar(ref ultimoError, value)) Avisar(nameof(TieneError)); }
    }

    public bool TieneError => ultimoError.Length > 0;
    public string UltimoMensaje { get => ultimoMensaje; set => Cambiar(ref ultimoMensaje, value); }
}

/// <summary>Una línea del registro de actividad.</summary>
public sealed record EventoVista(string Hora, string Etapa, string Archivo, string Mensaje, bool Exito)
{
    public string Icono => Exito ? "✔" : "✖";
}

public sealed class VistaPrincipal : Observable
{
    private bool enMarcha;
    private string estadoXsd = "";
    private bool faltanXsd;
    private bool ocupado;

    public ObservableCollection<VistaCarpeta> Carpetas { get; } = [];
    public ObservableCollection<EventoVista> Actividad { get; } = [];

    public bool EnMarcha
    {
        get => enMarcha;
        set { if (Cambiar(ref enMarcha, value)) { Avisar(nameof(TextoBotonMarcha)); Avisar(nameof(TextoEstado)); } }
    }

    public string TextoBotonMarcha => EnMarcha ? "Pausar" : "Vigilar carpetas";
    public string TextoEstado => EnMarcha ? "Vigilando las carpetas" : "En pausa";

    public string EstadoXsd { get => estadoXsd; set => Cambiar(ref estadoXsd, value); }
    public bool FaltanXsd { get => faltanXsd; set => Cambiar(ref faltanXsd, value); }
    public bool Ocupado { get => ocupado; set => Cambiar(ref ocupado, value); }

    public void Registrar(EventoVista evento)
    {
        Actividad.Insert(0, evento);
        while (Actividad.Count > 300)
            Actividad.RemoveAt(Actividad.Count - 1);
    }
}
