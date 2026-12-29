@echo off
setlocal DisableDelayedExpansion
start "" /wait "%~dp0Launcher.exe" --restore-original
exit /b %errorlevel%
