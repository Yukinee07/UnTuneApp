@echo off
rem Gives UnTune on an Android phone the permission to hear other apps for good, so Android stops asking to share the screen.
rem It changes one setting of one app (PROJECT_MEDIA of my.iium.untune). To undo it: this file with the word "undo".
setlocal
cd /d "%~dp0"
title UnTune phone setup
echo.
echo  UnTune phone setup
echo  ------------------
echo  Before you go on, on the phone:
echo.
echo   1. Install UnTune.
echo   2. Settings, About phone: tap "Build number" seven times.
echo   3. Settings, System, Developer options: turn on "USB debugging".
echo      (Xiaomi: also turn on "USB debugging (Security settings)".)
echo   4. Connect the phone with its cable. If the phone asks "Allow USB debugging?", tap Allow.
echo.
pause

set "ADB="
where adb >nul 2>nul && set "ADB=adb"
if exist "%~dp0platform-tools\adb.exe" set "ADB=%~dp0platform-tools\adb.exe"
if not defined ADB (
  echo.
  echo  Getting Google's phone tool, about 8 MB...
  "%SystemRoot%\System32\curl.exe" -L --fail -o platform-tools.zip https://dl.google.com/android/repository/platform-tools-latest-windows.zip || goto :nonet
  "%SystemRoot%\System32\tar.exe" -xf platform-tools.zip || goto :nonet
  del platform-tools.zip
  set "ADB=%~dp0platform-tools\adb.exe"
)

echo.
echo  Looking for the phone. Watch its screen and tap Allow if it asks...
"%ADB%" start-server >nul 2>nul
set /a TRIES=0
:look
"%ADB%" get-state 2>nul | findstr /b "device" >nul && goto :found
set /a TRIES+=1
if %TRIES% geq 30 goto :nophone
ping -n 3 127.0.0.1 >nul
goto :look

:found
"%ADB%" shell pm path my.iium.untune | findstr "package:" >nul || goto :noapp
set "MODE=allow"
if /i "%~1"=="undo" set "MODE=default"
"%ADB%" shell appops set my.iium.untune PROJECT_MEDIA %MODE% || goto :refused
"%ADB%" shell appops get my.iium.untune PROJECT_MEDIA | findstr /i "%MODE%" >nul || if "%MODE%"=="allow" goto :refused
echo.
if "%MODE%"=="allow" (echo  Done. Android will not ask again. Close UnTune on the phone and open it once.) else (echo  Undone. Android asks again from now on.)
echo  You can turn "USB debugging" off now and unplug the phone.
goto :end

:nonet
echo.
echo  The phone tool could not be downloaded. Check the internet connection and open this file again.
goto :end
:nophone
echo.
echo  No phone was found. Check the cable and "USB debugging", unlock the phone, tap Allow, then open this file again.
goto :end
:noapp
echo.
echo  UnTune is not installed on this phone yet. Install it, then open this file again.
goto :end
:refused
echo.
echo  The phone did not accept the change. On Xiaomi, Redmi and POCO turn on "USB debugging (Security settings)"
echo  in the Developer options, on Oppo and realme "Disable permission monitoring", then open this file again.
:end
echo.
pause
