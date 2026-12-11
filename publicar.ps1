# Publica la app lista para usar.
#   .\publicar.ps1                     -> dist\ (necesita el runtime de escritorio de .NET 10)
#   .\publicar.ps1 -Autocontenido      -> dist\ (incluye .NET, no hay que instalar nada)
#   .\publicar.ps1 -Autocontenido -Zip -> además arma FacturadorCFE-v<versión>-win-x64.zip
#
# Resultado: dist\FacturadorCFE.exe (doble clic). Los XSD de DGI no van en el zip: la app los descarga.
param(
    [switch]$Autocontenido,
    [switch]$Zip,
    [string]$Salida = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$valorAutocontenido = if ($Autocontenido) { 'true' } else { 'false' }

if (Test-Path $Salida) { Get-ChildItem $Salida -Force | Remove-Item -Recurse -Force }

dotnet publish (Join-Path $PSScriptRoot 'src\FacturadorCfe.App\FacturadorCfe.App.csproj') `
    -c Release -r win-x64 --self-contained $valorAutocontenido -p:PublishSingleFile=false -o $Salida
if ($LASTEXITCODE -ne 0) { throw 'Falló la publicación de la app' }

Get-ChildItem $Salida -Filter *.pdb | Remove-Item
Copy-Item (Join-Path $PSScriptRoot 'README.md') $Salida -Force
Copy-Item (Join-Path $PSScriptRoot 'LICENSE') $Salida -Force
Copy-Item (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.md') $Salida -Force

if ($Zip) {
    $version = ([xml](Get-Content (Join-Path $PSScriptRoot 'src\FacturadorCfe.App\FacturadorCfe.App.csproj'))).Project.PropertyGroup.Version
    $archivoZip = Join-Path (Split-Path $Salida) "FacturadorCFE-v$version-win-x64.zip"
    if (Test-Path $archivoZip) { Remove-Item $archivoZip }
    # tar.exe de Windows arma el zip con barras normales (Compress-Archive usa barras invertidas).
    & "$env:SystemRoot\System32\tar.exe" -a -cf $archivoZip -C $Salida *
    if ($LASTEXITCODE -ne 0) { throw 'Falló el armado del zip' }
    Write-Host "Zip: $archivoZip" -ForegroundColor Green
}

Write-Host ''
Write-Host "Listo. Abrí: $Salida\FacturadorCFE.exe" -ForegroundColor Green
