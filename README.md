# Stick2Pad

Use the trackpads on your Valve Index controllers as thumbsticks, in every SteamVR game.

Stick2Pad is a small SteamVR driver plus a settings app. Slide your thumb on the trackpad and games
see thumbstick movement; press the trackpad hard and they see a thumbstick click. You choose which
hand gets it, how sensitive it is, and whether the real thumbstick keeps working. Settings apply
instantly, from your desktop or from inside VR.

It does not touch the headset camera, so passthrough / Room View keeps working.

> [!NOTE]
> **AI disclaimer:** Stick2Pad was written with the help of an AI coding assistant (Claude, by Anthropic):
> the driver, the settings app, the installer scripts, the logo and this README. It has been tested on
> one setup (Valve Index controllers on SteamVR, Windows 11), not reviewed line by line by a human.
> The driver patches SteamVR's input interface at runtime. Use it at your own risk, and keep the
> uninstaller handy if SteamVR misbehaves.

## Features

- Per hand: turn the trackpad-as-thumbstick on or off for the left and right controller separately
- Real thumbstick: keep it working (the trackpad takes over only while touched), or disable it
- Deadzone, sensitivity, click pressure, invert X / Y
- Hides the trackpad from games while it acts as a stick, so games don't see both
  (turn on "also send trackpad to games" if you want both)
- Live preview of where your thumb is and what stick position is being sent
- Settings panel inside the SteamVR dashboard, which starts automatically with SteamVR
- Changes apply instantly, with no SteamVR restart

## Requirements

- Windows 10 or 11, 64-bit
- SteamVR
- Valve Index controllers (the driver only acts on controllers that have both a trackpad and a thumbstick)

## Install

1. Download Stick2Pad: on GitHub, click the green **Code** button, then **Download ZIP**.
   Unzip it anywhere, for example your Downloads folder.
2. Close SteamVR.
3. Double-click **`Install.cmd`**.
4. Start SteamVR.
5. Open **Stick2Pad Settings** from the Start menu or your desktop, or open the SteamVR dashboard
   in VR and pick the **Stick2Pad** tab.

The installer copies Stick2Pad into `Steam\steamapps\common\Stick2Pad`, registers the driver with
SteamVR using SteamVR's own `vrpathreg` tool, and adds Start menu and desktop shortcuts.
It needs no admin rights.

Windows SmartScreen may warn about an unknown app the first time, because the files aren't code-signed.
Click **More info** and then **Run anyway**.

### Manual install

If you'd rather not run the script:

1. Copy `driver.vrdrivermanifest`, `bin`, `resources`, `Stick2PadSettings.exe`, `stick2pad.png` and
   `stick2pad.ico` into a folder, for example `C:\Program Files (x86)\Steam\steamapps\common\Stick2Pad`.
2. Register that folder with SteamVR (with SteamVR closed):
   ```
   "C:\Program Files (x86)\Steam\steamapps\common\SteamVR\bin\win64\vrpathreg.exe" adddriver "C:\Program Files (x86)\Steam\steamapps\common\Stick2Pad"
   ```
3. Start SteamVR and run `Stick2PadSettings.exe`.

## Using it

| Setting | What it does |
|---|---|
| Hand toggle | Turns trackpad-as-thumbstick on for that controller |
| real stick: keep | The real thumbstick still works; the trackpad takes over while you touch it |
| real stick: disable | The real thumbstick is ignored; only the trackpad drives the stick |
| deadzone | How far from the centre you have to move before the stick reacts |
| sensitivity | How quickly the stick reaches full tilt (1.00x = edge of the pad is full tilt) |
| click pressure | How hard you press the trackpad to make a thumbstick click |
| invert x / y | Flip left/right or up/down |
| also send trackpad to games | Off: games only see the stick. On: games see the trackpad too |

The circle shows your thumb on the trackpad (ring) and the stick position being sent (square).

### In VR

Stick2Pad adds a **Stick2Pad** tab to the SteamVR dashboard. Point at it with the laser and click,
the same as on the desktop. It starts with SteamVR. You can turn that off in SteamVR's settings,
under the startup overlay apps.

While SteamVR is running, closing the desktop window only hides it, so the VR panel keeps working.
Opening the shortcut brings the window back. The app quits by itself when SteamVR closes.

## Troubleshooting

**SteamVR still shows trackpad movement.**
Make sure "also send trackpad to games" is off for that hand, and that the hand's toggle is on.

**It does nothing.**
Check that the status at the top right says `steamvr on / 2 controllers`. If it says `driver not responding`,
SteamVR didn't load the driver: open SteamVR, go to Settings, then Startup / Shutdown, then Manage Add-ons,
and make sure **stick2pad** is on.

**Driver4VR.**
Don't use Driver4VR's trackpad-to-joystick feature together with Stick2Pad. On some setups that feature
crashes SteamVR when the headset camera is enabled. Stick2Pad replaces it and is safe with the camera on.

**SteamVR switched to the old dashboard UI.**
That's a Steam client issue that can happen after SteamVR crashes. Fully quit Steam
(Steam menu, then Exit) and start it again.

## Uninstall

Close SteamVR and double-click **`Uninstall.cmd`**. It unregisters the driver, removes the files and
shortcuts, and asks whether to delete your settings too.

## Files

| Path | What |
|---|---|
| `Steam\steamapps\common\Stick2Pad\` | Installed driver and settings app |
| `%LOCALAPPDATA%\Stick2Pad\settings.json` | Your settings (the driver re-reads this live) |
| `%LOCALAPPDATA%\Stick2Pad\status.txt` | Live status the driver writes for the settings app |
| `Steam\logs\vrserver.txt` | Driver log lines start with `stick2pad:` |

## How it works

The driver loads alongside SteamVR's own drivers. It hooks SteamVR's internal input interface
(`IVRDriverInput`) by patching the input object's function table, then watches for the
`/input/trackpad/*` and `/input/thumbstick/*` components that the Index controllers create. Trackpad
updates are turned into thumbstick updates using your settings. The trackpad values themselves are
zeroed unless you choose to pass them through. Because it only patches that one interface's table,
other parts of SteamVR, like the camera, are never intercepted.

The settings app is a WinForms app that writes `settings.json`. It also runs a SteamVR dashboard overlay:
the same UI is rendered off-screen into Direct3D 11 textures and laser-pointer events are sent back into it.

## Building from source

Sources are in `src\`:

- `stick2pad.cpp` is the driver. It needs MSVC and is built against the OpenVR ABI directly, with no SDK headers needed.
- `Stick2PadSettings.cs` is the settings app and VR overlay. It builds with the `csc.exe` that ships with .NET Framework 4.
- `make_logo.py` regenerates `stick2pad.png` and `stick2pad.ico` (needs Pillow).
- `build.cmd` builds both and copies them into the Steam folder. Edit the `vcvars64.bat` path at
  the top to match your Visual Studio Build Tools install.

```
cl /O2 /EHsc /MT /LD stick2pad.cpp /link /OUT:driver_stick2pad.dll
csc /target:winexe /optimize /platform:x64 /win32icon:stick2pad.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll Stick2PadSettings.cs
```
