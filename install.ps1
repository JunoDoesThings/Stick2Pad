# Stick2Pad installer: copies the driver + settings app into your Steam library and registers the driver with SteamVR.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

function Fail($msg) { Write-Host "`n$msg" -ForegroundColor Red; Read-Host 'Press Enter to close'; exit 1 }

Write-Host 'Stick2Pad installer' -ForegroundColor Magenta

# SteamVR has to be closed while the driver files are replaced.
if (Get-Process vrserver, vrmonitor -ErrorAction SilentlyContinue) {
    Write-Host 'SteamVR is running. Close SteamVR, then press Enter to continue.' -ForegroundColor Yellow
    Read-Host | Out-Null
    if (Get-Process vrserver, vrmonitor -ErrorAction SilentlyContinue) { Fail 'SteamVR is still running.' }
}
Get-Process Stick2PadSettings -ErrorAction SilentlyContinue | Stop-Process -Force

# Find Steam and SteamVR.
$steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
if (-not $steam) { $steam = 'C:\Program Files (x86)\Steam' }
$steam = $steam -replace '/', '\'
$runtime = $null
$vrpath = Join-Path $env:LOCALAPPDATA 'openvr\openvrpaths.vrpath'
if (Test-Path $vrpath) {
    try { $runtime = ((Get-Content $vrpath -Raw | ConvertFrom-Json).runtime)[0] } catch { }
}
if (-not $runtime) { $runtime = Join-Path $steam 'steamapps\common\SteamVR' }
$vrpathreg = Join-Path $runtime 'bin\win64\vrpathreg.exe'
if (-not (Test-Path $vrpathreg)) { Fail "Could not find SteamVR (looked for $vrpathreg). Install SteamVR and run it once first." }

# Copy files.
$dest = Join-Path $steam 'steamapps\common\Stick2Pad'
Write-Host "Installing to $dest"
New-Item -ItemType Directory -Force $dest | Out-Null
foreach ($item in 'driver.vrdrivermanifest', 'Stick2PadSettings.exe', 'stick2pad.png', 'stick2pad.ico', 'bin', 'resources') {
    Copy-Item (Join-Path $here $item) $dest -Recurse -Force
}

# Register the driver with SteamVR.
& $vrpathreg adddriver $dest | Out-Null
$registered = (& $vrpathreg show) -match [regex]::Escape($dest)
if (-not $registered) { Fail 'SteamVR did not accept the driver registration.' }

# Shortcuts.
$exe = Join-Path $dest 'Stick2PadSettings.exe'
$ws = New-Object -ComObject WScript.Shell
foreach ($dir in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) {
    $lnk = $ws.CreateShortcut((Join-Path $dir 'Stick2Pad Settings.lnk'))
    $lnk.TargetPath = $exe
    $lnk.WorkingDirectory = $dest
    $lnk.IconLocation = "$exe,0"
    $lnk.Save()
}

Write-Host "`nDone. Start SteamVR, then open 'Stick2Pad Settings' from the Start menu or desktop." -ForegroundColor Green
Write-Host 'If you use Driver4VR, turn its trackpad-to-joystick option off so the two do not fight.'
Read-Host 'Press Enter to close'
