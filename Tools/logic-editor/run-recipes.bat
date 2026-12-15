@echo off
rem Launcher for the recipe workbench.
rem This file is intentionally pure ASCII for the same reason as run-editor.bat.
rem
rem Usage:
rem   run-recipes.bat                open the default case
rem   run-recipes.bat <case dir>     open a specific case

setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0run-editor.ps1" --recipes %*
set "CODE=%errorlevel%"
if not "%CODE%"=="0" pause
exit /b %CODE%
