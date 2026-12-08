@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1" -CheckOnly
if errorlevel 1 echo Revisa el error anterior.
pause
