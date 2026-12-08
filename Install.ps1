[CmdletBinding()]
param(
    [string]$GameDir,
    [switch]$CheckOnly,
    [switch]$Disable
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Find-GameDirectory {
    $roots = @()
    foreach ($key in @('HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam')) {
        if (Test-Path -LiteralPath $key) {
            $props = Get-ItemProperty -LiteralPath $key
            foreach ($name in @('SteamPath', 'InstallPath')) {
                $property = $props.PSObject.Properties[$name]
                if ($null -ne $property -and $property.Value) { $roots += [string]$property.Value }
            }
        }
    }
    $libraries = @($roots)
    foreach ($root in @($roots | Select-Object -Unique)) {
        $vdf = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $vdf) {
            $text = Get-Content -LiteralPath $vdf -Raw
            foreach ($match in [regex]::Matches($text, '"path"\s+"([^"\r\n]+)"')) {
                $libraries += $match.Groups[1].Value.Replace('\\', '\')
            }
        }
    }
    foreach ($library in @($libraries | Select-Object -Unique)) {
        $candidate = Join-Path $library 'steamapps\common\Supermarket Together'
        if (Test-Path -LiteralPath (Join-Path $candidate 'Supermarket Together.exe')) { return $candidate }
    }
    throw 'No se encuentra el juego. Ejecuta Install.ps1 -GameDir "ruta de Supermarket Together".'
}

if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = Find-GameDirectory }
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
if (-not (Test-Path -LiteralPath (Join-Path $GameDir 'Supermarket Together.exe')) -or
    -not (Test-Path -LiteralPath (Join-Path $GameDir 'Supermarket Together_Data\Managed\Assembly-CSharp.dll'))) {
    throw 'La carpeta elegida no contiene la instalacion esperada de Supermarket Together.'
}
$running = @(Get-Process -Name 'Supermarket Together' -ErrorAction SilentlyContinue)
$corePath = Join-Path $GameDir 'BepInEx\core\BepInEx.dll'
$pluginPath = Join-Path $GameDir 'BepInEx\plugins\InventarioCompras\InventarioCompras.dll'
$manifestFile = Join-Path $PSScriptRoot 'manifest.json'
$sourcePlugin = Join-Path $PSScriptRoot 'BepInEx\plugins\InventarioCompras\InventarioCompras.dll'
$manifest = Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json
if ((Get-FileHash -LiteralPath $sourcePlugin -Algorithm SHA256).Hash -ne $manifest.PluginSHA256) {
    throw 'La DLL del paquete no coincide con su huella SHA256. Vuelve a obtener el paquete original.'
}
$packageVersion = [System.Reflection.AssemblyName]::GetAssemblyName($sourcePlugin).Version.ToString(3)
if ($packageVersion -ne $manifest.Version) { throw 'La version de la DLL no coincide con el manifiesto.' }
$version = $null
if (Test-Path -LiteralPath $corePath) { $version = [System.Reflection.AssemblyName]::GetAssemblyName($corePath).Version }
Write-Host "Juego: $GameDir"
Write-Host "Mod: $($manifest.Version), preparado para el build $($manifest.GameBuild)"
Write-Host "BepInEx actual: $(if ($version) { $version } else { 'no instalado' })"
Write-Host "Juego abierto: $($running.Count -gt 0)"
if ($CheckOnly) {
    Write-Host 'Comprobacion terminada. No se ha modificado la instalacion ni las partidas.'
    return
}
if ($running.Count -gt 0) { throw 'Guarda tu partida y cierra el juego antes de instalar o desactivar el mod.' }
if ($Disable) {
    if (Test-Path -LiteralPath $pluginPath) {
        $disabledPath = $pluginPath + '.' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.disabled'
        Move-Item -LiteralPath $pluginPath -Destination $disabledPath
        Write-Host 'Mod desactivado. BepInEx y tus partidas se conservan.'
    } else { Write-Host 'El mod ya esta desactivado o no esta instalado.' }
    return
}
if ($version -and $version.Major -ne 5) { throw 'Existe otra version principal de BepInEx. No se sobrescribira. Revisa primero su compatibilidad.' }

$backup = Join-Path $PSScriptRoot ('Backups\' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Force -Path $backup | Out-Null
$saves = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'AppData\LocalLow\DDTNL\Supermarket Together'
if (Test-Path -LiteralPath $saves) { Copy-Item -LiteralPath $saves -Destination (Join-Path $backup 'Partidas') -Recurse }
if (Test-Path -LiteralPath (Join-Path $GameDir 'BepInEx')) {
    Copy-Item -LiteralPath (Join-Path $GameDir 'BepInEx') -Destination (Join-Path $backup 'BepInEx') -Recurse
}
foreach ($file in @('winhttp.dll', 'doorstop_config.ini', '.doorstop_version')) {
    $source = Join-Path $GameDir $file
    if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination (Join-Path $backup $file) }
}
Write-Host "Copia previa: $backup"

$needsLoader = -not $version -or $version -lt [version]'5.4.23.5' -or
    -not (Test-Path -LiteralPath (Join-Path $GameDir 'winhttp.dll')) -or
    -not (Test-Path -LiteralPath (Join-Path $GameDir 'doorstop_config.ini'))
if ($needsLoader) {
    $download = Join-Path $backup 'BepInEx-win-x64.zip'
    Write-Host 'Descargando BepInEx 5.4.23.6 desde su repositorio oficial...'
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -UseBasicParsing -Uri $manifest.BepInExURL -OutFile $download
    if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $manifest.BepInExSHA256) {
        throw 'El archivo descargado de BepInEx no coincide con la huella esperada. No se instalara.'
    }
    if (@(Get-Process -Name 'Supermarket Together' -ErrorAction SilentlyContinue).Count -gt 0) { throw 'El juego se ha abierto durante la preparacion. Cierralo y repite la instalacion.' }
    Expand-Archive -LiteralPath $download -DestinationPath $GameDir -Force
}
if (@(Get-Process -Name 'Supermarket Together' -ErrorAction SilentlyContinue).Count -gt 0) { throw 'El juego se ha abierto durante la preparacion. Cierralo y repite la instalacion.' }
$pluginDirectory = Split-Path -Parent $pluginPath
New-Item -ItemType Directory -Force -Path $pluginDirectory | Out-Null
Copy-Item -LiteralPath $sourcePlugin -Destination $pluginPath -Force
if ((Get-FileHash -LiteralPath $pluginPath -Algorithm SHA256).Hash -ne $manifest.PluginSHA256) {
    throw 'La verificacion de la DLL instalada ha fallado. Conserva la copia previa y revisa el destino.'
}
Write-Host "Instalacion completada. Ambos PCs necesitan $($manifest.Version) y reiniciar el juego para compartir pizarra y cajas."
Write-Host 'La propuesta se anade a la lista. La compra se confirma desde Productos.'
