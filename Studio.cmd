@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0studio.ps1" %*
if errorlevel 1 (
  echo Studio failed. Check the message above. 1>&2
  if "%~1"=="" pause
  exit /b 1
)
