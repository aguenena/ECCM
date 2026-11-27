@echo off
rem ECCM 0.2.0 (Admin & Help): build, commit, tag, push and deploy to Azure in one go (see release_v020.ps1). az login first.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0release_v020.ps1" %*
pause
