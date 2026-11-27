@echo off
rem ECCM web app - run locally on https://localhost:7241
rem   run.bat          Dev sign-in (signs in as Eccm:DevUser, Development only)
rem   run.bat entra    Entra sign-in (needs AzureAd:ClientId in appsettings.json)
rem Needs: az login (or Visual Studio sign-in) with access to AmSpecApps.eccm and appeccmst.
cd /d "%~dp0Eccm.Web"
setlocal
set PROFILE=Eccm.Web (Dev sign-in)
if /i "%1"=="entra" set PROFILE=Eccm.Web (Entra sign-in)

where dotnet >nul 2>&1 || (echo .NET SDK not found - install the .NET 10 SDK. & pause & exit /b 1)

rem HTTPS development certificate (asks once to trust it)
dotnet dev-certs https --check --trust >nul 2>&1 || dotnet dev-certs https --trust

echo Starting ECCM (%PROFILE%) from %CD%
echo Open https://localhost:7241  -  press Ctrl+C to stop.
rem open the browser once the app has had time to start
start "" /min cmd /c "timeout /t 10 /nobreak >nul & start https://localhost:7241"
dotnet run --launch-profile "%PROFILE%"
if errorlevel 1 pause
endlocal
