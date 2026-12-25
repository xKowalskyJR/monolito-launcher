@echo off
if not exist "%~dp0dist\Monolito.exe" powershell -ExecutionPolicy Bypass -File "%~dp0build.ps1" -SemTeste
start "" "%~dp0dist\Monolito.exe"
