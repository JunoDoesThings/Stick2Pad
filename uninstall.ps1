# Stick2Pad uninstaller: unregisters the driver and removes the installed files and shortcuts.
$ErrorActionPreference = 'Continue'
Write-Host 'Stick2Pad uninstaller' -ForegroundColor Magenta

if (Get-Process vrserver, vrmonitor -ErrorAction SilentlyContinue) {
    Write-Host 'SteamVR is running. Close SteamVR, then press Enter to continue.' -ForegroundColor Yellow
    Read-Host | Out-Null
}
Get-Process Stick2PadSettings -ErrorAction SilentlyContinue | Stop-Process -Force

$steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
if (-not $steam) { $steam = 'C:\Program Files (x86)\Steam' }
$steam = $steam -replace '/', '\'
$runtime = $null
$vrpath = Join-Path $env:LOCALAPPDATA 'openvr\openvrpaths.vrpath'
if (Test-Path $vrpath) { try { $runtime = ((Get-Content $vrpath -Raw | ConvertFrom-Json).runtime)[0] } catch { } }
if (-not $runtime) { $runtime = Join-Path $steam 'steamapps\common\SteamVR' }
$vrpathreg = Join-Path $runtime 'bin\win64\vrpathreg.exe'

$dest = Join-Path $steam 'steamapps\common\Stick2Pad'
if (Test-Path $vrpathreg) { & $vrpathreg removedriver $dest | Out-Null }
Remove-Item $dest -Recurse -Force -ErrorAction SilentlyContinue
foreach ($dir in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) {
    Remove-Item (Join-Path $dir 'Stick2Pad Settings.lnk') -Force -ErrorAction SilentlyContinue
}

$data = Join-Path $env:LOCALAPPDATA 'Stick2Pad'
if (Test-Path $data) {
    $answer = Read-Host "Also delete your Stick2Pad settings in $data ? (y/N)"
    if ($answer -match '^[yY]') { Remove-Item $data -Recurse -Force }
}
Write-Host 'Stick2Pad has been removed.' -ForegroundColor Green
Read-Host 'Press Enter to close'
