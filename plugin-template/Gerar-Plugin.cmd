@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Gerar-Plugin.ps1"
if errorlevel 1 (
  echo.
  echo Corrija a configuracao indicada acima e tente novamente.
) else (
  echo.
  echo Plugin gerado na pasta pronto.
)
pause
