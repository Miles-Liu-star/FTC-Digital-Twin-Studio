@echo off
setlocal

REM Switch to the project root directory
pushd "%~dp0"
if errorlevel 1 (
    echo ERROR: Cannot access the project directory.
    pause
    exit /b 1
)

REM Launch Studio with a clean PowerShell environment
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0studio.ps1" %*

REM Preserve the PowerShell exit code
set "STUDIO_EXIT_CODE=%ERRORLEVEL%"

REM Restore the original directory
popd

REM Handle startup errors
if not "%STUDIO_EXIT_CODE%"=="0" (
    echo.
    echo Studio failed. Check the error messages above.
    if "%~1"=="" pause
)

exit /b %STUDIO_EXIT_CODE%