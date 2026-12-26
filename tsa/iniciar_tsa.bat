@echo off
setlocal
cd /d "%~dp0"
chcp 65001 >nul
title La Quimera T.S.A. v4.0
set "PY="
py -3 -c "import sys;sys.exit(sys.version_info<(3,10))" >nul 2>&1 && set "PY=py -3"
if not defined PY python -c "import sys;sys.exit(sys.version_info<(3,10))" >nul 2>&1 && set "PY=python"
if not defined PY (
  echo Falta Python 3.10 o superior.
  echo Instalalo desde https://www.python.org/downloads/ y marca "Add python.exe to PATH".
  pause
  exit /b 1
)
%PY% tsa_orchestrator.py %*
if errorlevel 1 pause
