@echo off
setlocal EnableExtensions
title ZEDEPE Fan Control - Build
cd /d "%~dp0"

echo ==================================================
echo   ZEDEPE Fan Control For ThinkPad L13 - Build
echo ==================================================
echo.

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto no_csc

if not exist "build" mkdir "build"
if exist "build\Fan Control.exe" del /q "build\Fan Control.exe"
copy /y "Fan Control.ico" "build\app.ico" >nul

echo [1/2] Compiling Fan Control.exe ...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /warn:4 /out:"build\Fan Control.exe" /win32icon:"Fan Control.ico" /win32manifest:"Fan Control.manifest" /resource:build\app.ico,app.ico /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\*.cs
if errorlevel 1 goto build_failed
if not exist "build\Fan Control.exe" goto build_failed
xcopy "ec" "build\ec" /e /i /y /q >nul
echo       OK: build\Fan Control.exe
echo.

echo [2/2] Looking for Inno Setup ...
set "ISCC="
set "PF86=%ProgramFiles(x86)%"
if exist "%PF86%\Inno Setup 6\ISCC.exe" set "ISCC=%PF86%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%PF86%\Inno Setup 7\ISCC.exe" set "ISCC=%PF86%\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 7\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 7\ISCC.exe"
if not defined ISCC for %%I in (ISCC.exe) do if not "%%~$PATH:I"=="" set "ISCC=%%~$PATH:I"
if not defined ISCC goto no_inno

echo       Using: %ISCC%
echo.
"%ISCC%" "Fan Control Setup.iss"
if errorlevel 1 goto setup_failed

echo.
echo ==================================================
echo   Done. The installer is here:
echo   Output\ZEDEPE Fan Control For ThinkPad L13 Setup.exe
echo ==================================================
if exist "Output\ZEDEPE Fan Control For ThinkPad L13 Setup.exe" explorer /select,"%~dp0Output\ZEDEPE Fan Control For ThinkPad L13 Setup.exe"
pause
exit /b 0

:no_csc
echo ERROR: The .NET Framework 4 compiler was not found at
echo   %CSC%
echo Install the .NET Framework 4.8 runtime and run this file again.
pause
exit /b 1

:build_failed
echo.
echo ERROR: Fan Control.exe could not be built. Read the messages above.
pause
exit /b 1

:no_inno
echo.
echo Fan Control.exe was built: build\Fan Control.exe
echo Inno Setup 6 was not found, so the installer was not created.
echo Install it from https://jrsoftware.org/isdl.php and run this file again,
echo or open "Fan Control Setup.iss" in Inno Setup and press Compile.
pause
exit /b 2

:setup_failed
echo.
echo ERROR: Inno Setup could not build the installer. Read the messages above.
pause
exit /b 3
