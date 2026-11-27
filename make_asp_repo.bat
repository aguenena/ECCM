@echo off
rem ONE TIME: makes ASP its own git repository (GitHub aguenena/ECCM gets only the web app). See make_asp_repo.ps1.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0make_asp_repo.ps1" %*
pause
