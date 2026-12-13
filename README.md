# CFE-Gateway

Servicio intermedio de **facturación electrónica de Uruguay** (CFE), siguiendo la documentación oficial de DGI. Un cliente le manda el comprobante como quiera (por la **API web** o dejando un archivo en una **carpeta**) y el gateway, desde su servidor, se encarga del resto: arma el XML del CFE, lo valida contra los XSD de DGI, lo firma, **simula** el envío a DGI, genera el PDF de la representación impresa y archiva todo por año y mes. Además tiene una **carpeta de validación** donde se deja un XML y el gateway informa si respeta el formato de DGI y si la firma es válida.

> ⚠️ **SIMULACIÓN – SIN VALIDEZ FISCAL.** El envío a DGI es simulado (no se conecta a ningún servicio), el CAE es inventado y la firma usa un certificado de prueba autofirmado que genera el propio gateway. Los PDF lo dicen en cada página. Sirve para aprender y mostrar cómo funciona el proceso, no para facturar.

## Demo

![Demo: la consola arranca el servicio, el modo demo procesa los ejemplos, entra un e-Ticket por la API y la carpeta de validación detecta una firma alterada](docs/demo.gif)

**Descarga:** [CFE-Gateway-v1.0.0-win-x64.zip](https://github.com/Gurizzo/CFE-Gateway/releases/latest/download/CFE-Gateway-v1.0.0-win-x64.zip) (Windows 10/11 de 64 bits, no hace falta instalar .NET). Descomprimilo, abrí `CfeGateway.Consola.exe`, tocá **Iniciar servicio** y después **Modo demo**. La primera vez el servicio descarga los XSD oficiales del portal de e-Factura de DGI. Para instalarlo como servicio de Windows, ver [INSTALAR.md](INSTALAR.md).

Todos los datos de ejemplo son inventados: *Empresa Ejemplo S.A.*, *Calle Ejemplo 1234*, y RUT y cédulas con numeración en cero (RUT 210000000019, 200000000011 y 180000000013, CI 0.000.000-0) que tienen dígito verificador correcto para pasar las validaciones pero no corresponden a nadie.

**Es una simulación: no cargues datos personales reales** (nombres, cédulas, direcciones de clientes), porque quedan guardados en los XML, PDF y registros sin las protecciones que exige la Ley 18.331 de protección de datos personales. El QR del PDF apunta a la consulta pública de DGI, pero **DGI no va a encontrar el comprobante**: nunca se le envió y el CAE es inventado.

## Cómo funciona

Los diagramas usan los nombres reales de las carpetas y de los endpoints. Lo marcado en amarillo es **simulado**: no hay conexión con DGI.

### Flujo general

```mermaid
flowchart LR
    cliente(["Sistemas<br/>del cliente"])

    subgraph entradas["Entradas"]
        direction TB
        api["API web<br/>POST /cfe<br/>(X-Api-Key)"]
        carpeta["Carpeta<br/>1-entrada/"]
        csv["CSV / Excel<br/>(futuro)"]
    end

    cliente --> entradas
    entradas --> adaptador["IAdaptadorDeEntrada<br/>(AdaptadorJson)"]

    subgraph nucleo["Núcleo (carpetas 1-entrada a 5-pdf)"]
        direction TB
        xml["1. Transformar a XML CFE"] --> xsd["2. Validar XSD de DGI"]
        xsd --> firma["3. Firmar XMLDSig<br/>(certificado de prueba)"]
        firma --> dgi["4. Envío a DGI<br/>(simulado)"]
        dgi --> pdf["5. PDF con QR y CAE"]
    end

    adaptador --> nucleo
    nucleo -- "aceptado" --> archivo["archivo/<br/>xml/AAAA/MM<br/>pdf/AAAA/MM"]
    nucleo -- "datos inválidos, no cumple el XSD<br/>o rechazo E02–E07" --> errores["errores/<br/>+ .txt con el motivo"]

    consulta["GET /cfe/{id}<br/>estado, XML firmado,<br/>PDF y acuse"] -.-> archivo
    consola["Consola de administración<br/>(/admin, solo esta PC)"] -.-> nucleo

    classDef simulado fill:#fff3cd,stroke:#b8860b,color:#5c4400
    classDef error fill:#fde2e1,stroke:#c62828,color:#7f1d1d
    classDef futuro fill:#f2f2f2,stroke:#999,stroke-dasharray:4 3,color:#555
    class dgi simulado
    class errores error
    class csv futuro
```

### Carpeta y API de validación

```mermaid
flowchart TD
    entrada["XML dejado en validar/<br/>o enviado a POST /validar"] --> leer{"¿Es un XML bien formado?<br/>(sin DTD)"}
    leer -- no --> malformado["No válido: no se pudo leer"]
    leer -- sí --> xsd{"¿Cumple el XSD de DGI v1.44.2?"}
    xsd -- sí --> xsdok["XSD: cumple"]
    xsd -- no --> xsdmal["XSD: no cumple<br/>+ lista de errores con línea"]
    xsdok --> tiene{"¿Tiene ds:Signature?"}
    xsdmal --> tiene
    tiene -- no --> sinfirma["Firma: no tiene"]
    tiene -- sí --> valida{"¿La firma corresponde<br/>al contenido y al certificado incluido?"}
    valida -- sí --> firmaok["Firma: válida<br/>+ certificado: sujeto, emisor,<br/>serie, huella SHA-256, vigencia"]
    valida -- no --> firmamal["Firma: NO válida<br/>(se modificó después de firmar)"]
    malformado --> informe
    sinfirma --> informe
    firmaok --> informe
    firmamal --> informe
    informe["Informe: nombre.xml.informe.txt y .informe.json<br/>(POST /validar lo devuelve en JSON)"]
    informe --> nada["El XML queda donde estaba:<br/>no se procesa ni se archiva"]

    classDef bien fill:#e3f4e4,stroke:#2e7d32,color:#1b4d1e
    classDef mal fill:#fde2e1,stroke:#c62828,color:#7f1d1d
    class xsdok,firmaok bien
    class malformado,xsdmal,sinfirma,firmamal mal
```

### Secuencia de la API

```mermaid
sequenceDiagram
    autonumber
    actor Cliente as Sistema del cliente
    participant API as API CFE-Gateway
    participant Nucleo as Núcleo (carpetas 1 a 5)
    participant DGI as DGI (simulado)

    Cliente->>API: POST /cfe (JSON) + X-Api-Key
    alt clave inválida, JSON mal armado, formato o tamaño
        API-->>Cliente: 401 / 400 / 415 / 413
    else comprobante recibido
        API->>Nucleo: deja id.json en 1-entrada
        Nucleo->>Nucleo: XML CFE → XSD de DGI → firma XMLDSig
        Nucleo->>DGI: envío del CFE firmado
        DGI-->>Nucleo: acuse y CAE SIMULADOS (aceptado o rechazo E0x)
        Nucleo->>Nucleo: PDF con QR y archivo por año y mes
        API-->>Cliente: 201 { id, estado, idCfe, enlaces } (o 202 si sigue en proceso)
    end
    Cliente->>API: GET /cfe/{id} + X-Api-Key
    API-->>Cliente: estado, historial, XML firmado, acuse y PDF (base64)
    Cliente->>API: GET /cfe/{id}/xml · /pdf · /acuse
    API-->>Cliente: archivos (cada cliente ve solo los suyos)
```

## Cómo está armado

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

El servicio escucha en `http://localhost:5080` y publica la documentación interactiva en `/swagger` (OpenAPI en `/openapi/v1.json`). Cada cliente se identifica con su clave en la cabecera `X-Api-Key`; las claves van en la configuración del servidor, nunca en el repositorio. La configuración inicial trae un cliente de demo con la clave **pública** de ejemplo `demo-clave-de-ejemplo-NO-USAR-EN-PRODUCCION`, que solo se acepta mientras la API escuche únicamente en esta PC.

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
    "documento": "200000000011",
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

## Acerca de y aviso de versión nueva

- **Acerca de** (botón en la barra de acciones de la consola): versión, autor, enlaces al portfolio y al repo, la aclaración de que es una simulación sin validez fiscal y los créditos de lo que es de terceros.
- **Aviso de versión nueva** (en las versiones posteriores a la 1.0.0): si hay un Release más nuevo, la consola muestra un aviso arriba con **Descargar** (abre la página del Release en el navegador) y **Ahora no** (no vuelve a avisar de esa versión). Nunca descarga ni instala nada sola.

## Privacidad

- Los comprobantes, XML, PDF y registros no salen de la PC: el envío a DGI es simulado. La única descarga del servicio son los XSD oficiales del portal de e-Factura de DGI.
- La consola consulta `https://api.github.com/repos/Gurizzo/CFE-Gateway/releases/latest` al abrirse, como mucho una vez por día, para saber si hay una versión nueva. Es un pedido público, sin cuentas ni claves, que no manda datos de la persona, de la PC ni de los comprobantes: solo se identifica como `CFE-Gateway`. Como en cualquier conexión, GitHub ve la dirección IP.
- Sin conexión o con un error no pasa nada: la consola sigue igual y no muestra errores. El servicio de Windows y la API no consultan nada.
- `%LOCALAPPDATA%\CFE-Gateway\actualizaciones.json` guarda, por usuario, la fecha de la última consulta y la versión a la que se le dijo «Ahora no». Nada más.

## Esquemas XSD de DGI

DGI no publica una licencia que permita redistribuir sus XSD, así que **no están en el repo ni en el zip**: el servicio los baja del portal oficial al arrancar (o desde la consola) y los guarda en `%ProgramData%\CFE-Gateway\xsd-dgi`. También se puede bajar el zip a mano de <https://www.efactura.dgi.gub.uy/files/xsds_fe_1_44_2-zip?es> y copiar los `.xsd` ahí. Detalle de fuentes y decisiones en [docs/fuentes-dgi.md](docs/fuentes-dgi.md).

## Configuración

`%ProgramData%\CFE-Gateway\configuracion.json`, compartida por el servicio y la consola (se crea la primera vez). Otra ubicación: variable `CFE_GATEWAY_CONFIGURACION` o `--Gateway:ArchivoConfiguracion=<ruta>`.

- `carpetaRaiz` y los nombres de cada carpeta (`carpetaEntrada`, `carpetaValidacion`, `carpetaErrores`, `carpetaArchivo`, `carpetaEstado`…), `carpetaXsd`.
- `urlApi` (por defecto `http://localhost:5080`), `clientes` (nombre y hash SHA-256 de la clave de cada uno; se crean con `CfeGateway.Servicio.exe nuevo-cliente <nombre>`, que muestra la clave una sola vez), `tamanioMaximoEntrada`.
- Si `urlApi` no es de esta PC, el cliente de demo se ignora y no se publican Swagger ni `/openapi`.
- La carpeta de la configuración se crea solo para SYSTEM, Administradores y el usuario que la crea (ver [INSTALAR.md](INSTALAR.md)).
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

Las pruebas (xUnit) descargan los XSD de DGI la primera vez a `xsd-dgi/`. Cubren generación de e-Ticket y e-Factura, validación XSD, firma y verificación, totales e IVA, archivo por año y mes, envío simulado, PDF, el recorrido completo, la carpeta de validación (válido, XSD inválido, firma alterada, sin firma), los adaptadores de entrada, el seguimiento de solicitudes la API de punta a punta con `WebApplicationFactory` (autenticación, aislamiento entre clientes, límites de tamaño, `/admin`) y el aviso de versión nueva (comparación por número, etiquetas que no son de versión, una consulta por día, «Ahora no», respuestas inválidas o enormes, enlaces ajenos).

Para armar el zip autocontenido (servicio + consola + `INSTALAR.md`, `LICENSE` y `THIRD-PARTY-NOTICES.md`):

```powershell
.\publicar.ps1 -Autocontenido -Zip
```

## Tecnologías

C# y .NET 10: ASP.NET Core (minimal API, OpenAPI, servicio de Windows), WPF con [WPF-UI](https://github.com/lepoco/wpfui), `FileSystemWatcher`, `System.Security.Cryptography.Xml` para la firma, [PDFsharp/MigraDoc](https://github.com/empira/PDFsharp) 6.2.4 para el PDF, [QRCoder](https://github.com/Shane32/QRCoder) y [Swashbuckle](https://github.com/domaindrivendev/Swashbuckle.AspNetCore) con [Swagger UI](https://github.com/swagger-api/swagger-ui). Licencias MIT (.NET y ASP.NET Core: Microsoft y .NET Foundation; WPF-UI: Leszek Pomianowski y colaboradores, con los íconos Fluent UI System Icons de Microsoft; PDFsharp/MigraDoc: empira Software; QRCoder: Raffael Herrmann y Shane Krueger; Swashbuckle: Richard Morris) y Apache-2.0 (Swagger UI: SmartBear Software). Los avisos y textos completos de licencia están en [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), que también va en el zip. El ícono es propio.

## Licencia

[MIT](LICENSE).
