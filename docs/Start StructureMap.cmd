@echo off
setlocal
set "EXE=%~dp0app\StructureMap.exe"
if not exist "%EXE%" (
  echo Extract all files from the ZIP before starting StructureMap.
  pause
  exit /b 1
)
if /I "%~1"=="--check-path" (
  echo %EXE%
  exit /b 0
)
if not defined STRUCTUREMAP_DATA_ROOT set "STRUCTUREMAP_DATA_ROOT=%~dp0."
start "" "%EXE%" %*
