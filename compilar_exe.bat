@echo off
cd /d "%~dp0"
dotnet publish OneScript.csproj -c Release -r win-x64 --self-contained false -o Build/
if errorlevel 1 (
  echo.
  echo Error al compilar OneScript.
  pause
  exit /b 1
)
echo.
echo Listo: Build\OneScript.exe
pause
