@echo off
title CoreHush Launcher
echo =======================================================
echo          Starting CoreHush Native Desktop App
echo =======================================================
cd /d "%~dp0"

if not exist "%~dp0CoreHush.exe" (
    echo [ERROR] CoreHush.exe is missing!
    echo Please EXTRACT the zip folder first, then run this file.
    pause
    exit /b 1
)

start "" "%~dp0CoreHush.exe"
exit /b 0
