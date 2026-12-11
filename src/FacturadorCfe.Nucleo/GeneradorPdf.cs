using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using QRCoder;

namespace FacturadorCfe.Nucleo;

/// <summary>
/// Representación impresa del CFE según el Formato de los CFE (capítulo "Formato de la representación impresa"):
/// emisor arriba a la izquierda, identificación del comprobante arriba a la derecha, receptor, cuerpo,
/// y en el pie el sello digital (QR), el código de seguridad, la resolución y los datos del CAE.
/// </summary>
public static class GeneradorPdf
{
    public const string Leyenda = "SIMULACIÓN – SIN VALIDEZ FISCAL";
    public const string UrlConsultaQr = "https://www.efactura.dgi.gub.uy/consultaQR/cfe";

    private static readonly CultureInfo Uy = CultureInfo.GetCultureInfo("es-UY");
    private static readonly Color Gris = new(0x55, 0x55, 0x55);
    private static readonly Color Rojo = new(0xB0, 0x1E, 0x1E);
    private static readonly Color Fondo = new(0xF2, 0xF2, 0xF2);

    static GeneradorPdf()
    {
        if (OperatingSystem.IsWindows())
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
    }

    /// <summary>
    /// Texto del QR: enlace a la consulta de DGI con RUC, tipo, serie, número, monto, fecha de firma (dd/mm/aaaa) y hash.
    /// Como el CFE es simulado, la consulta en DGI no lo va a encontrar.
    /// </summary>
    public static string TextoQr(DatosCfe d)
    {
        var monto = d.MontoAPagar.ToString("0.00", CultureInfo.InvariantCulture);
        var fecha = d.TmstFirma.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        return $"{UrlConsultaQr}?{d.RucEmisor},{d.Id.Tipo},{d.Id.Serie},{d.Id.Numero},{monto},{fecha},{Uri.EscapeDataString(d.Digest ?? "")}";
    }

    /// <summary>Los 6 primeros caracteres del hash, que van debajo del QR.</summary>
    public static string CodigoDeSeguridad(DatosCfe d) => (d.Digest ?? "").Length >= 6 ? d.Digest![..6] : d.Digest ?? "";

    public static void Generar(DatosCfe datos, ConfiguracionPipeline configuracion, string rutaPdf)
    {
        var documento = Armar(datos, configuracion);
        var renderizador = new PdfDocumentRenderer { Document = documento };
        renderizador.RenderDocument();
        renderizador.PdfDocument.Info.Title = $"{TiposCfe.Nombre(datos.Id.Tipo)} {datos.Id.Serie} {datos.Id.Numero} – {Leyenda}";
        renderizador.PdfDocument.Info.Author = datos.RazonSocialEmisor;
        renderizador.PdfDocument.Info.Creator = "Facturador CFE (simulación)";
        Directory.CreateDirectory(Path.GetDirectoryName(rutaPdf)!);
        renderizador.PdfDocument.Save(rutaPdf);
    }

    private static Document Armar(DatosCfe d, ConfiguracionPipeline configuracion)
    {
        var documento = new Document();
        documento.Info.Title = $"{TiposCfe.Nombre(d.Id.Tipo)} {d.Id.Serie} {d.Id.Numero}";
        var estilo = documento.Styles[StyleNames.Normal]!;
        estilo.Font.Name = "Arial";
        estilo.Font.Size = 9;

        var seccion = documento.AddSection();
        seccion.PageSetup = documento.DefaultPageSetup.Clone();
        seccion.PageSetup.PageFormat = PageFormat.A4;
        seccion.PageSetup.TopMargin = Unit.FromMillimeter(14);
        seccion.PageSetup.BottomMargin = Unit.FromMillimeter(16);
        seccion.PageSetup.LeftMargin = Unit.FromMillimeter(14);
        seccion.PageSetup.RightMargin = Unit.FromMillimeter(14);
        var ancho = Unit.FromMillimeter(182);

        // Pie de página: leyenda y numeración.
        var pie = seccion.Footers.Primary.AddParagraph();
        pie.Format.Alignment = ParagraphAlignment.Center;
        pie.Format.Font.Size = 7.5;
        pie.Format.Font.Color = Rojo;
        pie.AddText($"{Leyenda} · Comprobante generado por una demo: no fue enviado a DGI · Página ");
        pie.AddPageField();
        pie.AddText(" de ");
        pie.AddNumPagesField();

        // Franja de simulación.
        var franja = seccion.AddParagraph(Leyenda);
        franja.Format.Alignment = ParagraphAlignment.Center;
        franja.Format.Font.Size = 13;
        franja.Format.Font.Bold = true;
        franja.Format.Font.Color = Colors.White;
        franja.Format.Shading.Color = Rojo;
        franja.Format.SpaceAfter = Unit.FromMillimeter(4);
        franja.Format.Borders.Distance = Unit.FromMillimeter(1.5);
        franja.Format.Borders.Color = Rojo;

        Encabezado(seccion, d, ancho);
        Receptor(seccion, d);
        Detalle(seccion, d, ancho);
        Totales(seccion, d, ancho);
        Pie(seccion, d, configuracion, ancho);
        return documento;
    }

    private static void Encabezado(Section seccion, DatosCfe d, Unit ancho)
    {
        var tabla = seccion.AddTable();
        tabla.AddColumn(ancho * 0.58);
        tabla.AddColumn(ancho * 0.42);
        var fila = tabla.AddRow();

        // 1- Identificación del emisor (ángulo superior izquierdo).
        var emisor = fila.Cells[0];
        var nombre = emisor.AddParagraph(d.RazonSocialEmisor);
        nombre.Format.Font.Size = 14;
        nombre.Format.Font.Bold = true;
        if (!string.IsNullOrWhiteSpace(d.NombreComercial))
            emisor.AddParagraph(d.NombreComercial).Format.Font.Size = 11;
        emisor.AddParagraph(d.DomicilioFiscal);
        emisor.AddParagraph($"{d.CiudadEmisor} – {d.DepartamentoEmisor}");

        // 2- Identificación del comprobante (ángulo superior derecho), en letra grande.
        var caja = fila.Cells[1];
        caja.Borders.Width = 1;
        caja.Borders.Color = Colors.Black;
        caja.Format.Alignment = ParagraphAlignment.Center;
        caja.Shading.Color = Fondo;
        tabla.TopPadding = tabla.BottomPadding = Unit.FromMillimeter(2);
        Grande(caja.AddParagraph($"RUT {d.RucEmisor}"), 12);
        Grande(caja.AddParagraph(TiposCfe.Nombre(d.Id.Tipo)), 14);
        Grande(caja.AddParagraph($"Serie {d.Id.Serie}  Nº {d.Id.Numero:0000000}"), 12);
        Grande(caja.AddParagraph(d.Credito ? "Crédito" : "Contado"), 11);
        caja.AddParagraph($"Fecha: {d.Id.Fecha.ToString("dd/MM/yyyy", Uy)}");
        if (d.Vencimiento is { } vence)
            caja.AddParagraph($"Vencimiento: {vence.ToString("dd/MM/yyyy", Uy)}");
        seccion.AddParagraph().Format.SpaceAfter = Unit.FromMillimeter(3);
    }

    private static void Receptor(Section seccion, DatosCfe d)
    {
        // 3- Identificación del receptor: "RUC COMPRADOR" en e-Factura, "CONSUMO FINAL" en e-Ticket.
        var tabla = seccion.AddTable();
        tabla.AddColumn(Unit.FromMillimeter(55));
        tabla.AddColumn(Unit.FromMillimeter(127));
        var fila = tabla.AddRow();
        var caja = fila.Cells[0];
        caja.Borders.Width = 1;
        caja.Format.Alignment = ParagraphAlignment.Center;
        tabla.TopPadding = tabla.BottomPadding = Unit.FromMillimeter(2);
        var datos = fila.Cells[1];
        tabla.Columns[1].LeftPadding = Unit.FromMillimeter(4);

        if (d.Id.Tipo == TiposCfe.EFactura)
        {
            Grande(caja.AddParagraph("RUC COMPRADOR"), 11);
            Grande(caja.AddParagraph(d.DocReceptor ?? ""), 12);
        }
        else
        {
            Grande(caja.AddParagraph("CONSUMO FINAL"), 12);
            if (!string.IsNullOrWhiteSpace(d.DocReceptor))
                caja.AddParagraph($"{NombreDocumento(d.TipoDocReceptor)} {d.DocReceptor} ({d.PaisReceptor})");
        }

        if (!string.IsNullOrWhiteSpace(d.RazonSocialReceptor))
        {
            var p = datos.AddParagraph(d.RazonSocialReceptor);
            p.Format.Font.Bold = true;
            p.Format.Font.Size = 10;
        }
        if (!string.IsNullOrWhiteSpace(d.DireccionReceptor))
            datos.AddParagraph(d.DireccionReceptor);
        var lugar = string.Join(" – ", new[] { d.CiudadReceptor, d.DepartamentoReceptor }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (lugar.Length > 0)
            datos.AddParagraph(lugar);
        var moneda = datos.AddParagraph($"Moneda: {d.Moneda}" + (d.TipoCambio is { } tc ? $" · Tipo de cambio: {tc.ToString("N3", Uy)}" : ""));
        moneda.Format.Font.Color = Gris;
        seccion.AddParagraph().Format.SpaceAfter = Unit.FromMillimeter(3);
    }

    private static void Detalle(Section seccion, DatosCfe d, Unit ancho)
    {
        // 4- Cuerpo: detalle con cantidades, precio unitario y final.
        var tabla = seccion.AddTable();
        tabla.Borders.Width = 0.5;
        tabla.Borders.Color = new Color(0xAA, 0xAA, 0xAA);
        double[] proporciones = [0.07, 0.07, 0.39, 0.13, 0.08, 0.10, 0.16];
        foreach (var p in proporciones)
            tabla.AddColumn(ancho * p);

        var titulo = tabla.AddRow();
        titulo.HeadingFormat = true;
        titulo.Shading.Color = Fondo;
        titulo.Format.Font.Bold = true;
        string[] titulos = ["Cant.", "Unidad", "Descripción", "Precio unit.", "Desc.", "IVA", "Importe"];
        for (var i = 0; i < titulos.Length; i++)
            titulo.Cells[i].AddParagraph(titulos[i]);

        foreach (var item in d.Items)
        {
            var fila = tabla.AddRow();
            fila.Cells[0].AddParagraph(item.Cantidad.ToString("0.###", Uy));
            fila.Cells[1].AddParagraph(item.Unidad);
            fila.Cells[2].AddParagraph(item.Nombre);
            if (!string.IsNullOrWhiteSpace(item.Descripcion))
            {
                var desc = fila.Cells[2].AddParagraph(item.Descripcion);
                desc.Format.Font.Size = 7.5;
                desc.Format.Font.Color = Gris;
            }
            fila.Cells[3].AddParagraph(item.PrecioUnitario.ToString("N2", Uy));
            fila.Cells[4].AddParagraph(item.DescuentoPct is { } pct ? pct.ToString("0.##", Uy) + " %" : "");
            fila.Cells[5].AddParagraph(item.IndFact switch { 1 => "Exento", 2 => "10 %", 3 => "22 %", _ => item.IndFact.ToString(Uy) });
            fila.Cells[6].AddParagraph(item.MontoItem.ToString("N2", Uy));
            foreach (var c in new[] { 0, 3, 4, 6 })
                fila.Cells[c].Format.Alignment = ParagraphAlignment.Right;
        }
        seccion.AddParagraph().Format.SpaceAfter = Unit.FromMillimeter(2);
    }

    private static void Totales(Section seccion, DatosCfe d, Unit ancho)
    {
        // Montos netos por tasa e IVA discriminado por tasa; total.
        var tabla = seccion.AddTable();
        tabla.AddColumn(ancho * 0.40);
        tabla.AddColumn(ancho * 0.34);
        tabla.AddColumn(ancho * 0.26);

        void Agregar(string texto, decimal monto, bool resaltar = false)
        {
            var fila = tabla.AddRow();
            fila.Cells[1].AddParagraph(texto);
            fila.Cells[2].AddParagraph($"{d.Moneda} {monto.ToString("N2", Uy)}");
            fila.Cells[1].Format.Alignment = ParagraphAlignment.Right;
            fila.Cells[2].Format.Alignment = ParagraphAlignment.Right;
            if (resaltar)
            {
                fila.Format.Font.Bold = true;
                fila.Format.Font.Size = 11;
                fila.Cells[1].Shading.Color = Fondo;
                fila.Cells[2].Shading.Color = Fondo;
            }
        }

        if (d.NoGravado != 0) Agregar("Monto no gravado (exento)", d.NoGravado);
        if (d.NetoMinima != 0) Agregar("Neto IVA tasa mínima (10 %)", d.NetoMinima);
        if (d.NetoBasica != 0) Agregar("Neto IVA tasa básica (22 %)", d.NetoBasica);
        if (d.NetoMinima != 0) Agregar("IVA tasa mínima (10 %)", d.IvaMinima);
        if (d.NetoBasica != 0) Agregar("IVA tasa básica (22 %)", d.IvaBasica);
        Agregar("TOTAL A PAGAR", d.MontoAPagar, resaltar: true);
        if (d.MontosBrutos)
        {
            var nota = seccion.AddParagraph("Precios con IVA incluido.");
            nota.Format.Alignment = ParagraphAlignment.Right;
            nota.Format.Font.Color = Gris;
        }
        seccion.AddParagraph().Format.SpaceAfter = Unit.FromMillimeter(4);
    }

    private static void Pie(Section seccion, DatosCfe d, ConfiguracionPipeline configuracion, Unit ancho)
    {
        // 5- Pie: QR abajo a la izquierda (22–30 mm) con el código de seguridad debajo; al costado, resolución, frase de verificación y CAE.
        var tabla = seccion.AddTable();
        tabla.KeepTogether = true;
        tabla.AddColumn(Unit.FromMillimeter(38));
        tabla.AddColumn(ancho - Unit.FromMillimeter(38));
        var fila = tabla.AddRow();
        fila.KeepWith = 0;

        var celdaQr = fila.Cells[0];
        celdaQr.Format.Alignment = ParagraphAlignment.Center;
        var imagen = celdaQr.AddParagraph().AddImage("base64:" + Convert.ToBase64String(Qr(TextoQr(d))));
        imagen.Width = Unit.FromMillimeter(28);
        imagen.Height = Unit.FromMillimeter(28);
        var codigo = celdaQr.AddParagraph($"Código de seguridad: {CodigoDeSeguridad(d)}");
        codigo.Format.Font.Size = 8;
        codigo.Format.Font.Bold = true;

        var texto = fila.Cells[1];
        tabla.Columns[1].LeftPadding = Unit.FromMillimeter(3);
        texto.AddParagraph(configuracion.ResolucionDgi);
        var sitio = d.Id.Tipo == TiposCfe.ETicket ? configuracion.SitioWebEmisor : "www.dgi.gub.uy";
        texto.AddParagraph($"Puede verificar comprobante en {sitio}");
        var cae = texto.AddParagraph($"Nº de CAE: {d.NumeroCae} (SIMULADO)");
        cae.Format.Font.Bold = true;
        cae.Format.SpaceBefore = Unit.FromMillimeter(2);
        texto.AddParagraph($"Rango autorizado: serie {d.Id.Serie} del {d.CaeDesde} al {d.CaeHasta}");
        texto.AddParagraph($"Fecha de vencimiento del CAE: {d.CaeVencimiento.ToString("dd/MM/yyyy", Uy)}");
        texto.AddParagraph($"Firmado el {d.TmstFirma.ToString("dd/MM/yyyy HH:mm", Uy)} con un certificado de PRUEBA autofirmado.").Format.Font.Color = Gris;
        var aviso = texto.AddParagraph(Leyenda);
        aviso.Format.Font.Bold = true;
        aviso.Format.Font.Size = 11;
        aviso.Format.Font.Color = Rojo;
        aviso.Format.SpaceBefore = Unit.FromMillimeter(2);
    }

    private static byte[] Qr(string texto)
    {
        using var generador = new QRCodeGenerator();
        using var datos = generador.CreateQrCode(texto, QRCodeGenerator.ECCLevel.M);
        // Con colores explícitos QRCoder genera un PNG RGBA de 8 bits, que PDFsharp lee (el de 1 bit no).
        return new PngByteQRCode(datos).GetGraphic(10, [0, 0, 0, 255], [255, 255, 255, 255]);
    }

    private static void Grande(Paragraph parrafo, double tamanio)
    {
        parrafo.Format.Font.Size = tamanio;
        parrafo.Format.Font.Bold = true;
    }

    private static string NombreDocumento(int? tipo) => tipo switch
    {
        2 => "RUT",
        3 => "C.I.",
        5 => "Pasaporte",
        6 => "DNI",
        7 => "NIFE",
        _ => "Doc.",
    };
}
