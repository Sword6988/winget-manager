@echo off
setlocal EnableExtensions
rem =====================================================================
rem  Winget Manager - single-file portable build (dotnet SDK only)
rem
rem  Output: dist\WingetManager.exe   (exactly one file, no pdb, no config)
rem
rem  Use this when build-release.bat cannot run: it needs Visual Studio
rem  MSBuild or the offline toolchain in tools\build-deps. This script
rem  needs nothing but the .NET SDK (any version that can target net48)
rem  and the .NET Framework 4.8 reference assemblies.
rem
rem  WHY A SIDE PROJECT: the real project is legacy-style, and `dotnet
rem  msbuild` skips the WPF markup-compile pass on legacy projects, so
rem  every x:Name field goes missing (hundreds of CS0103). tools\pack-sdk
rem  re-globs the same sources into an SDK-style project so markup compile
rem  runs. The main csproj is not modified.
rem
rem  NOTE: keep this file ASCII-only. cmd.exe reads .bat with the OEM code
rem  page; a Chinese comment gets misparsed and can swallow the following
rem  backslash, which breaks every path in the script.
rem
rem  Usage:   build-exe.bat          (double-click: window stays open)
rem           build-exe.bat nopause  (CI / console: never pauses)
rem =====================================================================

set "ROOT=%~dp0"
set "PACKPROJ=%ROOT%tools\pack-sdk\Pack.csproj"
set "PACKOUT=%ROOT%tools\pack-sdk\out"
set "DIST=%ROOT%dist"
set "DOTNET="
rem Double-click detection: set HOLD=1 unless caller passed "nopause".
rem Every exit path funnels through :finish, which pauses when HOLD=1.
set "HOLD=1"
if /i "%~1"=="nopause" set "HOLD=0"

if not exist "%PACKPROJ%" goto :no_proj
if not exist "%ROOT%WingetManagerWpf\WingetManagerWpf.csproj" goto :no_src

rem --- locate the SDK CLI ------------------------------------------------
where dotnet >nul 2>nul
if not errorlevel 1 set "DOTNET=dotnet"
if not defined DOTNET if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
if not defined DOTNET if exist "%ProgramFiles(x86)%\dotnet\dotnet.exe" set "DOTNET=%ProgramFiles(x86)%\dotnet\dotnet.exe"
if not defined DOTNET goto :no_dotnet

set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"

rem --- 0) pre-flight: the shipped exe must not be running -----------------
rem dist\WingetManager.exe is locked while the app runs, so the copy in step
rem 3 fails AFTER a successful build. That reads like a build failure, so
rem refuse up front instead. (Portable mode also keeps Data\ next to the exe,
rem and a running instance would be writing to it while we replace the file.)
tasklist /fi "imagename eq WingetManager.exe" 2>nul | find /i "WingetManager.exe" >nul
if not errorlevel 1 goto :running

rem --- 1) clean ---------------------------------------------------------
rem Always wipe obj/out: a stale obj from a previous run makes the markup
rem compile skip regenerating *.g.cs and silently keeps deleted x:Name
rem fields alive (which is exactly the bug class this build exists to catch).
echo [1/4] Cleaning previous output ...
if exist "%ROOT%tools\pack-sdk\obj" rd /s /q "%ROOT%tools\pack-sdk\obj"
if exist "%PACKOUT%" rd /s /q "%PACKOUT%"

rem --- 2) build ---------------------------------------------------------
echo [2/4] Building Release^|AnyCPU via: %DOTNET%
"%DOTNET%" build "%PACKPROJ%" -c Release -v minimal --nologo
if errorlevel 1 goto :build_failed

if not exist "%PACKOUT%\WingetManager.exe" goto :no_output

rem --- 3) collect single-file output ------------------------------------
rem Never wipe dist\ wholesale: in portable mode the app keeps its user data
rem in dist\Data (selection.json, metadata-cache.json, logs\). Remove only
rem the build artifacts.
echo [3/4] Collecting single-file output ...
if not exist "%DIST%" mkdir "%DIST%"
del /q "%DIST%\WingetManager.exe" 2>nul
del /q "%DIST%\*.pdb" 2>nul
del /q "%DIST%\*.config" 2>nul
del /q "%DIST%\*.dll" 2>nul
copy /y "%PACKOUT%\WingetManager.exe" "%DIST%\WingetManager.exe" >nul
if errorlevel 1 goto :copy_failed

rem --- 4) dependency leak check -----------------------------------------
set "LEAK=0"
if exist "%PACKOUT%\*.dll" set "LEAK=1"
if exist "%PACKOUT%\*.config" set "LEAK=1"
if exist "%PACKOUT%\*.pdb" set "LEAK=1"
if "%LEAK%"=="1" goto :leak_warn

echo [4/4] OK
echo.
for %%f in ("%DIST%\WingetManager.exe") do echo   File : %%~ff
for %%f in ("%DIST%\WingetManager.exe") do echo   Size : %%~zf bytes
echo   Deps : none (framework-only, embedded XAML + icon + manifest)
echo.
certutil -hashfile "%DIST%\WingetManager.exe" SHA256
echo.
echo  Copy dist\WingetManager.exe to any Windows machine with .NET Framework 4.8.
echo.
goto :ok

:leak_warn
echo [4/4] WARNING - build output contains extra files besides the exe:
dir /b "%PACKOUT%"
echo.
echo The single-file copy in dist\ is still valid, but please check why the
echo build produced sibling files (a NuGet reference was probably added).
goto :ok

:ok
set "RC=0"
goto :finish

:running
echo [ERROR] WingetManager.exe is running.
echo.
echo   Close the application, then run this script again. The exe in dist\ is
echo   locked while it runs, so the final copy would fail after a full build.
set "RC=1"
goto :finish

:no_proj
echo [ERROR] Pack project not found:
echo         %PACKPROJ%
set "RC=1"
goto :finish

:no_src
echo [ERROR] Source project not found:
echo         %ROOT%WingetManagerWpf\WingetManagerWpf.csproj
set "RC=1"
goto :finish

:no_dotnet
echo [ERROR] The .NET SDK CLI (dotnet) was not found.
echo.
echo   Install the .NET SDK from https://dotnet.microsoft.com/download
echo   No Visual Studio and no admin rights are required for the SDK itself.
echo.
echo   Alternative (needs Visual Studio or tools\build-deps):
echo     build-release.bat
set "RC=1"
goto :finish

:build_failed
echo.
echo [ERROR] Build failed. See the compiler output above.
set "RC=1"
goto :finish

:no_output
echo [ERROR] Build reported success but %PACKOUT%\WingetManager.exe is missing.
echo         Check the AssemblyName in tools\pack-sdk\Pack.csproj.
set "RC=1"
goto :finish

:copy_failed
echo [ERROR] Could not copy the exe into %DIST%.
echo         The most common cause is that WingetManager.exe is still running
echo         (close it and run this script again).
set "RC=1"
goto :finish

rem ---------------------------------------------------------------------
rem Single exit funnel: pause only for double-click (HOLD=1) so the user
rem can read the result; console/CI runs (nopause) return immediately.
rem ---------------------------------------------------------------------
:finish
echo.
if "%HOLD%"=="1" pause
endlocal & exit /b %RC%
