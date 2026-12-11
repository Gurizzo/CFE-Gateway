# Componentes de terceros

Facturador CFE usa estas librerías. Todas tienen licencia MIT, compatible con la licencia MIT del proyecto.

| Librería | Versión | Licencia | Uso |
|---|---|---|---|
| [WPF-UI](https://github.com/lepoco/wpfui) | 4.3.0 | MIT | Diseño Fluent de la ventana |
| [PDFsharp y MigraDoc](https://github.com/empira/PDFsharp) (`PDFsharp-MigraDoc`) | 6.2.4 | MIT | PDF de la representación impresa |
| [QRCoder](https://github.com/Shane32/QRCoder) | 1.9.0 | MIT | Código QR del pie |
| [System.Security.Cryptography.Xml](https://github.com/dotnet/runtime) | 10.0.16 | MIT | Firma XMLDSig |
| [.NET](https://github.com/dotnet/runtime) | 10 | MIT | Plataforma (incluida en el zip autocontenido) |

**Importante:** PDFsharp-MigraDoc 6.5.0 y posteriores cambiaron a AGPL-3.0. Este proyecto queda fijo en la 6.2.4 (MIT); no actualizarla sin revisar la licencia.

## Esquemas XSD de DGI

Los esquemas XSD de los CFE son de la Dirección General Impositiva (DGI) de Uruguay. **No se incluyen** en este repositorio ni en el zip: la app los descarga del portal oficial de e-Factura cuando el usuario lo pide. Ver [docs/fuentes-dgi.md](docs/fuentes-dgi.md).

El ícono de la app es propio (lo dibuja `assets/generar-icono.ps1`).
