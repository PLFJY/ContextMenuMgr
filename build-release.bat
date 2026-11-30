@echo off
cd /d %~dp0

pwsh -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Configuration Release %*
