@echo off
rem cai-ai.bat - chon nguon AI (Gemini/Groq/OpenRouter/Ollama/offline), kiem tra khoa, ghi .env, khoi dong lai core-api
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\cai-ai.ps1"
pause
endlocal
