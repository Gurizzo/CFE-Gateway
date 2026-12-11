# Facturador CFE

App de escritorio (WPF, .NET 10) que procesa comprobantes fiscales electrónicos de Uruguay por un recorrido de carpetas: JSON → XML del CFE → validación XSD de DGI → firma XMLDSig → envío **simulado** a DGI → PDF → archivo por año y mes. Repo público `Gurizzo/Facturador-CFE`, va al Portfolio. Todo es simulación: nunca conectarse a DGI ni usar certificados o datos reales.

## Comandos

- Compilar: `dotnet build FacturadorCfe.slnx -c Release`
- Pruebas: `dotnet test FacturadorCfe.slnx -c Release` (bajan los XSD de DGI a `xsd-dgi/` la primera vez; o `FACTURADOR_CFE_XSD=<carpeta>`).
- Correr: `dotnet run --project src/FacturadorCfe.App`
- Zip del Release: `.\publicar.ps1 -Autocontenido -Zip` → `FacturadorCFE-v<versión>-win-x64.zip` (la versión sale de `src/FacturadorCfe.App/FacturadorCfe.App.csproj`).
- Ícono: `powershell -File assets\generar-icono.ps1` (dibujo propio con System.Drawing).

## Estructura

- `src/FacturadorCfe.Nucleo` (net10.0, sin WPF): toda la lógica.
  - `Modelo/EntradaComprobante.cs`: el JSON de entrada.
  - `Documentos.cs` (RUT y CI con dígito verificador), `CalculadoraDeTotales.cs` (líneas, netos, IVA, redondeo).
  - `GeneradorXmlCfe.cs` (XML según `CFEType.xsd`), `EsquemasDgi.cs` (descarga y carga de los XSD), `ValidadorCfe.cs`.
  - `FirmadorCfe.cs` (firma y `CertificadoDePrueba`), `EnviadorDgiSimulado.cs`, `LectorCfe.cs`, `GeneradorPdf.cs`.
  - `ProcesadorDePipeline.cs` (una etapa por archivo, mueve a la siguiente o a `errores` con un `.txt`), `VigilanteDePipeline.cs` (FileSystemWatcher + revisión cada 5 s + cola única).
  - `Configuracion.cs` (carpetas, CAE simulados, hora de Montevideo), `Estado.cs` (numeración y registro de envíos), `EjemplosDemo.cs` + `Ejemplos/*.json` (recursos embebidos).
- `src/FacturadorCfe.App`: ventana WPF-UI (`MainWindow`, `Vistas.cs`). Config en `%LOCALAPPDATA%\FacturadorCFE\configuracion.json`.
- `tests/FacturadorCfe.Pruebas`: xUnit.
- `docs/fuentes-dgi.md`: documentos de DGI usados (con versión) y decisiones.

## Decisiones

- **XSD de DGI no se redistribuyen** (sin licencia explícita): la app y las pruebas los descargan de `https://www.efactura.dgi.gub.uy/files/xsds_fe_1_44_2-zip?es`. `xsd-dgi/` está en `.gitignore`.
- La etapa 2 valida todo el XSD menos la falta de `ds:Signature` (la firma es la etapa 3); la etapa 3 valida el XSD completo ya firmado.
- Firma: enveloped, `Reference URI=""`, C14N inclusiva, RSA-SHA256, SHA-256, `X509Data` con certificado y `X509IssuerSerial`. El código de seguridad son los 6 primeros caracteres del `DigestValue`.
- El CFE firmado se guarda sin reindentar (`FirmadorCfe.Guardar`): cambiar espacios rompe la firma.
- Precios con IVA incluido: IVA = bruto × tasa / (100 + tasa); neto = bruto − IVA. Redondeo `AwayFromZero` a 2 decimales.
- Las reglas del comprobante se revisan antes de pedir número al CAE, para no gastar números con JSON mal armados.
- Archivos que pasan de etapa se escriben como `.tmp` y se renombran (el vigilante ignora `.tmp`).
- **PDFsharp-MigraDoc fijo en 6.2.4**: desde la 6.5.0 es AGPL. QuestPDF se descartó (licencia Community con límites de ingresos y no OSI).
- El QR se genera como PNG RGBA (`GetGraphic(10, negro, blanco)`): el PNG de 1 bit no lo lee PDFsharp core y MigraDoc pone "Image has no valid type" sin dar error.
- Datos de ejemplo inventados: emisor 210000000019 "Empresa Ejemplo S.A.", receptores 210000010014 y 210000030015, CI 12345672. CAE simulados 90000000101 y 90000000111.

## Probar en la PC

Usar el Modo demo y mirar los PDF en `archivo/pdf`. Para un GIF sin datos personales, poner `carpetaRaiz` y `carpetaXsd` en una ruta neutra (por ejemplo `C:\Demo-Facturador-CFE`) y capturar solo la ventana de la app.

## Pendientes

- Notas de crédito y débito (102, 103, 112, 113) con zona de referencias.
- Tope de la Tabla E para identificar al receptor del e-Ticket.
- Adenda, descuentos/recargos globales, medios de pago, retenciones/percepciones.
- Elegir las carpetas de cada etapa desde la ventana (hoy solo la raíz; el resto en el JSON de configuración).
