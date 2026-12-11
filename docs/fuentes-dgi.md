# Fuentes de DGI usadas

Documentación oficial de la Dirección General Impositiva (DGI) de Uruguay sobre facturación electrónica (CFE), consultada el 11/12/2026 en el portal de e-Factura: <https://www.efactura.dgi.gub.uy/principal/ampliacion_de_contenido/documentos-de-interes?es>.

| Documento | Versión | Enlace | Qué se tomó |
|---|---|---|---|
| Formato de los CFE | 25-2, del 28/04/2026 | <https://www.efactura.dgi.gub.uy/files/formato_cfe_v25-2-pdf?es> | Campos del encabezado, detalle y totales (A-C1 a A-C130, B-C1 a B-C24), cálculo de netos e IVA (A-C116, A-C117, A-C121 = A-C116 × A-C119, A-C122 = A-C117 × A-C120), indicador de facturación (1 exento, 2 tasa mínima, 3 tasa básica), tasas (10 % y 22 %, Tabla B), tipos de CFE (Tabla A) y el capítulo **Formato de la representación impresa** (ubicación de emisor, comprobante y receptor, "RUC COMPRADOR"/"CONSUMO FINAL", QR de 22–30 mm, "Código de seguridad" con los 6 primeros caracteres del hash, formato del enlace `https://www.efactura.dgi.gub.uy/consultaQR/cfe?ruc,tipoCFE,serie,nroCFE,monto,fecha,hash`, resolución, frase de verificación y datos del CAE). |
| Esquemas XSD de facturación electrónica | 1.44.2 (`XSDs_FE_V1.44.2`) | <https://www.efactura.dgi.gub.uy/files/xsds_fe_1_44_2-zip?es> | Estructura y orden exacto de `CFE` / `eTck` / `eFact` (`CFEType.xsd` 1.41.3, `DGITypes.xsd`, `CFEDGI.xsd`), `CAEData`, `TmstFirma`, `ds:Signature` obligatoria, atributo `version="1.0"`, comentario que pide `X509IssuerSerial` en `KeyInfo/X509Data`, y los motivos de rechazo de `ACKCFE_DGI.xsd` (E01 a E15) para el envío simulado. |
| Definiciones funcionales CFE | publicada en el portal (sin número de versión en el archivo) | <https://www.efactura.dgi.gub.uy/files/descripcion-e-factura-archivo-pdf-263-kb?es> | Tipos de comprobante, numeración y características del CAE (rango autorizado por serie). |
| Formato del Sobre | 05, del 10/06/2024 | <https://www.efactura.dgi.gub.uy/files/Formato_Sobre_v05_pdf?es> | Todos los CFE de un envío se firman con el mismo certificado electrónico, que va en la carátula. |
| Servicios Web de Intercambio entre emisores | 1.3, del 07/06/2024 | <https://www.efactura.dgi.gub.uy/files/estandar-de-intercambio-entre-emisores-a-traves-de-servicios-web?es> | Ejemplo de CFE firmado (`<Signature xmlns="http://www.w3.org/2000/09/xmldsig#">` como último hijo de `CFE`) y de `TmstFirma`. |

## Licencia de los XSD y documentos

Los términos de uso del sitio de DGI (<https://www.gub.uy/direccion-general-impositiva/terminos-condiciones-uso>) dicen que la información del portal se considera de carácter público, pero **no dan una licencia explícita para redistribuir** los XSD ni los PDF. Por eso:

- **No se incluyen** en el repositorio ni en el zip del Release.
- La app los **descarga del portal oficial** con el botón «Descargar XSD de DGI» (o al usar el Modo demo por primera vez) y extrae solo los `.xsd` y `version.txt` en `%LOCALAPPDATA%\FacturadorCFE\xsd-dgi`.
- También se pueden bajar a mano y copiar en esa carpeta (o la que diga `carpetaXsd` en la configuración).
- Las pruebas hacen lo mismo en `xsd-dgi/` (carpeta ignorada por git), o usan la carpeta de la variable `FACTURADOR_CFE_XSD`.

`xmldsig-core-schema.xsd` y `xenc-schema.xsd`, que vienen dentro del zip de DGI, son del W3C.

## Decisiones donde la documentación no es explícita

- **Algoritmos de firma.** Los documentos leídos no fijan los algoritmos. Se usa firma envuelta (enveloped) de todo el documento (`Reference URI=""`), canonicalización C14N inclusiva, **RSA-SHA256** y digest **SHA-256**, con el certificado y su `X509IssuerSerial` en `KeyInfo`. El "hash SHA-2" del código de seguridad es el `DigestValue` de esa referencia.
- **Validación antes de firmar.** El XSD exige `ds:Signature` al final de `CFE`. En la etapa 2 se valida todo el XSD salvo ese único faltante; en la etapa 3, ya firmado, se valida el XSD completo de nuevo.
- **Precios con IVA incluido (`MntBruto = 1`).** El IVA se separa del bruto (bruto × tasa / (100 + tasa), redondeado a 2 decimales) y el neto es el resto. Así el total coincide con la suma de las líneas al centésimo y la relación IVA = neto × tasa se cumple con una diferencia de ±0,01.
- **Redondeo.** Todos los montos a 2 decimales con redondeo comercial (0,005 sube).
- **CAE.** En la realidad DGI lo otorga antes de emitir, por rango de números, y va dentro del CFE firmado (`CAEData`). Acá la constancia es inventada (número 90000000101 para e-Ticket y 90000000111 para e-Factura, serie A, del 1 al 9.999.999, vence el 31/12/2028) y la app numera dentro del rango.
- **Acuse.** El envío simulado arma un acuse con los nombres de `ACKCFE_DGI.xsd` (`Caratula`, `ACKCFE_Det`, `Estado` AE/BE, `MotivosRechazoCF`), pero en un espacio de nombres propio (`urn:facturador-cfe:acuse-simulado`) y sin firma, para que no pueda confundirse con un acuse real.

## Pendiente

- Notas de crédito y débito (102, 103, 112, 113) y la zona de referencias.
- Tope de la Tabla E (identificación obligatoria del receptor de e-Ticket por monto).
- Adenda, descuentos y recargos globales, medios de pago y retenciones/percepciones.
