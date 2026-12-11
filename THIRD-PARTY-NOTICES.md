# Componentes de terceros

CFE-Gateway usa estas librerías. Todas tienen licencia MIT, compatible con la licencia MIT del proyecto.

| Librería | Versión | Licencia | Uso |
|---|---|---|---|
| [WPF-UI](https://github.com/lepoco/wpfui) | 4.3.0 | MIT | Diseño Fluent de la consola de administración |
| [ASP.NET Core](https://github.com/dotnet/aspnetcore) (`Microsoft.AspNetCore.OpenApi`) | 10.0.16 | MIT | API web y documento OpenAPI |
| [Microsoft.Extensions.Hosting.WindowsServices](https://github.com/dotnet/runtime) | 10.0.16 | MIT | Correr como servicio de Windows |
| [Swashbuckle.AspNetCore.SwaggerUI](https://github.com/domaindrivendev/Swashbuckle.AspNetCore) | 11.0.1 | MIT | Página para probar la API (Swagger UI) |
| [PDFsharp y MigraDoc](https://github.com/empira/PDFsharp) (`PDFsharp-MigraDoc`) | 6.2.4 | MIT | PDF de la representación impresa |
| [QRCoder](https://github.com/Shane32/QRCoder) | 1.9.0 | MIT | Código QR del pie |
| [System.Security.Cryptography.Xml](https://github.com/dotnet/runtime) | 10.0.16 | MIT | Firma XMLDSig |
| [System.Security.Cryptography.Pkcs](https://github.com/dotnet/runtime) | 10.0.16 | MIT | Fijado a mano: PDFsharp trae la 8.0.1, que tiene vulnerabilidades conocidas |
| [.NET](https://github.com/dotnet/runtime) | 10 | MIT | Plataforma (incluida en el zip autocontenido) |

**Importante:** PDFsharp-MigraDoc 6.5.0 y posteriores cambiaron a AGPL-3.0. Este proyecto queda fijo en la 6.2.4 (MIT); no actualizarla sin revisar la licencia.

## Esquemas XSD de DGI

Los esquemas XSD de los CFE son de la Dirección General Impositiva (DGI) de Uruguay. **No se incluyen** en este repositorio ni en el zip: el servicio los descarga del portal oficial de e-Factura al arrancar (o cuando se pide desde la consola). Ver [docs/fuentes-dgi.md](docs/fuentes-dgi.md).

Solo para las pruebas: xUnit (Apache-2.0) y Microsoft.AspNetCore.Mvc.Testing (MIT); no van en el zip.

El ícono es propio (lo dibuja `assets/generar-icono.ps1`).
