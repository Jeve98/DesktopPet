@echo off
rem ============================================================
rem  DesktopPet 빌드 스크립트
rem  Windows 10/11에 기본 포함된 .NET Framework 4.8 컴파일러로
rem  빌드합니다. 따로 설치할 것이 없습니다. 더블클릭하면 됩니다.
rem  결과물: 이 폴더의 DesktopPet.exe
rem ============================================================
setlocal
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [오류] C# 컴파일러를 찾지 못했어요: %CSC%
  echo .NET Framework 4.8이 설치돼 있는지 확인하세요 (Windows 10/11 기본 포함).
  pause
  exit /b 1
)

"%CSC%" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ ^
  /out:DesktopPet.exe ^
  /win32icon:pet.ico /win32manifest:app.manifest /resource:pet.ico,DesktopPet.pet.ico ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:System.Web.Extensions.dll /r:System.IO.Compression.dll ^
  /recurse:src\*.cs

if errorlevel 1 (
  echo.
  echo [실패] 빌드 중 오류가 발생했어요.
  pause
  exit /b 1
)

echo.
echo [완료] DesktopPet.exe 생성됨.
pause
