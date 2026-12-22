@echo off
rem Builds drvsetupxp.exe (static CRT, no runtime to install).
rem Usage: build.cmd [x86|x64]      (default: both; results in bin\x86 and bin\x64)
rem Runs on Windows XP only when built with the XP toolset: MSVC 14.16 (v141) and the Windows 7.1A SDK,
rem from the Visual Studio Installer component "C++ Windows XP Support for VS 2017 (v141) tools".
rem Without it the default toolset is used and the exe needs Windows 7 or later.
setlocal
if "%~1"=="" (call "%~f0" x86 || exit /b 1) & (call "%~f0" x64 || exit /b 1) & exit /b 0
set ARCH=%~1
set "PATH=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer;%PATH%"
for /f "usebackq delims=" %%i in (`vswhere -latest -products * -property installationPath`) do set VSDIR=%%i
if not defined VSDIR (echo Visual Studio not found & exit /b 1)
set VCARCH=x64
if /i "%ARCH%"=="x86" set VCARCH=x64_x86

set "SDK71=%ProgramFiles(x86)%\Microsoft SDKs\Windows\v7.1A"
set XP=
rem The XP tools may sit in an older VS (e.g. VS 2022 Build Tools) beside the latest one
for /f "usebackq delims=" %%i in (`vswhere -all -products * -property installationPath`) do (
    for /f "delims=" %%v in ('dir /b /ad "%%i\VC\Tools\MSVC\14.16*" 2^>nul') do (set "XPVS=%%i" & set XPVER=%%v)
)
if defined XPVER if exist "%SDK71%\Include\Windows.h" set XP=1

if not defined XP goto modern
rem VS 2022 Build Tools can carry v141 without its vcvars scripts, so the environment is set by hand.
set "MSVC=%XPVS%\VC\Tools\MSVC\%XPVER%"
set "KITS=%ProgramFiles(x86)%\Windows Kits\10"
rem The static UCRT comes from the oldest Windows 10 SDK present (10.0.10240 is the one paired with v141_xp).
set UCRT=
for /f "delims=" %%v in ('dir /b /ad /on "%KITS%\Lib\10.*" 2^>nul') do if not defined UCRT if exist "%KITS%\Lib\%%v\ucrt\%ARCH%\libucrt.lib" set "UCRT=%%v"
if not defined UCRT (echo Windows 10 SDK ^(UCRT^) not found & exit /b 1)
set "SDK71LIB=%SDK71%\Lib"
if /i "%ARCH%"=="x64" set "SDK71LIB=%SDK71%\Lib\x64"
set "PATH=%MSVC%\bin\HostX86\%ARCH%;%MSVC%\bin\HostX86\x86;%SDK71%\Bin;%PATH%"
set "INCLUDE=%MSVC%\include;%KITS%\Include\%UCRT%\ucrt;%SDK71%\Include"
set "LIB=%MSVC%\lib\%ARCH%;%KITS%\Lib\%UCRT%\ucrt\%ARCH%;%SDK71LIB%"
set XPDEF=/D_USING_V110_SDK71_
set SUBSYS=/SUBSYSTEM:CONSOLE,5.01
if /i "%ARCH%"=="x64" set SUBSYS=/SUBSYSTEM:CONSOLE,5.02
echo Toolset: v141_xp %XPVER%, UCRT %UCRT% ^(runs on Windows XP and later^)
goto build

:modern
call "%VSDIR%\VC\Auxiliary\Build\vcvarsall.bat" %VCARCH% >nul || exit /b 1
set XPDEF=
set SUBSYS=/SUBSYSTEM:CONSOLE
echo WARNING: XP toolset not installed - this build needs Windows 7 or later.

:build
set OUT=%~dp0bin\%ARCH%
if not exist "%OUT%" mkdir "%OUT%"
rem 7-Zip inside the exe (RCDATA 701-703, written out by Embedded7z when no other 7-Zip is found):
rem the x86 7-Zip from third_party\7zip-x86, the x64 one the C# tools also use from third_party\7zip. LGPL, see License.txt.
set "Z7=%~dp0..\third_party\7zip"
if /i "%ARCH%"=="x86" set "Z7=%~dp0..\third_party\7zip-x86"
for %%d in ("%Z7%") do set "Z7=%%~fd"
set "Z7=%Z7:\=/%"
rem ICON 1: the PackLoom icon the C# tools use (src\packloom.ico), for Explorer and the window.
for %%d in ("%~dp0..\src\packloom.ico") do set "ICO=%%~fd"
set "ICO=%ICO:\=/%"
rem 705: the license the about window shows.
for %%d in ("%~dp0..\LICENSE") do set "LIC=%%~fd"
set "LIC=%LIC:\=/%"
rem 704: the English texts, the same file the C# tools carry.
for %%d in ("%~dp0..\lang\en.txt") do set "EN=%%~fd"
set "EN=%EN:\=/%"
(echo 1 ICON "%ICO%"& echo 701 RCDATA "%Z7%/7z.exe"& echo 702 RCDATA "%Z7%/7z.dll"& echo 703 RCDATA "%Z7%/License.txt"& echo 704 RCDATA "%EN%"& echo 705 RCDATA "%LIC%"& echo #include "version.rc") > "%OUT%\app.rc"
rc /i "%~dp0src" /fo "%OUT%\app.res" "%OUT%\app.rc" >nul || exit /b 1
rem _WIN32_WINNT=0x0501: a Vista-only API is a compile error (they are loaded at run time instead).
cl /nologo /O2 /MT /EHsc /W4 /utf-8 /std:c++14 /D_CRT_SECURE_NO_WARNINGS /D_WIN32_WINNT=0x0501 /DWINVER=0x0501 %XPDEF% ^
   "%~dp0src\engine.cpp" "%~dp0src\app.cpp" "%OUT%\app.res" /Fo"%OUT%\\" /Fe"%OUT%\drvsetupxp.exe" ^
   /link %SUBSYS% /MANIFEST:EMBED /MANIFESTUAC:"level='asInvoker' uiAccess='false'" /OPT:REF /OPT:ICF || exit /b 1
del "%OUT%\*.obj" "%OUT%\app.rc" "%OUT%\app.res" 2>nul
echo Built %OUT%\drvsetupxp.exe
exit /b 0
