@echo off
rem Crea exe\Glifomando.exe. Necesita el SDK de .NET 10: https://dotnet.microsoft.com/download
cd /d "%~dp0"
dotnet publish Glifomando -c Release -o exe
if errorlevel 1 (
  echo.
  echo No se ha podido compilar.
  if not defined CI pause
  exit /b 1
)
echo.
echo Listo: exe\Glifomando.exe
if not defined CI pause
