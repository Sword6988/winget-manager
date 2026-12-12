@echo off
setlocal EnableExtensions
rem =====================================================================
rem  One-shot: build SelfTest, run it, and leave a UTF-8 log behind.
rem
rem  Why this exists: some environments refuse to let the agent invoke the
rem  build toolchain (security policy blocks known compiler binaries).
rem  This script does the same job from YOUR shell, so nothing is blocked.
rem
rem  Output: selftest-last.log  (UTF-8, same folder as this file)
rem  Exit code: whatever build-and-run.bat returned
rem             (0 = all assertions passed, 1 = failures, 2 = no toolchain)
rem
rem  NOTE: keep this file ASCII-only. A BOM-less UTF-8 Chinese comment is
rem  fine for editors but cmd.exe reads .bat with the OEM code page.
rem =====================================================================

set "HERE=%~dp0"
set "LOG=%HERE%selftest-last.log"

rem UTF-8 console => the log gets UTF-8 bytes, readable by any editor/agent
chcp 65001 >nul 2>&1

cd /d "%HERE%"
echo [verify] running build-and-run.bat, log -> "%LOG%"
echo.

call "%HERE%build-and-run.bat" > "%LOG%" 2>&1
set "RC=%ERRORLEVEL%"

rem Append the verdict so the log is self-explanatory even out of context
echo.>>"%LOG%"
echo === exit code: %RC% ===>>"%LOG%"
if "%RC%"=="0" echo === result: PASS ===>>"%LOG%"
if not "%RC%"=="0" echo === result: FAIL / no toolchain ===>>"%LOG%"

type "%LOG%"
echo.
if "%RC%"=="0" (echo [verify] PASS - log written to "%LOG%") else (echo [verify] FAIL - log written to "%LOG%")
echo.
pause >nul
endlocal & exit /b %RC%
