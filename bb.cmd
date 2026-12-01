@echo off
rem BeBoosted launcher. From the repo root:
rem   .\bb               start the desktop app  [Debug]
rem   .\bb release       start the desktop app  [Release]
rem   .\bb seed <folder> start [Debug] on a disposable profile at <folder>, filled with sample projects
rem                      (only clears a folder bb seed made; never your real profile)
rem   .\bb package       build the installer    publish\BeBoosted-Setup-<version>.exe
rem   .\bb install       build and install/update the clickable app (your data is kept)
setlocal
set "PROJ=%~dp0src\BeBoosted.Desktop\BeBoosted.Desktop.csproj"
set "PS=powershell"
where pwsh >nul 2>nul && set "PS=pwsh"
if /i "%~1"=="package" (
  %PS% -NoProfile -ExecutionPolicy Bypass -File "%~dp0packaging\package.ps1"
) else if /i "%~1"=="install" (
  %PS% -NoProfile -ExecutionPolicy Bypass -File "%~dp0packaging\package.ps1" -Install
) else if /i "%~1"=="release" (
  echo Starting BeBoosted [Release] ...
  dotnet run --project "%PROJ%" -c Release
) else if /i "%~1"=="seed" (
  if "%~2"=="" (
    echo Usage: bb seed ^<folder^>
    exit /b 2
  )
  echo Starting BeBoosted [Debug] on a seeded profile ...
  dotnet run --project "%PROJ%" -c Debug -- --seed-workspaces "%~2"
) else (
  echo Starting BeBoosted [Debug] ...
  dotnet run --project "%PROJ%" -c Debug
)
