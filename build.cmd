@echo off
setlocal
cd /d "%~dp0"
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set REFS=/reference:System.dll /reference:System.Core.dll /reference:System.Management.dll ^
  /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll
rem 7-Zip (x64, LGPL, see third_party\7zip\License.txt) inside the exe, so .7z/.wim work on PCs without 7-Zip.
set SEVENZIP=/resource:third_party\7zip\7z.exe,7z.exe /resource:third_party\7zip\7z.dll,7z.dll ^
  /resource:third_party\7zip\License.txt,License.txt
rem wimlib (x64, LGPL or GPL 3, see third_party\wimlib\COPYING.txt) for the SDIO base.
set WIMLIB=/resource:third_party\wimlib\libwim-15.dll,libwim-15.dll
rem PackLoom icon (tools\make-icon.ps1 draws it): the exe's icon, and a resource the windows load for their title bars.
set ICON=/win32icon:src\packloom.ico
set WINICON=%ICON% /resource:src\packloom.ico,packloom.ico
rem The license the windows show (Dark.About), with 7-Zip's License.txt above.
set WINICON=%WINICON% /resource:LICENSE,LICENSE
rem English texts of the windows (src\Lang.cs); Korean is in the code itself.
set LANGRES=/resource:lang\en.txt,en.txt
if not exist bin\dev mkdir bin\dev

rem For development (selftest, list): in bin\dev, apart from the programs to hand out.
"%CSC%" /nologo /codepage:65001 /target:exe /platform:x64 /out:bin\dev\drvinst.exe %ICON% %REFS% %SEVENZIP% %WIMLIB% %LANGRES% ^
  src\Lang.cs src\Version.cs src\DriverService.cs src\SignaturePrompt.cs src\CatalogCheck.cs src\DriverPack.cs src\MyPacks.cs src\WimBase.cs src\Program.cs
if errorlevel 1 (echo BUILD FAILED: drvinst.exe & exit /b 1)

"%CSC%" /nologo /codepage:65001 /target:winexe /platform:x64 /out:bin\driverpack_creator.exe %WINICON% %REFS% %SEVENZIP% %WIMLIB% %LANGRES% src\Lang.cs src\Version.cs ^
  /resource:third_party\wimlib\COPYING.txt,wimlib.txt /resource:third_party\wimlib\COPYING.LGPL.txt,wimlib_LGPL.txt ^
  /resource:third_party\wimlib\COPYING.libdivsufsort-lite.txt,wimlib_libdivsufsort-lite.txt ^
  /reference:System.Windows.Forms.dll /reference:System.Drawing.dll ^
  src\DriverService.cs src\SignaturePrompt.cs src\CatalogCheck.cs src\DriverPack.cs src\MyPacks.cs src\WimBase.cs src\MainForm.cs src\SetupView.cs src\SetupSpecs.cs src\PackForm.cs src\PackWorkspace.cs src\ListsForm.cs src\MadePack.cs src\BaseForm.cs src\Theme.cs src\Workbench.cs
if errorlevel 1 (echo BUILD FAILED: driverpack_creator.exe & exit /b 1)

rem drvsetup.exe: the same install window without the tools menu (MainForm also holds GuiProgram.Main).
"%CSC%" /nologo /codepage:65001 /target:winexe /platform:x64 /main:DrvInstaller.SetupProgram /win32manifest:src\drvsetup.manifest /out:bin\drvsetup.exe %WINICON% %REFS% %SEVENZIP% %LANGRES% src\Lang.cs src\Version.cs ^
  /reference:System.Windows.Forms.dll /reference:System.Drawing.dll ^
  src\DriverService.cs src\SignaturePrompt.cs src\CatalogCheck.cs src\DriverPack.cs src\MyPacks.cs src\WimBase.cs src\MainForm.cs src\SetupView.cs src\SetupSpecs.cs src\PackForm.cs src\PackWorkspace.cs src\ListsForm.cs src\MadePack.cs src\BaseForm.cs src\Theme.cs src\Workbench.cs src\SetupProgram.cs
if errorlevel 1 (echo BUILD FAILED: drvsetup.exe & exit /b 1)

"%CSC%" /nologo /codepage:65001 /target:exe /platform:anycpu /out:bin\drvcollect.exe %ICON% %REFS% %LANGRES% ^
  src\Lang.cs src\Version.cs src\DriverService.cs src\SignaturePrompt.cs src\CatalogCheck.cs src\DriverPack.cs src\MyPacks.cs src\WimBase.cs src\Collect.cs
if errorlevel 1 (echo BUILD FAILED: drvcollect.exe & exit /b 1)

rem Server GC for the three that read packs (see src\app.config); drvcollect only scans this PC.
for %%e in (dev\drvinst driverpack_creator drvsetup) do copy /y src\app.config bin\%%e.exe.config >nul

echo BUILD OK: bin\driverpack_creator.exe, bin\drvsetup.exe, bin\drvcollect.exe, bin\dev\drvinst.exe (+ .exe.config)
