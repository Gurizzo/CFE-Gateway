# Publica el servicio y la consola de administración, juntos en una carpeta.
#   .\publicar.ps1                     -> dist\ (necesita los runtimes de .NET 10: ASP.NET Core y escritorio)
#   .\publicar.ps1 -Autocontenido      -> dist\ (incluye .NET, no hay que instalar nada)
#   .\publicar.ps1 -Autocontenido -Zip -> además arma CFE-Gateway-v<versión>-win-x64.zip
#
# Resultado: dist\CfeGateway.Servicio.exe (servicio o consola) y dist\CfeGateway.Consola.exe (administración),
# más INSTALAR.md. Los XSD de DGI no van en el zip: el servicio los descarga.
param(
    [switch]$Autocontenido,
    [switch]$Zip,
    [string]$Salida = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$valorAutocontenido = if ($Autocontenido) { 'true' } else { 'false' }

if (Test-Path $Salida) { Get-ChildItem $Salida -Force | Remove-Item -Recurse -Force }

foreach ($proyecto in 'CfeGateway.Servicio', 'CfeGateway.Consola') {
    dotnet publish (Join-Path $PSScriptRoot "src\$proyecto\$proyecto.csproj") `
        -c Release -r win-x64 --self-contained $valorAutocontenido -p:PublishSingleFile=false -o $Salida
    if ($LASTEXITCODE -ne 0) { throw "Falló la publicación de $proyecto" }
}

Get-ChildItem $Salida -Filter *.pdb | Remove-Item
# appsettings.Development.json no se usa fuera de desarrollo.
Get-ChildItem $Salida -Filter 'appsettings.Development.json' | Remove-Item
foreach ($archivo in 'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'INSTALAR.md') {
    Copy-Item (Join-Path $PSScriptRoot $archivo) $Salida -Force
}

if ($Zip) {
    # Versión única para servicio y consola, en Directory.Build.props.
    $version = ([xml](Get-Content (Join-Path $PSScriptRoot 'Directory.Build.props') -Encoding UTF8)).Project.PropertyGroup.Version
    if (-not $version) { throw 'No se encontró <Version> en Directory.Build.props' }
    $archivoZip = Join-Path (Split-Path $Salida) "CFE-Gateway-v$version-win-x64.zip"
    if (Test-Path $archivoZip) { Remove-Item $archivoZip }
    # tar.exe de Windows arma el zip con barras normales (Compress-Archive usa barras invertidas).
    & "$env:SystemRoot\System32\tar.exe" -a -cf $archivoZip -C $Salida *
    if ($LASTEXITCODE -ne 0) { throw 'Falló el armado del zip' }
    Write-Host "Zip: $archivoZip" -ForegroundColor Green
}

Write-Host ''
Write-Host "Listo. Probalo: $Salida\CfeGateway.Consola.exe (botón «Iniciar servicio»). Instalación como servicio: INSTALAR.md" -ForegroundColor Green
