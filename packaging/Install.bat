@echo off
rem Installs the VRoid avatar mod into Trees Hate You (Steam). Double-click to run.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
pause
