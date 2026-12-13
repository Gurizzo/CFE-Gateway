# CFE-Gateway

Servicio intermedio de facturación electrónica de Uruguay (CFE). Un cliente manda el comprobante por la API web (`POST /cfe`) o lo deja en una carpeta; el servicio arma el XML, lo valida con los XSD de DGI, lo firma, simula el envío a DGI, genera el PDF y archiva por año y mes. También tiene una carpeta `validar/` y `POST /validar` que informan si un XML cumple el XSD y si la firma es válida. Repo público `Gurizzo/CFE-Gateway` (antes "Facturador-CFE"), va al Portfolio. **Todo es simulación**: nunca conectarse a DGI ni usar certificados, claves o datos reales.

## Comandos

- Compilar: `dotnet build CfeGateway.slnx -c Release`
- Pruebas: `dotnet test CfeGateway.slnx -c Release` (bajan los XSD de DGI a `xsd-dgi/` la primera vez; o `CFE_GATEWAY_XSD=<carpeta>`).
- Servicio en consola: `dotnet run --project src/CfeGateway.Servicio` (escucha en `http://localhost:5080`, Swagger en `/swagger`). Para no tocar `%ProgramData%`: `--Gateway:ArchivoConfiguracion=<ruta>\configuracion.json` o la variable `CFE_GATEWAY_CONFIGURACION` (la consola WPF también la respeta).
- Consola de administración: `dotnet run --project src/CfeGateway.Consola`.
- Zip del Release: `.\publicar.ps1 -Autocontenido -Zip` → `CFE-Gateway-v<versión>-win-x64.zip` (servicio + consola + INSTALAR.md, LICENSE y THIRD-PARTY-NOTICES.md; la versión sale de `Directory.Build.props`).
- Ícono: `powershell -File assets\generar-icono.ps1`.

## Estructura

- `src/CfeGateway.Nucleo` (net10.0, sin interfaz): toda la lógica.
  - `Entradas/AdaptadoresDeEntrada.cs`: `IAdaptadorDeEntrada`, `AdaptadorJson`, `RegistroDeAdaptadores` (por extensión o Content-Type). CSV/Excel: comentario con el lugar, sin implementar.
  - `Modelo/EntradaComprobante.cs` (el comprobante de entrada), `Documentos.cs` (RUT y CI), `CalculadoraDeTotales.cs`.
  - `GeneradorXmlCfe.cs`, `EsquemasDgi.cs`, `ValidadorCfe.cs`, `FirmadorCfe.cs` (+ `CertificadoDePrueba`), `EnviadorDgiSimulado.cs`, `LectorCfe.cs`, `GeneradorPdf.cs`.
  - `ProcesadorDePipeline.cs` (una etapa por archivo; `ResultadoEtapa` trae `IdCfe` y las rutas de lo generado), `VigilanteDePipeline.cs` (FileSystemWatcher + revisión cada 5 s + cola única).
  - `Solicitudes.cs`: `RegistroDeSolicitudes`, una ficha JSON por solicitud en `estado/solicitudes` (canal, cliente, estado, historial, archivos). Las etapas 2–5 se asocian por el id del CFE.
  - `ValidacionDeXml.cs`: `ValidadorDeXml` (XSD + firma + certificado, XML leído sin DTD) e `InformeDeValidacion`; `VigilanteDeValidacion` (carpeta `validar/`).
  - `Gateway.cs`: une pipeline, solicitudes y validación; `Recibir` (canal API), `EstadoGateway` para la consola.
  - `Actualizaciones.cs`: aviso de versión nueva (solo lo usa la consola).
  - `Configuracion.cs` (carpetas, `UrlApi`, `Clientes`, `TamanioMaximoEntrada`, CAE simulados, hora de Montevideo), `Estado.cs`, `EjemplosDemo.cs` + `Ejemplos/*.json`.
- `src/CfeGateway.Servicio` (ASP.NET Core): `Program.cs` (host, `UseWindowsService`, OpenAPI + Swagger UI), `ApiGateway.cs` (endpoints, clave por cliente, `/admin`), `ServicioGateway.cs` (dueño del Gateway, clave de administración, cambio de raíz; `TrabajadorGateway` arranca/detiene y baja los XSD si faltan).
- `src/CfeGateway.Consola` (WPF + WPF-UI): `MainWindow` (con el aviso de versión nueva), `AcercaDe` (versión del ensamblado, autor, enlaces, aclaración de simulación y créditos: tiene que coincidir con «Tecnologías» del README y con `THIRD-PARTY-NOTICES.md`), `Vistas.cs`, `ClienteDelServicio.cs` (llama a `/admin` con `clave-admin.txt`). No procesa por su cuenta.
- `tests/CfeGateway.Pruebas`: xUnit. `PruebasApi.cs` usa `WebApplicationFactory<Program>` (`FabricaGateway`, configuración temporal; la cabecera `X-Prueba-Local` simula una petición desde la misma PC).
- README `## Cómo funciona`: tres diagramas Mermaid (flujo general, validación, secuencia de la API) que GitHub dibuja solo. Si cambian carpetas, endpoints o etapas, actualizarlos.
- `docs/fuentes-dgi.md`: documentos de DGI usados (con versión) y decisiones. `INSTALAR.md`: instalación del servicio (va en el zip).

## Decisiones

- **XSD de DGI no se redistribuyen** (sin licencia explícita): el servicio y las pruebas los descargan de `https://www.efactura.dgi.gub.uy/files/xsds_fe_1_44_2-zip?es`. `xsd-dgi/` está en `.gitignore`.
- Configuración compartida en `%ProgramData%\CFE-Gateway\configuracion.json` (servicio como LocalSystem y consola del usuario). Si no existe se crea con el **cliente de demo** y su clave pública `demo-clave-de-ejemplo-NO-USAR-EN-PRODUCCION`; el servicio avisa en el registro y la consola lo muestra.
- Autenticación: cabecera `X-Api-Key`; la configuración guarda solo el SHA-256 de cada clave (`claveHash`; las claves viejas en claro se migran al cargar) y se compara en tiempo constante contra todos los clientes. Cada cliente ve solo sus solicitudes (lo ajeno responde 404). `CfeGateway.Servicio.exe nuevo-cliente <nombre>` crea un cliente y muestra la clave una sola vez.
- Si la API escucha fuera de esta PC (`ConfiguracionPipeline.EsSoloLocal`), el cliente de demo se ignora y Swagger y `/openapi` responden 404. La clave de demo solo aparece en el OpenAPI si el demo está habilitado.
- La carpeta de la configuración se crea con `CarpetaProtegida` (sin herencia; SYSTEM, Administradores y el usuario que la crea).
- Firma: `FirmadorCfe.RevisarFormaDeFirma` exige la forma de DGI antes de verificar (una Signature, último hijo de la raíz, una Reference URI="", enveloped + C14N, RSA-SHA256, SHA-256, sin ds:Object); si no, "firma con formato no admitido" (contra signature wrapping).
- El informe de validación marca "certificado de prueba" solo si la huella SHA-256 coincide con `certificado-prueba.pfx` local; el Subject no alcanza.
- `/admin`: solo loopback **y** cabecera `X-Admin-Clave` (clave al azar en `clave-admin.txt`, al lado de la configuración). La cabecera propia impide que una página web dispare pedidos a localhost. Fuera del documento OpenAPI.
- Tamaño máximo de entrada (1 MB por defecto) en Kestrel, en la lectura del cuerpo y en las carpetas. Los XML de afuera se leen con `DtdProcessing.Prohibit` y sin resolver externo.
- `POST /cfe` lee el comprobante con el adaptador (400 si está mal armado, sin gastar número), deja el archivo en `1-entrada` y espera hasta 30 s el final. Los errores de negocio (RUT inválido, rechazo E0x) son `201` con `estado` `error`/`rechazado`, no 4xx: la solicitud existe y se puede consultar.
- La respuesta de la API no incluye rutas del servidor. El XML se entrega solo ya firmado (archivado o rechazado).
- La etapa 2 valida todo el XSD menos la falta de `ds:Signature`; la etapa 3 y la validación de XML exigen el XSD completo con firma.
- Firma: enveloped, `Reference URI=""`, C14N, RSA-SHA256, SHA-256, `X509Data` con certificado y `X509IssuerSerial`. El `<Signature>` sale con el namespace por defecto (sin prefijo `ds:`). La verificación usa el certificado del propio XML (no la cadena de confianza).
- El CFE firmado se guarda sin reindentar (`FirmadorCfe.Guardar`): cambiar espacios rompe la firma.
- Precios con IVA incluido: IVA = bruto × tasa / (100 + tasa). Redondeo `AwayFromZero` a 2 decimales.
- **PDFsharp-MigraDoc fijo en `[6.2.4]`** (6.5+ es AGPL; `dependabot.yml` ignora PDFsharp >= 6.5). Las actions del CI van fijadas por SHA. `System.Security.Cryptography.Pkcs` fijado a 10.0.16 porque PDFsharp trae la 8.0.1 vulnerable. Paquetes de Microsoft en 10.0.x (los 11.x son para .NET 11).
- Aviso de versión nueva: solo la consola consulta `releases/latest` de GitHub, como mucho una vez por día, sin mandar datos (User-Agent `CFE-Gateway`, 5 s y 256 KB como máximo); el servicio y la API no consultan nada. La fecha se anota antes de consultar (un intento fallido cuenta). El enlace se arma con la etiqueta validada, nunca con el `html_url` de la respuesta. Estado por usuario en `%LOCALAPPDATA%\CFE-Gateway\actualizaciones.json`. Las etiquetas de Release tienen que ser `vX.Y.Z`; borradores, versiones previas y otras etiquetas se ignoran. Depende de publicar cada versión como Release.
- `THIRD-PARTY-NOTICES.md` lleva los textos completos de licencia copiados de la fuente (versión exacta de cada paquete). Swashbuckle trae Swagger UI (`swagger-ui-dist`, Apache-2.0, SmartBear): si cambia la versión de Swashbuckle, revisar la de Swagger UI en su `package.json`.
- Versión única en `Directory.Build.props` (servicio, consola y nombre del zip): ningún `.csproj` tiene `<Version>` propio.
- El QR se genera como PNG RGBA: el PNG de 1 bit no lo lee PDFsharp.
- Datos de ejemplo inventados: emisor 210000000019 "Empresa Ejemplo S.A.", receptores 200000000011 y 180000000013, CI 0.000.000-0 (numeración en cero: DV válido pero no existen). CAE simulados 90000000101 y 90000000111.

## Probar en la PC

`publicar.ps1 -Autocontenido`, definir `CFE_GATEWAY_CONFIGURACION` apuntando a un `configuracion.json` en una carpeta neutra (por ejemplo `C:\Demo-CFE-Gateway`, con el cliente demo), abrir `dist\CfeGateway.Consola.exe`, **Iniciar servicio**, **Modo demo**, llamar a la API con `curl.exe` y dejar XML en `validar/`. Mirar los PDF en `archivo/pdf`. Para el GIF, capturar solo la ventana de la consola.

Aviso de versión nueva: `dotnet run --project src/CfeGateway.Consola -p:Version=0.9.0` simula que hay una versión nueva; la versión normal no tiene que avisar; con `HTTPS_PROXY=http://127.0.0.1:1` se simula estar sin conexión. Borrar `%LOCALAPPDATA%\CFE-Gateway\actualizaciones.json` entre pruebas (una consulta por día).

## Pendientes

- Adaptadores CSV y Excel (el lugar está en `Entradas/`).
- Notas de crédito y débito (102, 103, 112, 113) con zona de referencias; tope de la Tabla E para el receptor del e-Ticket; adenda, descuentos globales, medios de pago.
- HTTPS propio (hoy se recomienda un proxy inverso) y claves guardadas con hash en la configuración.
- Elegir cada carpeta desde la consola (hoy solo la raíz).
