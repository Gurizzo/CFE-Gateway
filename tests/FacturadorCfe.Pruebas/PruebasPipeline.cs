using System.Text;
using FacturadorCfe.Nucleo;

namespace FacturadorCfe.Pruebas;

public class PruebasPipeline
{
    /// <summary>Recorre las cinco carpetas hasta que no quede nada por procesar.</summary>
    private static List<ResultadoEtapa> ProcesarTodo(ProcesadorDePipeline procesador)
    {
        var resultados = new List<ResultadoEtapa>();
        for (var vuelta = 0; vuelta < 10; vuelta++)
        {
            var hubo = false;
            foreach (var etapa in Enum.GetValues<Etapa>())
            {
                foreach (var archivo in Directory.GetFiles(procesador.Carpeta(etapa), "*" + ProcesadorDePipeline.Extension(etapa)).Order())
                {
                    resultados.Add(procesador.Procesar(etapa, archivo));
                    hubo = true;
                }
            }
            if (!hubo)
                return resultados;
        }
        throw new InvalidOperationException("El recorrido no terminó.");
    }

    private static string[] Archivos(string carpeta, string patron) =>
        Directory.Exists(carpeta) ? Directory.GetFiles(carpeta, patron).Select(f => Path.GetFileName(f)).Order().ToArray() : [];

    [Fact]
    public void RecorridoCompletoConLosEjemplosDelModoDemo()
    {
        using var carpeta = new CarpetaTemporal();
        var configuracion = carpeta.Configuracion();
        var procesador = new ProcesadorDePipeline(configuracion, () => Datos.Momento);
        Assert.Equal(7, EjemplosDemo.CopiarA(configuracion.RutaEntrada));

        var resultados = ProcesarTodo(procesador);

        // Todas las carpetas de trabajo quedan vacías.
        foreach (var etapa in Enum.GetValues<Etapa>())
            Assert.Empty(Directory.GetFiles(procesador.Carpeta(etapa)));

        // Cuatro CFE llegan al archivo, separados por año y mes de la fecha del comprobante.
        var archivo = configuracion.RutaArchivo;
        Assert.Equal(["101-A-0000001.xml"], Archivos(Path.Combine(archivo, "xml", "2026", "11"), "*.xml"));
        Assert.Equal(["101-A-0000001.pdf"], Archivos(Path.Combine(archivo, "pdf", "2026", "11"), "*.pdf"));
        Assert.Equal(["101-A-0000002.xml", "111-A-0000001.xml", "111-A-0000002.xml"], Archivos(Path.Combine(archivo, "xml", "2026", "12"), "*.xml"));
        Assert.Equal(["101-A-0000002.pdf", "111-A-0000001.pdf", "111-A-0000002.pdf"], Archivos(Path.Combine(archivo, "pdf", "2026", "12"), "*.pdf"));
        Assert.Equal(5, Directory.GetFiles(Path.Combine(archivo, "acuses"), "*.acuse.xml", SearchOption.AllDirectories).Length);
        Assert.Equal(7 - 1, Directory.GetFiles(Path.Combine(archivo, "json"), "*.json", SearchOption.AllDirectories).Length);

        foreach (var pdf in Directory.GetFiles(Path.Combine(archivo, "pdf"), "*.pdf", SearchOption.AllDirectories))
            Assert.StartsWith("%PDF", Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 4));

        // Los XML archivados están firmados y la firma verifica.
        foreach (var xml in Directory.GetFiles(Path.Combine(archivo, "xml"), "*.xml", SearchOption.AllDirectories))
            Assert.True(FirmadorCfe.Verificar(FirmadorCfe.Cargar(xml), out _), xml);

        // Tres van a errores, cada uno con su explicación.
        var errores = Archivos(configuracion.RutaErrores, "*.txt");
        Assert.Equal(3, errores.Length);
        var rut = Leer(configuracion.RutaErrores, "*05-error-rut-invalido.json.txt");
        Assert.Contains("Etapa: 1. Generar XML", rut);
        Assert.Contains("receptor con RUT válido", rut);
        var xsd = Leer(configuracion.RutaErrores, "*.xml.txt", "Etapa: 2");
        Assert.Contains("DomFiscal", xsd);
        var rechazo = Leer(configuracion.RutaErrores, "*.xml.txt", "Etapa: 4");
        Assert.Contains("E06", rechazo);

        Assert.Equal(3, resultados.Count(r => !r.Exito));
    }

    private static string Leer(string carpeta, string patron, string? contiene = null) =>
        Directory.GetFiles(carpeta, patron).Select(File.ReadAllText).Single(t => contiene is null || t.Contains(contiene));

    [Fact]
    public void ElArchivoVaPorAnioYMesConDosDigitos()
    {
        var ruta = Archivo.CarpetaDelMes(Path.Combine("C:", "raiz", "archivo"), "xml", new DateOnly(2027, 3, 9));
        Assert.EndsWith(Path.Combine("archivo", "xml", "2027", "03"), ruta);
    }

    [Fact]
    public void JsonInvalidoVaAErroresConExplicacion()
    {
        using var carpeta = new CarpetaTemporal();
        var configuracion = carpeta.Configuracion();
        var procesador = new ProcesadorDePipeline(configuracion, () => Datos.Momento);
        var ruta = Path.Combine(configuracion.RutaEntrada, "roto.json");
        File.WriteAllText(ruta, "{ \"tipoCfe\": 101, \"fecha\": \"no es fecha\" }");

        var resultado = procesador.Procesar(Etapa.Entrada, ruta);

        Assert.False(resultado.Exito);
        Assert.False(File.Exists(ruta));
        Assert.True(File.Exists(Path.Combine(configuracion.RutaErrores, "roto.json")));
        Assert.Contains("Motivo:", File.ReadAllText(Path.Combine(configuracion.RutaErrores, "roto.json.txt")));
    }

    [Fact]
    public void LosErroresNoGastanNumerosDelCae()
    {
        using var carpeta = new CarpetaTemporal();
        var configuracion = carpeta.Configuracion();
        var procesador = new ProcesadorDePipeline(configuracion, () => Datos.Momento);
        File.WriteAllText(Path.Combine(configuracion.RutaEntrada, "a.json"), EjemplosDemo.Leer("05-error-rut-invalido.json"));
        File.WriteAllText(Path.Combine(configuracion.RutaEntrada, "b.json"), EjemplosDemo.Leer("02-e-factura-servicios.json"));

        ProcesarTodo(procesador);

        Assert.True(File.Exists(Path.Combine(configuracion.RutaArchivo, "xml", "2026", "12", "111-A-0000001.xml")));
    }

    [Fact]
    public void SinXsdElArchivoEsperaEnSuCarpeta()
    {
        using var carpeta = new CarpetaTemporal();
        var configuracion = carpeta.Configuracion();
        configuracion.CarpetaXsd = Path.Combine(carpeta.Ruta, "sin-xsd");
        var procesador = new ProcesadorDePipeline(configuracion, () => Datos.Momento);
        File.WriteAllText(Path.Combine(configuracion.RutaEntrada, "t.json"), EjemplosDemo.Leer("01-e-ticket-almacen.json"));
        Assert.True(procesador.Procesar(Etapa.Entrada, Path.Combine(configuracion.RutaEntrada, "t.json")).Exito);

        var xml = Path.Combine(configuracion.RutaValidar, "101-A-0000001.xml");
        Assert.Throws<FaltanEsquemasException>(() => procesador.Procesar(Etapa.Validar, xml));
        Assert.True(File.Exists(xml));
    }

    [Fact]
    public async Task ElVigilanteMueveLosArchivosSolo()
    {
        using var carpeta = new CarpetaTemporal();
        var configuracion = carpeta.Configuracion();
        var procesador = new ProcesadorDePipeline(configuracion);
        using var vigilante = new VigilanteDePipeline(procesador);
        var resultados = new System.Collections.Concurrent.ConcurrentQueue<ResultadoEtapa>();
        vigilante.ArchivoProcesado += resultados.Enqueue;
        vigilante.Iniciar();

        File.WriteAllText(Path.Combine(configuracion.RutaEntrada, "ticket.json"), EjemplosDemo.Leer("01-e-ticket-almacen.json"));

        var pdf = Path.Combine(configuracion.RutaArchivo, "pdf", "2026", "11", "101-A-0000001.pdf");
        for (var i = 0; i < 120 && resultados.Count(r => r.Etapa == Etapa.Pdf) == 0; i++)
            await Task.Delay(250);

        Assert.True(File.Exists(pdf), string.Join(" | ", resultados.Select(r => $"{r.Etapa}: {r.Mensaje}")));
        Assert.Equal(5, resultados.Count(r => r.Exito));
    }
}

public class PruebasEnvioYPdf
{
    private static (ConfiguracionPipeline Configuracion, string Xml) CfeFirmado(CarpetaTemporal carpeta, Action<Nucleo.Modelo.EntradaComprobante>? cambio = null)
    {
        var configuracion = carpeta.Configuracion();
        configuracion.CrearCarpetas();
        var entrada = Datos.EFactura();
        cambio?.Invoke(entrada);
        var (doc, id) = GeneradorXmlCfe.Generar(entrada, configuracion.ConstanciaPara(111), 1, Datos.Momento);
        var ruta = Path.Combine(carpeta.Ruta, id.NombreBase + ".xml");
        doc.Save(ruta);
        using var certificado = CertificadoDePrueba.ObtenerOCrear(configuracion.RutaEstado);
        FirmadorCfe.FirmarArchivo(ruta, certificado, Datos.Momento);
        return (configuracion, ruta);
    }

    private static EnviadorDgiSimulado Enviador(ConfiguracionPipeline c) =>
        new(c, EsquemasDgi.Cargar(EsquemasDePrueba.Carpeta), new RegistroDeEnvios(c.RutaEstado));

    [Fact]
    public void EnvioSimuladoAceptaYDespuesDetectaElRepetido()
    {
        using var carpeta = new CarpetaTemporal();
        var (configuracion, xml) = CfeFirmado(carpeta);
        var enviador = Enviador(configuracion);

        var primero = enviador.Enviar(xml, Datos.Momento);
        Assert.True(primero.Aceptado);
        Assert.Equal("AE", primero.Estado);
        Assert.Equal(90000000111, primero.NumeroCae);

        var segundo = enviador.Enviar(xml, Datos.Momento);
        Assert.False(segundo.Aceptado);
        Assert.Equal("E02", Assert.Single(segundo.Motivos).Codigo);
    }

    [Fact]
    public void EnvioSimuladoRechazaFirmaAdulterada()
    {
        using var carpeta = new CarpetaTemporal();
        var (configuracion, xml) = CfeFirmado(carpeta);
        File.WriteAllText(xml, File.ReadAllText(xml).Replace("Cliente Ejemplo S.R.L.", "Cliente Cambiado S.R.L."));

        var acuse = Enviador(configuracion).Enviar(xml, Datos.Momento);

        Assert.False(acuse.Aceptado);
        Assert.Contains(acuse.Motivos, m => m.Codigo == "E04");
    }

    [Fact]
    public void ElAcuseDiceQueEsSimulado()
    {
        using var carpeta = new CarpetaTemporal();
        var (configuracion, xml) = CfeFirmado(carpeta);
        var acuse = Enviador(configuracion).Enviar(xml, Datos.Momento);
        var texto = EnviadorDgiSimulado.ComoXml(acuse, "210000000019").ToString();

        Assert.Contains("SIMULACIÓN – SIN VALIDEZ FISCAL", texto);
        Assert.Contains("90000000111 (SIMULADO)", texto);
        Assert.Contains("<Estado>AE</Estado>", texto);
    }

    [Fact]
    public void QrYCodigoDeSeguridadSegunDgi()
    {
        using var carpeta = new CarpetaTemporal();
        var (_, xml) = CfeFirmado(carpeta);
        var datos = LectorCfe.Leer(xml);

        var qr = GeneradorPdf.TextoQr(datos);

        Assert.StartsWith("https://www.efactura.dgi.gub.uy/consultaQR/cfe?210000000019,111,A,1,34672.70,11/12/2026,", qr);
        Assert.Equal(datos.Digest![..6], GeneradorPdf.CodigoDeSeguridad(datos));
    }

    [Fact]
    public void GeneraElPdf()
    {
        using var carpeta = new CarpetaTemporal();
        var (configuracion, xml) = CfeFirmado(carpeta);
        var pdf = Path.Combine(carpeta.Ruta, "factura.pdf");

        GeneradorPdf.Generar(LectorCfe.Leer(xml), configuracion, pdf);

        var bytes = File.ReadAllBytes(pdf);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.True(bytes.Length > 10_000);
        // El QR tiene que quedar como imagen dentro del PDF (y no el aviso de imagen inválida de MigraDoc).
        var texto = Encoding.Latin1.GetString(bytes);
        Assert.Matches(@"/Subtype\s*/Image", texto);
    }
}
