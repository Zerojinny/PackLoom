# drvsetupxp

The install part of drvinst (drvsetup.exe / `drvinst list|install`) in C++, so it runs on Windows XP through 11.
Pack building, merging, device lists and indexing stay in the C# tools.

- No arguments: an install window. Source box, preview list with checkboxes, log, install button.
  The source comes from the ini or the first argument.
- `drvsetupxp list <source>` prints the same lines as `drvinst list`. Compare the two to check the port.
- `drvsetupxp install [/reboot:N] <source>`, `scan`, `selftest`.
- Settings: `drvsetup.ini` or `drvinst.ini` beside the exe. Keys: `Source`, `ExtractFolder`, `DeleteExtracted`, `AutoInstall`, `RebootAfter`, `RebootSilent`, `Language` (`auto`, `ko`, `en`, or a `lang\<code>.txt` beside the exe).
  Window options: `/auto`, `/reboot:N`, `/rebootsilent`. The ini is only read, never written.

## Same as the C# version

- INF parsing, decoration choice, SDIO-style score, catalog OSAttr check, and the install decision are ported line for line.
  On this PC `list` gives identical output for a 16-pack folder (via `.drvidx`), packs without an index (via 7-Zip),
  `C:\Windows\INF` and the driver store.
- Packs are read from a fresh `indexes\<pack>.drvidx` (size match), from the C# tools' index cache, or through `7z.exe`.

## Differences

- Install: on Vista+, `DiInstallDriver`, the same as `pnputil /add-driver /install`. On XP, `SetupCopyOEMInf` and then
  `UpdateDriverForPlugAndPlayDevices` for each hardware ID the INF was chosen for.
- Failure details come from `setupapi.dev.log` on Vista+ only. XP's `setupapi.log` is not read.
- SDIO `indexes\*.bin` are not read. Index those packs with driverpack_creator (도구 ▾ → 색인 만들기...) or `drvinst index`, or let 7-Zip read them.
- 7-Zip is built in, as in the C# tools: x86 7-Zip 26.06 (`third_party\7zip-x86`) in the x86 build, and the C# tools'
  x64 7-Zip (`third_party\7zip`) in the x64 build. Both run on XP. 7-Zip is searched in this order: `7z.exe` beside the exe,
  an installed 7-Zip, PATH, then the built-in one. The built-in one is written to a new `%TEMP%\drvinst_7z_*` folder
  when it is first needed and deleted at exit. A folder left by a killed run (no open `inuse` file) is deleted by the next run.
- A 32-bit build on 64-bit Windows can preview but not install (Windows refuses it). Use the x64 build there.

## Build

`build.cmd` builds `bin\x86` and `bin\x64` with a static CRT. To get an exe that runs on XP, install the Visual Studio
component "C++ Windows XP Support for VS 2017 (v141) tools", which provides MSVC 14.16 and the Windows 7.1A SDK.
VS 2026 no longer offers it. Install the free VS 2022 Build Tools beside it:

    vs_BuildTools.exe --add Microsoft.VisualStudio.Component.VC.v141.x86.x64 --add Microsoft.VisualStudio.Component.WinXP

`build.cmd` finds MSVC 14.16 in any installed Visual Studio and sets the paths itself, because that install may have
no vcvars scripts. The static UCRT comes from the oldest Windows 10 SDK present.
Without it, `build.cmd` uses the default toolset and warns. That exe needs Windows 7, because the newer C runtime
imports `FlsAlloc` and `InitializeCriticalSectionEx`.
The code itself only calls XP APIs (`_WIN32_WINNT=0x0501`). Vista+ functions such as `DiInstallDriver` are loaded at run time.
