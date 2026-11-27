@echo off
rem Deploys eccm-web to Azure only (no build / commit / tag). Options in release.ps1. Normally use release_vXYZ.bat instead.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0release.ps1" %*
echo.
pause
