@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-tools\Compilar.ps1" %*
if errorlevel 1 pause
