@echo off
setlocal
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist bin mkdir bin
"%CSC%" /nologo /target:exe /platform:x64 /out:bin\drvinst.exe ^
  /reference:System.dll /reference:System.Core.dll /reference:System.Management.dll ^
  /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll ^
  src\DriverService.cs src\Program.cs
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
echo BUILD OK: bin\drvinst.exe
