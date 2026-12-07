@echo off
rem Builds the Stick2Pad SteamVR driver and the settings app.
setlocal
set ROOT=%~dp0..
call "D:\LytanicTools\VSBuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
if not exist "%ROOT%\driver\stick2pad\bin\win64" mkdir "%ROOT%\driver\stick2pad\bin\win64"
pushd "%~dp0"
cl /nologo /O2 /EHsc /MT /W3 /LD stick2pad.cpp /Fo"%TEMP%\stick2pad.obj" /link /OUT:"%ROOT%\driver\stick2pad\bin\win64\driver_stick2pad.dll" /IMPLIB:"%TEMP%\driver_stick2pad.lib" || (popd & exit /b 1)
popd
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize /platform:x64 /win32icon:"%~dp0stick2pad.ico" /out:"%ROOT%\Stick2PadSettings.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "%~dp0Stick2PadSettings.cs" || exit /b 1
rem install copy that SteamVR loads (SteamVR must be closed)
set DST=C:\Program Files (x86)\Steam\steamapps\common\Stick2Pad
xcopy /E /Y /I /Q "%ROOT%\driver\stick2pad" "%DST%" >nul || exit /b 1
copy /Y "%ROOT%\Stick2PadSettings.exe" "%DST%\Stick2PadSettings.exe" >nul
copy /Y "%~dp0stick2pad.png" "%DST%\stick2pad.png" >nul
echo BUILD OK
