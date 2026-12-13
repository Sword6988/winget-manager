@echo off
setlocal EnableExtensions
rem =====================================================================
rem  UiTest build & run (one click).
rem
rem  Output: tests\UiTest\bin\Release\UiTest.exe, then runs it.
rem  Exit code: 0 = all assertions passed, 1 = failures, 2 = no toolchain.
rem
rem  Why a separate project: SelfTest links no System.Windows on purpose, so
rem  layout bugs (dialog height / clipped buttons) could only be caught by a
rem  human looking at the window. This one runs on an STA thread and drives
rem  Controls\DialogSizer.cs with an off-screen window tree.
rem
rem  Requires the .NET SDK CLI (dotnet) or any MSBuild + net48 reference
rem  assemblies. No NuGet, no Visual Studio components.
rem
rem  NOTE: keep this file ASCII-only. cmd.exe reads .bat with the OEM code
rem  page; a UTF-8 BOM-less Chinese comment gets misparsed and can swallow
rem  the following backslash, which breaks every path in the script.
rem
rem  Usage:   run.bat
rem =====================================================================

set "HERE=%~dp0"
set "PROJ=%HERE%UiTest.csproj"
set "EXE=%HERE%bin\Release\UiTest.exe"

if not exist "%PROJ%" goto :no_proj

where dotnet >nul 2>&1
if errorlevel 1 goto :no_dotnet

pushd "%HERE%"
echo [1/2] dotnet build -c Release ...
dotnet build "%PROJ%" -c Release -v minimal --nologo
if errorlevel 1 goto :build_failed

echo [2/2] Running bin\Release\UiTest.exe ...
echo.
"%EXE%"
set "RC=%ERRORLEVEL%"
popd
echo.
if "%RC%"=="0" (echo [UiTest] PASS - all assertions passed.) else (echo [UiTest] FAIL - see the failing assertions above.)
endlocal & exit /b %RC%

:no_proj
echo [ERROR] Project file not found: %PROJ%
endlocal & exit /b 2

:no_dotnet
echo [ERROR] The .NET SDK CLI (dotnet) was not found on PATH.
echo         Install the SDK or build the csproj with MSBuild manually.
endlocal & exit /b 2

:build_failed
popd
echo [ERROR] Build failed - see the output above.
endlocal & exit /b 2
