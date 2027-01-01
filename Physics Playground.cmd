@echo off
setlocal
cd /d "%~dp0"
if not exist "PhysicsHost\bin\Release\net10.0\win-x64\PhysicsHost.exe" (
    dotnet build PhysicsHost -c Release -p:RestoreLockedMode=true || goto failed
)
if not exist ".build\PhysicsPlayground.exe" (
    powershell.exe -NoProfile -File ".\desktop\build.ps1" -Playground || goto failed
)
".build\PhysicsPlayground.exe"
if errorlevel 1 goto failed
exit /b 0
:failed
echo Physics Playground failed. See docs\STAGE1_PHYSICS_COMPLETION.md
pause
exit /b 1
