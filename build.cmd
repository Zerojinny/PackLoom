@echo off
setlocal
cd /d "%~dp0"
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set REFS=/reference:System.dll /reference:System.Core.dll /reference:System.Management.dll ^
  /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll
if not exist bin mkdir bin

"%CSC%" /nologo /codepage:65001 /target:exe /platform:x64 /out:bin\drvinst.exe %REFS% ^
  src\DriverService.cs src\DriverPack.cs src\Program.cs
if errorlevel 1 (echo BUILD FAILED: drvinst.exe & exit /b 1)

"%CSC%" /nologo /codepage:65001 /target:winexe /platform:x64 /out:bin\drvinst-gui.exe %REFS% ^
  /reference:System.Windows.Forms.dll /reference:System.Drawing.dll ^
  src\DriverService.cs src\DriverPack.cs src\MainForm.cs src\PackForm.cs src\ListsForm.cs src\Theme.cs
if errorlevel 1 (echo BUILD FAILED: drvinst-gui.exe & exit /b 1)

"%CSC%" /nologo /codepage:65001 /target:exe /platform:anycpu /out:bin\drvcollect.exe %REFS% ^
  src\DriverService.cs src\DriverPack.cs src\Collect.cs
if errorlevel 1 (echo BUILD FAILED: drvcollect.exe & exit /b 1)

echo BUILD OK: bin\drvinst.exe, bin\drvinst-gui.exe, bin\drvcollect.exe
