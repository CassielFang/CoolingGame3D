@echo off
rem Launcher for the CoolingGame logic editor.
rem
rem This file is intentionally pure ASCII: .bat files containing non-ASCII bytes
rem get mangled by the console code page, which breaks parsing. All real logic
rem (finding a Python with PyQt6) lives in run-editor.ps1, which is UTF-8.
rem
rem Usage:
rem   run-editor.bat                 open the default case
rem   run-editor.bat <case dir>      open a specific case
rem   run-editor.bat --check         validate only, no window
rem   run-editor.bat --logic         open the card-logic window directly
rem   run-editor.bat --recipes       open the recipe workbench directly

setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0run-editor.ps1" %*
set "CODE=%errorlevel%"
if not "%CODE%"=="0" pause
exit /b %CODE%
