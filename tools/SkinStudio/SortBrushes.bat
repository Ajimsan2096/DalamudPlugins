@echo off
rem Skin Studio: drag brush archives (.zip, .rar, .7z) or folders onto this file to sort them into packs.
rem Skin Studio: arrastra comprimidos de pinceles (.zip, .rar, .7z) o carpetas sobre este archivo para ordenarlos en paquetes.
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0SortBrushes.ps1" %*
pause
