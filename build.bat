@echo off
REM ==========================================================
REM  DesktopPet build script
REM  Uses the C# compiler built into .NET Framework 4.8
REM  (included in Windows 10/11). Nothing to install.
REM  Double-click, or run from Command Prompt (cmd).
REM  Output: DesktopPet.exe in this folder.
REM  NOTE: kept ASCII-only on purpose so cmd never mis-reads it
REM  on non-UTF-8 locales. (The app's UI/text stays Korean.)
REM ==========================================================
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [ERROR] C# compiler not found: %CSC%
  echo Make sure .NET Framework 4.8 is installed ^(built into Windows 10/11^).
  pause
  exit /b 1
)

"%CSC%" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /out:DesktopPet.exe /win32icon:pet.ico /win32manifest:app.manifest /resource:pet.ico,DesktopPet.pet.ico /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /recurse:src\*.cs

if errorlevel 1 (
  echo.
  echo [FAILED] Build error. See messages above.
  pause
  exit /b 1
)

echo.
echo [DONE] DesktopPet.exe created in this folder.
pause
