@echo off
cd /d "%~dp0"
echo Building the phone version...
python --version >nul 2>&1
if errorlevel 1 (
  echo Python is missing. Install it from python.org and tick "Add python.exe to PATH".
  pause
  exit /b
)
python -m pip install --quiet cryptography
python patch_apk.py --phone
pause
