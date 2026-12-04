@echo off
setlocal
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -File "%~dp0Refresh-LocalCatalog.ps1"
exit /b %errorlevel%
