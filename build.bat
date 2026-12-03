@echo off
rem =====================================================================
rem  MagicScreen build script
rem  Uses ONLY the C# compiler shipped with Windows (.NET Framework 4.x)
rem  -> no Visual Studio, no NuGet, no .NET SDK required.
rem
rem  Output: MagicScreen.exe (tray app + settings window + remote mode)
rem =====================================================================
setlocal
cd /d "%~dp0"

set "SRC=%~dp0src"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] csc.exe not found.
    echo         This build needs the .NET Framework 4.x compiler that ships with Windows.
    pause
    exit /b 1
)

echo [1/1] Building MagicScreen.exe ...
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /win32manifest:"%SRC%\app.manifest" /win32icon:"%SRC%\app.ico" /out:"%~dp0MagicScreen.exe" /resource:"%SRC%\avatar.png" /resource:"%SRC%\assets\overlay-away.jpg",overlay-away.jpg /resource:"%SRC%\assets\overlay-remote.jpg",overlay-remote.jpg /resource:"%SRC%\assets\overlay-task.jpg",overlay-task.jpg /resource:"%SRC%\assets\overlay-standby.jpg",overlay-standby.jpg /r:System.Windows.Forms.dll /r:System.Drawing.dll "%SRC%\*.cs"
if errorlevel 1 goto :fail

echo.
echo [OK] MagicScreen.exe is ready in this folder.
echo.
echo Tip: to build the installer (needs Inno Setup 6):
echo      "%%ProgramFiles(x86)%%\Inno Setup 6\ISCC.exe" installer\MagicScreen.iss
pause
exit /b 0

:fail
echo.
echo [FAILED] See the compiler output above.
pause
exit /b 1
