@echo off
rem ECCM web app - build (Debug by default; "build.bat Release" for a release build)
cd /d "%~dp0"
setlocal
set CONFIG=%1
if "%CONFIG%"=="" set CONFIG=Debug

where dotnet >nul 2>&1 || (echo .NET SDK not found - install the .NET 10 SDK. & pause & exit /b 1)
echo .NET SDK:
dotnet --version

echo.
echo Building Eccm.sln (%CONFIG%) in %CD%
dotnet build Eccm.sln -c %CONFIG%
if errorlevel 1 (
    echo.
    echo BUILD FAILED - see the errors above.
    pause
    exit /b 1
)
echo.
echo Build OK.
endlocal
