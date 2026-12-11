# CFE-Gateway

Servicio intermedio de **facturación electrónica de Uruguay** (CFE), siguiendo la documentación oficial de DGI. Un cliente le manda el comprobante como quiera (por la **API web** o dejando un archivo en una **carpeta**) y el gateway, desde su servidor, se encarga del resto: arma el XML del CFE, lo valida contra los XSD de DGI, lo firma, **simula** el envío a DGI, genera el PDF de la representación impresa y archiva todo por año y mes. Además tiene una **carpeta de validación** donde se deja un XML y el gateway informa si respeta el formato de DGI y si la firma es válida.

> ⚠️ **SIMULACIÓN – SIN VALIDEZ FISCAL.** El envío a DGI es simulado (no se conecta a ningún servicio), el CAE es inventado y la firma usa un certificado de prueba autofirmado que genera el propio gateway. Los PDF lo dicen en cada página. Sirve para aprender y mostrar cómo funciona el proceso, no para facturar.

## Demo

![Demo: la consola arranca el servicio, el modo demo procesa los ejemplos, entra un e-Ticket por la API y la carpeta de validación detecta una firma alterada](docs/demo.gif)

**Descarga:** [CFE-Gateway-v1.0.0-win-x64.zip](https://github.com/Gurizzo/CFE-Gateway/releases/latest/download/CFE-Gateway-v1.0.0-win-x64.zip) (Windows 10/11 de 64 bits, no hace falta instalar .NET). Descomprimilo, abrí `CfeGateway.Consola.exe`, tocá **Iniciar servicio** y después **Modo demo**. La primera vez el servicio descarga los XSD oficiales del portal de e-Factura de DGI. Para instalarlo como servicio de Windows, ver [INSTALAR.md](INSTALAR.md).

Todos los datos de ejemplo son inventados: *Empresa Ejemplo S.A.*, RUT 210000000019, *Calle Ejemplo 1234*.

## Cómo está armado

```
 Clientes                      CFE-Gateway (servicio de Windows o consola)
 ─────────                     ───────────────────────────────────────────────────────────
 Sistema de ventas ─ POST /cfe ─┐
                                ├─► adaptador de entrada ─► 1-entrada ─► 2-validar ─► 3-firmar
 Otro programa ── 1-entrada ────┘   (JSON; CSV y Excel      (XML)        (XSD DGI)     (XMLDSig)
                                     preparados)                                          │
 Quien quiera revisar un XML                                                              ▼
   ── POST /validar o carpeta validar/ ─► informe (XSD + firma)     archivo/AAAA/MM ◄─ 5-pdf ◄─ 4-enviar
                                                                    (xml, pdf, acuses)        (DGI simulada)
 Consola de administración (WPF) ── /admin (solo esta PC) ──► estado, demo, pausa, carpetas
```

- **Núcleo** (`CfeGateway.Nucleo`): el recorrido completo, sin interfaz.
- **Entradas**: una interfaz común de adaptador (`IAdaptadorDeEntrada`) que convierte lo que manda el cliente al comprobante del gateway. Hoy está el de JSON; CSV y Excel tienen su lugar preparado. Los canales (API y carpetas) eligen el adaptador por `Content-Type` o por extensión.
- **Servicio** (`CfeGateway.Servicio`): ASP.NET Core (minimal API) + vigilancia de carpetas. Corre como servicio de Windows o en consola.
- **Consola de administración** (`CfeGateway.Consola`): ventana WPF que muestra lo procesado y los errores, abre las carpetas, cambia la carpeta raíz y tiene el modo demo. Habla con el servicio por su API local; no procesa nada por su cuenta.

### Etapas

| Carpeta | Qué hace |
|---|---|
| `1-entrada` | Lee el comprobante con su adaptador, revisa los datos (RUT y cédula con dígito verificador, receptor obligatorio en la e-Factura, tipo de cambio…), calcula totales e IVA, le asigna serie y número del CAE y arma el XML del CFE. |
| `2-validar` | Valida el XML contra los **XSD oficiales de DGI** (v1.44.2). |
| `3-firmar` | Firma **XMLDSig** (envuelta, RSA-SHA256, C14N) con un certificado de **prueba** autofirmado, y vuelve a validar el XSD con la firma. |
| `4-enviar` | **Envío simulado** a DGI: comprueba firma, XSD, rango del CAE, duplicados y monto, y arma un acuse falso (aceptado o rechazado con los motivos E02–E07). |
| `5-pdf` | **PDF** de la representación impresa: emisor, comprobante, receptor, detalle, totales por tasa, QR de consulta de DGI, código de seguridad y datos del CAE. |
| `archivo/xml/AAAA/MM`, `archivo/pdf/AAAA/MM` | Resultado final, por la fecha del comprobante. También quedan `archivo/json` y `archivo/acuses`. |
| `errores` | Lo que no pasó una etapa, con un `.txt` al lado que explica por qué. |
| `validar` | **Carpeta de pruebas**: se deja un XML y aparecen `<nombre>.informe.txt` y `.informe.json` con el resultado del XSD y de la firma (y con qué certificado). No se procesa ni se archiva. |

Tipos soportados: **e-Ticket (101)** y **e-Factura (111)**, con IVA tasa básica (22 %), mínima (10 %) y exento, precios con o sin IVA incluido, descuento por línea y moneda extranjera.

## API

El servicio escucha en `http://localhost:5080` y publica la documentación interactiva en `/swagger` (OpenAPI en `/openapi/v1.json`). Cada cliente se identifica con su clave en la cabecera `X-Api-Key`; las claves van en la configuración del servidor, nunca en el repositorio. La configuración inicial trae un cliente de demo con la clave **pública** de ejemplo `demo-clave-de-ejemplo-NO-USAR-EN-PRODUCCION`.

| Método | Ruta | Qué hace |
|---|---|---|
| `POST` | `/cfe` | Recibe el comprobante (`application/json`) y lo procesa. Espera hasta 30 s y responde `201` con el estado (`archivado`, `rechazado` o `error`); con `?esperar=false` responde `202` enseguida. JSON mal armado → `400`; formato no soportado → `415`; más de 1 MB → `413`. |
| `GET` | `/cfe/{id}` | Estado, historial por etapa, XML firmado, acuse simulado y PDF en base64. Cada cliente ve solo sus solicitudes. |
| `GET` | `/cfe/{id}/xml`, `/pdf`, `/acuse` | Cada archivo por separado. |
| `POST` | `/validar` | Recibe un XML (`application/xml`) y devuelve el informe: XSD, firma y certificado. |
| `GET` | `/salud` | Estado del servicio (sin clave). |

```powershell
curl.exe -X POST http://localhost:5080/cfe -H "X-Api-Key: demo-clave-de-ejemplo-NO-USAR-EN-PRODUCCION" -H "Content-Type: application/json" --data-binary "@src/CfeGateway.Nucleo/Ejemplos/02-e-factura-servicios.json"
```

La administración (`/admin/…`) solo responde a pedidos desde la misma PC con la clave de `clave-admin.txt`, que el servicio genera al lado de la configuración; no aparece en el documento OpenAPI.

### Ejemplo de comprobante (JSON)

```json
{
  "tipoCfe": 111,
  "fecha": "2026-12-05",
  "formaPago": "credito",
  "fechaVencimiento": "2027-01-04",
  "moneda": "UYU",
  "preciosIncluyenIva": false,
  "emisor": {
    "rut": "210000000019",
    "razonSocial": "Empresa Ejemplo S.A.",
    "nombreComercial": "Almacén Ejemplo",
    "codigoSucursal": 1,
    "domicilioFiscal": "Calle Ejemplo 1234",
    "ciudad": "Montevideo",
    "departamento": "Montevideo"
  },
  "receptor": {
    "tipoDocumento": "rut",
    "pais": "UY",
    "documento": "210000010014",
    "razonSocial": "Cliente Ejemplo S.R.L.",
    "direccion": "Avenida Inventada 567",
    "ciudad": "Las Piedras",
    "departamento": "Canelones"
  },
  "lineas": [
    { "nombre": "Desarrollo de software", "cantidad": 12.5, "unidad": "hr", "precioUnitario": 1850, "iva": "basica" },
    { "nombre": "Curso de capacitación", "cantidad": 1, "precioUnitario": 4500, "iva": "exento" },
    { "nombre": "Libro técnico", "cantidad": 2, "precioUnitario": 990, "iva": "minima", "descuentoPorcentaje": 10 }
  ],
  "totalEsperado": 34672.70
}
```

- `tipoCfe`: `101` (e-Ticket) o `111` (e-Factura). `formaPago`: `contado` o `credito`. `iva`: `basica`, `minima` o `exento`.
- `receptor.tipoDocumento`: `rut`, `ci`, `otro`, `pasaporte`, `dni` o `nife`. En el e-Ticket el receptor es opcional.
- `totalEsperado` es opcional: si no coincide con el cálculo, el comprobante va a errores.
- Hay 7 ejemplos en [`src/CfeGateway.Nucleo/Ejemplos`](src/CfeGateway.Nucleo/Ejemplos), incluidos tres que fallan a propósito (RUT inválido, domicilio demasiado largo para el XSD y monto excesivo que la DGI simulada rechaza).

## Esquemas XSD de DGI

DGI no publica una licencia que permita redistribuir sus XSD, así que **no están en el repo ni en el zip**: el servicio los baja del portal oficial al arrancar (o desde la consola) y los guarda en `%ProgramData%\CFE-Gateway\xsd-dgi`. También se puede bajar el zip a mano de <https://www.efactura.dgi.gub.uy/files/xsds_fe_1_44_2-zip?es> y copiar los `.xsd` ahí. Detalle de fuentes y decisiones en [docs/fuentes-dgi.md](docs/fuentes-dgi.md).

## Configuración

`%ProgramData%\CFE-Gateway\configuracion.json`, compartida por el servicio y la consola (se crea la primera vez). Otra ubicación: variable `CFE_GATEWAY_CONFIGURACION` o `--Gateway:ArchivoConfiguracion=<ruta>`.

- `carpetaRaiz` y los nombres de cada carpeta (`carpetaEntrada`, `carpetaValidacion`, `carpetaErrores`, `carpetaArchivo`, `carpetaEstado`…), `carpetaXsd`.
- `urlApi` (por defecto `http://localhost:5080`), `clientes` (nombre y clave de cada uno), `tamanioMaximoEntrada`.
- `constancias` (los CAE simulados), `resolucionDgi`, `sitioWebEmisor`, `montoHabitualMaximo`.

En `estado/` quedan la numeración, el seguimiento de cada solicitud, el registro de envíos simulados y el certificado de prueba.

## Compilar y probar

Requiere el SDK de .NET 10 en Windows.

```powershell
dotnet build CfeGateway.slnx -c Release
```

```powershell
dotnet test CfeGateway.slnx -c Release
```

```powershell
dotnet run --project src/CfeGateway.Servicio
```

Las pruebas (xUnit) descargan los XSD de DGI la primera vez a `xsd-dgi/`. Cubren generación de e-Ticket y e-Factura, validación XSD, firma y verificación, totales e IVA, archivo por año y mes, envío simulado, PDF, el recorrido completo, la carpeta de validación (válido, XSD inválido, firma alterada, sin firma), los adaptadores de entrada, el seguimiento de solicitudes y la API de punta a punta con `WebApplicationFactory` (autenticación, aislamiento entre clientes, límites de tamaño, `/admin`).

Para armar el zip autocontenido (servicio + consola + `INSTALAR.md`):

```powershell
.\publicar.ps1 -Autocontenido -Zip
```

## Tecnologías

C# y .NET 10: ASP.NET Core (minimal API, OpenAPI, servicio de Windows), WPF con [WPF-UI](https://github.com/lepoco/wpfui), `FileSystemWatcher`, `System.Security.Cryptography.Xml` para la firma, [PDFsharp/MigraDoc](https://github.com/empira/PDFsharp) 6.2.4 para el PDF, [QRCoder](https://github.com/Shane32/QRCoder) y [Swagger UI](https://github.com/domaindrivendev/Swashbuckle.AspNetCore). Todo con licencia MIT ([THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)).

## Licencia

[MIT](LICENSE).
