@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Start-Telegram.ps1"
if errorlevel 1 pause
