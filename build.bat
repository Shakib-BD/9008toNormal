@echo off
setlocal EnableDelayedExpansion
REM ============================================================
REM  Build script for "9008 to Normal" (single exe)
REM  Run this on Windows by double-clicking it, or from a prompt.
REM ============================================================
cd /d "%~dp0"

echo.
echo ==== Building 9008 to Normal ====
echo Project folder: %cd%
echo.

if not exist "EdlToNormal.csproj" (
    echo [ERROR] EdlToNormal.csproj not found next to this script.
    echo         Keep build.bat inside the source\EdlToNormal folder.
    goto :fail
)

set "OUTDIR=%~dp0output"
set "TMPBUILD=%~dp0build_output"

REM ---- Preferred path: the .NET SDK (dotnet CLI) ----
where dotnet >nul 2>nul
if %errorlevel%==0 (
    echo Found the .NET SDK. Building with dotnet...
    echo.
    dotnet build "EdlToNormal.csproj" -c Release -o "%TMPBUILD%"
    if errorlevel 1 goto :builderr
    goto :collect
)

echo The .NET SDK ^(dotnet^) was not found. Trying Visual Studio MSBuild...
echo.

REM ---- Fallback: MSBuild from a Visual Studio install (via vswhere) ----
set "MSBUILD="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" set "VSWHERE=%ProgramFiles%\Microsoft Visual Studio\Installer\vswhere.exe"
if exist "%VSWHERE%" (
    for /f "usebackq tokens=*" %%i in (`"%VSWHERE%" -latest -requires Microsoft.Component.MSBuild -find MSBuild\**\Bin\MSBuild.exe`) do set "MSBUILD=%%i"
)

if not defined MSBUILD (
    echo [ERROR] No build tool found.
    echo.
    echo This project needs ONE of these installed:
    echo   1^) .NET SDK 6 or newer  -  https://dotnet.microsoft.com/download/dotnet
    echo      ^(simplest: install it, then run this script again^)
    echo   2^) Visual Studio 2022 with ".NET desktop development" workload
    echo.
    goto :fail
)

echo Found MSBuild:
echo   %MSBUILD%
echo Restoring packages and building...
echo.
"%MSBUILD%" "EdlToNormal.csproj" /t:Restore,Build /p:Configuration=Release /p:OutputPath="%TMPBUILD%\\"
if errorlevel 1 goto :builderr

:collect
echo.
if not exist "%TMPBUILD%\9008toNormal.exe" (
    echo [ERROR] Build finished but 9008toNormal.exe was not produced.
    goto :fail
)
if not exist "%OUTDIR%" mkdir "%OUTDIR%"
copy /y "%TMPBUILD%\9008toNormal.exe" "%OUTDIR%\9008toNormal.exe" >nul
if exist "%TMPBUILD%\9008toNormal.exe.config" copy /y "%TMPBUILD%\9008toNormal.exe.config" "%OUTDIR%\9008toNormal.exe.config" >nul

echo.
echo ==== DONE ====
echo The single exe is here:
echo   %OUTDIR%\9008toNormal.exe
echo.
echo You can delete the "build_output" folder; it is just intermediate files.
goto :end

:builderr
echo.
echo [ERROR] The build failed. Scroll up to see the first error message.
goto :fail

:fail
echo.
echo Build did not complete.
pause
exit /b 1

:end
echo.
pause
exit /b 0
