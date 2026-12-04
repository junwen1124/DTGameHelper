@echo off
chcp 65001 >nul
title DT 游戏助手 - build
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [ERROR] csc.exe not found. .NET Framework 4.x is required.
  pause
  exit /b 1
)

echo [1/2] Rendering icon ...
if not exist tools mkdir tools
"%CSC%" /nologo /target:exe /out:tools\MakeIcon.exe ^
  /r:System.dll /r:System.Drawing.dll ^
  tools\MakeIcon.cs src\Logo.cs
if errorlevel 1 (
  echo [ERROR] icon tool build failed.
  pause
  exit /b 1
)
tools\MakeIcon.exe src\app.ico tools\_icon.png
if errorlevel 1 (
  echo [ERROR] icon generation failed.
  pause
  exit /b 1
)

echo [2/2] Compiling DTGameHelper.exe ...
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /win32manifest:src\app.manifest ^
  /win32icon:src\app.ico ^
  /resource:src\app.ico,app.ico ^
  /out:DTGameHelper.exe ^
  /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  src\GPXBG.cs src\Gui.cs src\ReportForm.cs src\Tweaks.cs src\GpuMask.cs src\NvDrs.cs src\RiskForm.cs src\Splash.cs src\Logo.cs

if errorlevel 1 (
  echo [ERROR] build failed.
  pause
  exit /b 1
)

echo.
echo Build OK: %~dp0DTGameHelper.exe
for %%F in (DTGameHelper.exe) do echo Size: %%~zF bytes
pause
