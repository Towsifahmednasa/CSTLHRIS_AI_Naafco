@echo off
rem Saves the OpenAI key in the settings file of this computer only. Nothing is sent anywhere.
echo Started> "%~dp0openai-key-result.local.txt"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0set-openai-key.ps1"
pause
