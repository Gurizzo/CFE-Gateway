# Facturador CFE

App de escritorio para Windows que arma **comprobantes fiscales electrónicos (CFE) de Uruguay** con un recorrido por carpetas, siguiendo la documentación oficial de DGI: genera el XML, lo valida contra los XSD de DGI, lo firma, **simula** el envío a DGI, arma el PDF de la representación impresa y archiva todo por año y mes.

> ⚠️ **SIMULACIÓN – SIN VALIDEZ FISCAL.** El envío a DGI es simulado (no se conecta a ningún servicio), el CAE es inventado y la firma usa un certificado de prueba autofirmado que la app genera. Los PDF lo dicen en cada página. Sirve para aprender y mostrar cómo funciona el proceso, no para facturar.

## Demo

![Demo: el Modo demo procesa 7 comprobantes de ejemplo y genera los PDF](docs/demo.gif)

**Descarga:** [FacturadorCFE-v1.0.0-win-x64.zip](https://github.com/Gurizzo/Facturador-CFE/releases/latest/download/FacturadorCFE-v1.0.0-win-x64.zip) (Windows 10/11 de 64 bits, no hace falta instalar .NET). Descomprimilo, abrí `FacturadorCFE.exe` y tocá **Modo demo**: la primera vez descarga los XSD oficiales del portal de e-Factura de DGI y después copia 7 comprobantes de ejemplo a la carpeta de entrada.

Todos los datos de ejemplo son inventados: *Empresa Ejemplo S.A.*, RUT 210000000019, *Calle Ejemplo 1234*.

## Cómo funciona

La app vigila una carpeta raíz (por defecto `Documentos\Facturador-CFE`) con una subcarpeta por etapa. Cada archivo pasa solo a la siguiente:

| Carpeta | Qué hace |
|---|---|
| `1-entrada` | Un `.json` por comprobante. Revisa los datos (RUT y cédula con dígito verificador, receptor obligatorio en la e-Factura, tipo de cambio…), calcula totales e IVA, le asigna serie y número del CAE y arma el XML del CFE. |
| `2-validar` | Valida el XML contra los **XSD oficiales de DGI** (v1.44.2). |
| `3-firmar` | Firma **XMLDSig** (envuelta, RSA-SHA256, C14N) con un certificado de **prueba** autofirmado, y vuelve a validar el XSD con la firma. |
| `4-enviar` | **Envío simulado** a DGI: comprueba la firma, el XSD, que el número esté en el rango del CAE, que no esté repetido y que el monto sea razonable, y arma un acuse falso (aceptado o rechazado, con los motivos E02–E07 de DGI). |
| `5-pdf` | Genera el **PDF** de la representación impresa: emisor, comprobante, receptor ("RUC COMPRADOR" o "CONSUMO FINAL"), detalle, totales por tasa de IVA, QR con el enlace de consulta de DGI, código de seguridad y datos del CAE. |
| `archivo/xml/AAAA/MM`, `archivo/pdf/AAAA/MM` | Resultado final, separado por la fecha del comprobante. También quedan `archivo/json` y `archivo/acuses`. |
| `errores` | Lo que no pasó una etapa, con un `.txt` al lado que explica por qué. Se corrige y se vuelve a poner en la carpeta de su etapa. |

La ventana muestra cada etapa con lo que hay en la carpeta, cuántos procesó, cuántos fallaron y el último error, con un botón para abrir cada carpeta.

Tipos soportados: **e-Ticket (101)** y **e-Factura (111)**, con IVA tasa básica (22 %), mínima (10 %) y exento, precios con o sin IVA incluido, descuento por línea y moneda extranjera con tipo de cambio.

### Ejemplo de `.json` de entrada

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

- `tipoCfe`: `101` (e-Ticket) o `111` (e-Factura).
- `formaPago`: `contado` o `credito`. `iva`: `basica`, `minima` o `exento`.
- `receptor.tipoDocumento`: `rut`, `ci`, `otro`, `pasaporte`, `dni` o `nife`. En el e-Ticket el receptor es opcional.
- `totalEsperado` es opcional: si viene y no coincide con el cálculo, el comprobante va a errores.
- Hay 7 ejemplos en [`src/FacturadorCfe.Nucleo/Ejemplos`](src/FacturadorCfe.Nucleo/Ejemplos), incluidos tres que fallan a propósito (RUT inválido, domicilio demasiado largo para el XSD y monto excesivo que "DGI" rechaza).

## Esquemas XSD de DGI

DGI no publica una licencia que permita redistribuir sus XSD, así que **no están en el repo**: la app los baja del portal oficial con el botón «Descargar XSD de DGI» (o al usar el Modo demo) y los guarda en `%LOCALAPPDATA%\FacturadorCFE\xsd-dgi`. También se puede bajar el zip a mano de <https://www.efactura.dgi.gub.uy/files/xsds_fe_1_44_2-zip?es> y copiar los `.xsd` ahí. Detalle de las fuentes y decisiones en [docs/fuentes-dgi.md](docs/fuentes-dgi.md).

## Configuración

`%LOCALAPPDATA%\FacturadorCFE\configuracion.json` (se crea la primera vez). La carpeta raíz se cambia desde la ventana; el resto se edita en el archivo:

- `carpetaEntrada`, `carpetaValidar`, `carpetaFirmar`, `carpetaEnviar`, `carpetaPdf`, `carpetaErrores`, `carpetaArchivo`, `carpetaEstado`: nombre dentro de la raíz o ruta completa.
- `carpetaXsd`: dónde están los XSD.
- `constancias`: los CAE simulados (tipo, serie, número, rango y vencimiento).
- `resolucionDgi`, `sitioWebEmisor`, `montoHabitualMaximo`.

En `estado/` quedan la numeración, el registro de envíos simulados y el certificado de prueba (`certificado-prueba.pfx`, sin contraseña porque no sirve para nada real).

## Compilar y probar

Requiere el SDK de .NET 10 en Windows.

```powershell
dotnet build FacturadorCfe.slnx -c Release
```

```powershell
dotnet test FacturadorCfe.slnx -c Release
```

Las pruebas (xUnit) descargan los XSD de DGI la primera vez a `xsd-dgi/`. Cubren la generación de e-Ticket y e-Factura, la validación XSD (casos válidos e inválidos), la firma y su verificación, los totales, el IVA y el redondeo, el archivo por año y mes, el envío simulado, el PDF y un recorrido completo con el vigilante de carpetas.

Para armar el zip autocontenido:

```powershell
.\publicar.ps1 -Autocontenido -Zip
```

## Tecnologías

C# y WPF sobre .NET 10, [WPF-UI](https://github.com/lepoco/wpfui) para el diseño, `FileSystemWatcher` para vigilar las carpetas, `System.Security.Cryptography.Xml` para la firma, [PDFsharp/MigraDoc](https://github.com/empira/PDFsharp) 6.2.4 para el PDF y [QRCoder](https://github.com/Shane32/QRCoder) para el QR. Todo con licencia MIT ([THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)).

## Licencia

[MIT](LICENSE).
