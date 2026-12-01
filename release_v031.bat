@echo off
rem ECCM 0.3.1 (Manager grants: rolled-out types only): build, commit, tag, push and deploy to Azure in one go (see release_v031.ps1). az login first.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0release_v031.ps1" %*
pause
