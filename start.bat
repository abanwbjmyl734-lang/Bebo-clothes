@echo off
chcp 65001 >nul
cd /d "%~dp0"
if not exist "BeboClothesServer.exe" (
    echo Building Bebo Clothes Server...
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
)
echo Starting Bebo Clothes Store (http://127.0.0.1:3000)...
start "" http://127.0.0.1:3000/
"%~dp0BeboClothesServer.exe" 3000
pause
