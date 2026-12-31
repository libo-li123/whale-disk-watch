@echo off
setlocal
powershell.exe -NoLogo -NoProfile -Command "Set-Location -LiteralPath '%~dp0'; & ([scriptblock]::Create([System.IO.File]::ReadAllText((Join-Path (Get-Location).Path 'build.ps1'))))"
if errorlevel 1 exit /b %errorlevel%
endlocal
exit /b 0
