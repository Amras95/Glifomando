@echo off
rem Crea exe\XboxADualSense.exe. Necesita el SDK de .NET 10: https://dotnet.microsoft.com/download
cd /d "%~dp0"
dotnet publish XboxADualSense -c Release -o exe
if errorlevel 1 (
  echo.
  echo No se ha podido compilar.
  if not defined CI pause
  exit /b 1
)
echo.
echo Listo: exe\XboxADualSense.exe
if not defined CI pause
