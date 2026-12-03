@echo off
setlocal
set "PHPDEVTRAY_PROJECT=%~dp0"
for /f "delims=" %%V in ('powershell -NoProfile -Command "([xml](Get-Content -Raw -LiteralPath (Join-Path $env:PHPDEVTRAY_PROJECT 'Directory.Build.props'))).Project.PropertyGroup.Version"') do set "releaseVersion=%%V"
set "app=%PHPDEVTRAY_PROJECT%artifacts\releases\%releaseVersion%\PhpDevTray.exe"
if not defined releaseVersion exit /b 1
if not exist "%app%" (
  echo Build the application first: powershell -File scripts\build.ps1 -Publish
  exit /b 1
)
start "" "%app%" --data-directory "%PHPDEVTRAY_PROJECT%artifacts\local-profile"
