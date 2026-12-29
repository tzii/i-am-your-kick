param([string]$GameDir = 'D:\Games\I Am Your Beast', [switch]$PlaySilent, [switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $GameDir).Path
$exe = Join-Path $root 'I Am Your Beast.exe'
$assembly = Join-Path $root 'I Am Your Beast_Data\Managed\Assembly-CSharp.dll'
if (!(Test-Path -LiteralPath $exe) -or !(Test-Path -LiteralPath $assembly)) { throw 'Select the Windows Mono game folder.' }
if (Get-Process -Name 'I Am Your Beast' -ErrorAction SilentlyContinue | Where-Object Path -EQ $exe) { throw 'Exit the game before installing.' }
$plugins = Join-Path $root 'BepInEx\plugins'
$destination = Join-Path $plugins 'Dropkick.dll'
if ($Uninstall) {
    if ($PlaySilent) { throw 'Silent launch requires the plugin.' }
    if (Test-Path -LiteralPath $destination -PathType Leaf) {
        Remove-Item -LiteralPath $destination
        Write-Output "Removed $destination"
    }
    return
}
$dll = Join-Path $PSScriptRoot 'bin\Release\netstandard2.1\Dropkick.dll'
if (!(Test-Path -LiteralPath $dll)) { throw 'Build Dropkick in Release first.' }
$loader = Join-Path $PSScriptRoot '.deps\loader'
if (!(Test-Path -LiteralPath "$root\BepInEx\core\BepInEx.dll")) {
    foreach ($item in 'BepInEx','winhttp.dll','doorstop_config.ini','.doorstop_version') {
        if (Test-Path -LiteralPath (Join-Path $root $item)) { throw "Existing loader file found: $item. Check the existing mod loader first." }
    }
    foreach ($item in 'BepInEx','winhttp.dll','doorstop_config.ini','.doorstop_version') {
        Copy-Item -LiteralPath (Join-Path $loader $item) -Destination $root -Recurse
    }
}
New-Item -ItemType Directory -Force -Path $plugins | Out-Null
Copy-Item -LiteralPath $dll -Destination $destination -Force
if ((Get-FileHash $dll).Hash -ne (Get-FileHash $destination).Hash) { throw 'Plugin verification failed.' }
Write-Output "Installed $destination"
if ($PlaySilent) {
    $gameProcess = Start-Process -FilePath $exe -WorkingDirectory $root -ArgumentList '-dropkick-silent' -PassThru
    Write-Output "Launched game process $($gameProcess.Id)"
}
