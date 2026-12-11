# Instalar CFE-Gateway

> ⚠️ **SIMULACIÓN – SIN VALIDEZ FISCAL.** El envío a DGI es simulado, el CAE es inventado y la firma usa un certificado de prueba.

El zip trae dos programas en la misma carpeta:

- `CfeGateway.Servicio.exe`: el servicio. Atiende la API web y vigila las carpetas, sin ventana.
- `CfeGateway.Consola.exe`: la consola de administración. Muestra lo que hace el servicio y le da órdenes (modo demo, pausar, cambiar carpeta, descargar los XSD). No procesa nada por su cuenta.

Los dos usan la misma configuración: `%ProgramData%\CFE-Gateway\configuracion.json`. Se crea sola la primera vez, con las carpetas en `%ProgramData%\CFE-Gateway` y un **cliente de demo** con una clave de ejemplo pública (`demo-clave-de-ejemplo-NO-USAR-EN-PRODUCCION`).

## Probar sin instalar nada

1. Descomprimí el zip en una carpeta, por ejemplo `C:\CFE-Gateway`.
2. Abrí `CfeGateway.Consola.exe` y tocá **Iniciar servicio**: arranca el servicio en una ventana de consola minimizada.
3. Tocá **Modo demo**. La primera vez el servicio descarga los XSD oficiales de DGI y después procesa 7 comprobantes de ejemplo.
4. Tocá **API (Swagger)** para probar la API desde el navegador. Usá **Authorize** con la clave de demo.

## Instalar como servicio de Windows

En una PowerShell **como administrador**, desde la carpeta donde descomprimiste el zip:

```powershell
sc.exe create CFE-Gateway binPath= "C:\CFE-Gateway\CfeGateway.Servicio.exe" start= auto DisplayName= "CFE-Gateway (simulación)"
```

```powershell
sc.exe description CFE-Gateway "Gateway de CFE de Uruguay: XML, XSD de DGI, firma, envío simulado y PDF."
```

```powershell
sc.exe start CFE-Gateway
```

Para detenerlo y desinstalarlo:

```powershell
sc.exe stop CFE-Gateway
```

```powershell
sc.exe delete CFE-Gateway
```

El servicio corre como *LocalSystem* y escucha en `http://localhost:5080` (solo esta PC). La consola se conecta sola.

## Antes de usarlo con clientes

- **Sacá el cliente de demo** de `configuracion.json` (la entrada con `"esDemo": true`) y creá un cliente por sistema que vaya a mandar comprobantes:

  ```powershell
  .\CfeGateway.Servicio.exe nuevo-cliente sistema-de-ventas
  ```

  Genera una clave larga al azar y la muestra **una sola vez**: copiala y pasásela a ese sistema. En `configuracion.json` queda solo su hash SHA-256 (`claveHash`), así que si se pierde hay que crear otro cliente. Si una configuración vieja tiene claves en claro (`"clave"`), el servicio las pasa a hash al arrancar. Después reiniciá el servicio.
- Si `urlApi` no es de esta PC (por ejemplo `http://0.0.0.0:5080`), el servicio **ignora el cliente de demo** y apaga Swagger y `/openapi`, porque la clave de demo es pública.
- Para que lo usen otras PC, cambiá `urlApi` (por ejemplo `http://0.0.0.0:5080`) y ponelo detrás de **HTTPS** (un proxy inverso como IIS o Caddy): la clave viaja en una cabecera y sin HTTPS se puede leer en la red.
- **Permisos de la carpeta.** `%ProgramData%\CFE-Gateway` se crea sin heredar permisos: solo SYSTEM, Administradores y el usuario que la creó pueden entrar (ahí están `configuracion.json` y `clave-admin.txt`). Si el servicio la creó como LocalSystem, abrí la consola **como administrador** o dale permiso a tu usuario:

  ```powershell
  icacls "$env:ProgramData\CFE-Gateway" /grant "${env:USERNAME}:(OI)(CI)M"
  ```

  Si la carpeta venía de una versión anterior, se puede restringir igual: `icacls "$env:ProgramData\CFE-Gateway" /inheritance:r /grant:r "SYSTEM:(OI)(CI)F" "Administradores:(OI)(CI)F"` (en Windows en inglés, `Administrators`). Los sistemas que dejan archivos en `1-entrada` necesitan permiso de escritura solo en esa carpeta.
- `tamanioMaximoEntrada` limita el tamaño de lo que se recibe (1 MB por defecto).

## Probar la API con curl

```powershell
curl.exe -X POST http://localhost:5080/cfe -H "X-Api-Key: demo-clave-de-ejemplo-NO-USAR-EN-PRODUCCION" -H "Content-Type: application/json" --data-binary "@comprobante.json"
```

```powershell
curl.exe http://localhost:5080/cfe/<id> -H "X-Api-Key: demo-clave-de-ejemplo-NO-USAR-EN-PRODUCCION"
```

```powershell
curl.exe -X POST http://localhost:5080/validar -H "X-Api-Key: demo-clave-de-ejemplo-NO-USAR-EN-PRODUCCION" -H "Content-Type: application/xml" --data-binary "@cfe-firmado.xml"
```

## Carpetas

Dentro de la carpeta raíz (por defecto `%ProgramData%\CFE-Gateway`):

- `1-entrada`: dejá un `.json` por comprobante (los clientes que no usan la API).
- `validar`: dejá un XML y aparece al lado `<nombre>.informe.txt` y `.informe.json` con el resultado del XSD y la firma. El XML no se procesa ni se archiva.
- `errores`: lo que falló, con un `.txt` que explica por qué.
- `archivo/xml/AAAA/MM` y `archivo/pdf/AAAA/MM`: el resultado final.
- `estado`: numeración, seguimiento de solicitudes y el certificado de prueba.

## Desarrollo

Para usar otra configuración (por ejemplo en una carpeta de pruebas), definí la variable `CFE_GATEWAY_CONFIGURACION` con la ruta del `configuracion.json` antes de abrir el servicio y la consola, o pasale al servicio `--Gateway:ArchivoConfiguracion=<ruta>`.
