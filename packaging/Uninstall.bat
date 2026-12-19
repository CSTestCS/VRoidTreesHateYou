@echo off
rem Removes the VRoid avatar mod from Trees Hate You (Steam).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -Uninstall %*
pause
