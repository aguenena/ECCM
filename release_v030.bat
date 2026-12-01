@echo off
rem ECCM 0.3.0 (Manager access & admin tiers): build, commit, tag, push and deploy to Azure in one go (see release_v030.ps1). az login first.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0release_v030.ps1" %*
pause
