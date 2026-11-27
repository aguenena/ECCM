@echo off
rem Makes release_vXYZ.ps1 / .bat for a new ECCM version. Examples: new_release   new_release 0.3.0   new_release -Bump minor -Title "IFIA renewals"
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0new_release.ps1" %*
pause
