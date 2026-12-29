# PackLoom — a tool to make and manage your own driver packs

[한국어](README.md) · **English** · User manual: [한국어](manual.ko.md) · [English](manual.en.md) · Walkthrough: [make your own driver packs from SDIO](guide.en.md)

PackLoom is the name of this project. The executable names (drvinst.exe, driverpack_creator.exe, drvsetup.exe, drvcollect.exe) stay as they are.

A tool that picks only the drivers you need from existing driver packs (SDIO packs, driver folders, .zip/.7z/.wim) to make and manage your own driver packs.
- **Pick**: check drivers by hand while browsing them by device class, or pick the right drivers for each PC from device lists (.drvlist) collected on each PC.
- **Make**: make .7z/.zip/.wim packs from the picked INFs, optionally split by device class or by source pack. Each pack carries a record of how it was made (drvpack.txt).
- **Continue**: open a pack you made, compare its versions with a new source, add drivers, and make it again under the same name.
- **Install**: from a pack or folder you made, install only the drivers that fit this PC's hardware (GUI, the install-only drvsetup.exe, CLI).

The source is open, and the tool does nothing an antivirus would find suspicious (no hidden downloads, no bundled installs).

## Stack
- **C# / .NET Framework 4.8** — built with the `csc.exe` that comes with Windows (no SDK, NuGet or internet needed).
  Every Windows 10/11 already has the runtime, so **a single exe, no runtime to ship**.
- The core logic lives in `DriverService` → the CLI (`Program.cs`) and the WinForms GUI (`MainForm.cs`) use the same engine.

## Build
```
build.cmd
```
→ makes the programs to ship, `bin\driverpack_creator.exe` (GUI), `bin\drvsetup.exe` (install-only GUI), `bin\drvcollect.exe` (device list collector), and the development tool `bin\dev\drvinst.exe` (CLI). The XP build `drvsetupxp.exe` comes from `native\build.cmd`. In PowerShell, use `cmd /c .\build.cmd`.
The version number lives in two places, `src\Version.cs` (the C# programs) and `native\src\version.h` (drvsetupxp); change both together.
(`cmd //c build.cmd` in Git Bash does not work.)

## GUI (`driverpack_creator.exe`)
- Use **Source ▾** to load a folder or pack. **Pack ▾** opens existing packs and merges packs or folders. **Tools ▾** includes SDIO base, indexing and the update check. **Source ▾ → Get SDIO driver packs (web)** opens SDIO's download page. The **Install** button or `/install` opens the install window.
- Settings are kept separately in `driverpack_creator.ini` next to the exe (same keys as drvinst.ini; not shared with drvinst.exe or drvsetup.exe). Where this document says drvinst.ini, read driverpack_creator.ini for this GUI and drvsetup.ini for drvsetup.exe (or drvinst.ini if there is no drvsetup.ini but there is a drvinst.ini).
- **Install-only `drvsetup.exe`** starts in **Manage mode**. Filter with the status cards or search, then compare current and selected versions. **Simple mode** emphasizes the selection count and the install button. Both views share the same selection.
  Take only this to a PC you just want to install on (7-Zip is built in, so there is nothing else to install; settings are in drvsetup.ini next to it, or drvinst.ini if there is none). The source can also be given as an argument.
  Each time it scans devices (at start and after installing) it **finds drivers automatically** in the source (the argument, else the last source, else the `drivers` folder next to the exe) and shows the devices to install already checked (you click Install yourself). With no source, the status line tells you to choose one in Settings.
  `/auto` installs without asking, then always leaves a log file (`logs\`) and an exit code and closes, whether it succeeded or failed. `AutoInstall=1` in the ini installs automatically but keeps the window open (drvsetupxp.exe does the same; manual chapter 5).
  It asks for administrator rights at start (UAC, `src\drvsetup.manifest`). An administrator window does not accept drag and drop from a normal Explorer (a Windows limit),
  and network drive letters (Z: etc.) mapped by a normal account may not show; use a \\server\share path then.
- Install window layout (the install window of driverpack_creator.exe): at the top **Source ▾** (Folder... / Pack file...), **Extract to ▾** (Choose folder, Use the default folder, Delete after install) and **Search** (device name, hardware ID);
  on the left the devices to show (Needs a driver / Problem devices / No driver / All devices / by device class, with counts; red when there are problem devices) and **Rescan devices**;
  in the middle the device list (devices under device class rows as in Device Manager; checking a class row checks the whole class except disks; no class rows when one class is chosen); on the right the chosen device (current driver, picked driver, **Reason**, hardware IDs); at the bottom the status, **Log ▸**, Extract all, **Find drivers** and Install.
- By default the device list shows only **Needs a driver** (devices Find drivers recommends installing + problem devices + checked devices).
  Choosing **All devices** or a device class on the left shows those devices. In the install window problem devices are red, recommended installs blue, and devices with no matching driver in the source or disabled devices gray.
  Choose a device and press Ctrl+C to copy its name and all hardware/compatible IDs (to compare with INFs). Hovering a row shows the reason for the decision.
  drvsetup.exe has **Current version** and **Selected version** columns instead of the second line under the device name (INF · current → new version); hovering shows that INF and version and a short reason (e.g. "Install: a better match than the current driver") (MainForm.ShortReason).
- Driver source: choose it with **Folder...** or **Pack file...** in **Source ▾** (**Settings** in drvsetup.exe), or drag a folder or pack file onto the window. It can also be given as an argument.
  A folder is used together with all INFs and **all .zip/.7z/.wim packs** in it (subfolders included) (e.g. SDIO's `drivers` folder).
- **Find drivers** (formerly Preview): without installing, shows the INF picked for each device and the decision (install / keep), and checks the devices recommended for install (folder/.zip/.7z/.wim).
- **Checkboxes**: only the drivers of checked devices are installed. Unchecking leaves a device out; checking a keep-recommended device in **All devices** installs its driver too.
  A device with no picked driver cannot be checked. Checked devices always stay in **Needs a driver** (so nothing is installed out of sight).
- **Extract to ▾** (**Settings** in drvsetup.exe): the folder where drivers from packs (.zip/.7z/.wim) are extracted to install them. Empty means `C:\drivers`. Each extraction makes a `<device names>_<date_time>` folder in it (names up to 40 characters, the rest as `+N`; Extract all uses the pack name).
  By default the folders are **kept** after installing (to reuse or check). Checking **Delete after install** deletes them. When installing ends, the result is shown on the status line (no message box). Kept folders are written to driverpack_creator's log.
  A missing folder is created, and the values are saved in the ini as `ExtractFolder` and `DeleteExtracted` (0/1) (the CLI `drvinst install` uses them too).
- **Install**: installs only the checked devices from the source drivers were last found in (if you changed the source, find drivers again first). Afterwards it rescans devices.
  With "Extract all" checked, it adds everything regardless of the checks, like `/all` in the CLI.
- Without administrator rights only scanning and finding drivers work, and the Install button is off. "Restart as administrator" starts it again with the source path.
- Automatic screen check: `powershell -ExecutionPolicy Bypass -File tools\gui-smoke.ps1 -Source <pack> -Shot out.png`
  (clicks one button and captures the window. `-Button "장치 다시 검색"`, `-Wait 15` for a .7z preview. Keep the file in UTF-8 with BOM.)

## Usage (CLI, for development)
`bin\dev\drvinst.exe` is a development tool for self-tests and comparing results. It is not shipped to users and is not in the manual ([manual.en.md](manual.en.md)).
For unattended installs use `drvsetup.exe /auto`; to collect device lists use `drvcollect.exe`. Settings are read from drvinst.ini next to it, or drvsetup.ini if there is none.
```
drvinst scan [/problem]                        List the current PnP devices and hardware IDs (/problem = no driver or errors only). Read-only.
drvinst list <folder|.zip|.7z|.wim[:N]>                 Show the INF picked per device and why install(+)/keep(-) (installs nothing). No admin needed.
drvinst install [/all] <folder|.zip|.7z|.wim[:N]>       Install the one best INF per device, only when it beats the current one. Admin needed.
drvinst index <folder|.zip|.7z|.wim> [<outdir>]         Save an INF index (.drvidx) per pack, remaking only stale ones. Default <source>\indexes.
drvinst inventory <source> [/csv <file>]       List every driver in the source by device class.
drvinst mergepacks <out file> <pack|folder> ...    Merge driver packs and folders (.7z/.zip/.wim).
drvinst collect [<file|folder>]                Save this PC's device list.
drvinst selftest                               Self-check of the INF matcher (section decorations included) + per-device pick + preview + zip/wim selective extract (no admin or hardware needed). 0 = pass.
```
Exit codes: 0 success (including nothing to do because no driver fits), 2 error, otherwise pnputil's exit code (3010 = restart needed).
`install` (the default) picks **the one best INF per device** and installs only those better than the current driver,
one at a time with `pnputil /add-driver "<x.inf>" /install`. From an archive it extracts only the folders of the picked INFs to a temp folder and deletes them afterwards.
`/reboot:N` (`install`) restarts N seconds after installing, and `/index:<folder>` (`list`, `install`) also looks for indexes kept elsewhere. Run without arguments, it installs `Source` when the ini has `AutoInstall=1`.
`/all` picks nothing: it extracts everything and calls `pnputil /add-driver "<folder>\*.inf" /subdirs /install` (Windows does the matching).

**Best INF per device** (follows SDIO's default behavior, based on `matcher.cpp`/`enum.cpp`/`manager.cpp`):
- Score (lower is better) = (signature + FeatureScore) << 16 + ID score.
  - Signature: 0 if `[Version]` has a `CatalogFile` for this architecture (`CatalogFile`, `.NT`, `.NTamd64`), else 0x8000 (`.nt` install section) / 0xC000.
  - FeatureScore: the value of the install section (`<section>.nt` if present), else 0xFF.
  - ID score: device HWID↔INF HWID 0x0000+i, ↔INF compatible ID 0x1000+i+0x100·p, device compatible ID↔INF HWID 0x2000+j, ↔INF compatible ID 0x3000+j+0x100·p.
- Order of choice: **the `.cat` is signed for this Windows** (`2:10.0` in OSAttr) → score → date → version.
  The `.cat` is the file the INF's `CatalogFile` names (amd64: `.NTamd64` → `.NTx86` → `.NT` → plain), read together with the INF during the preview.
- Whether to install:
  - Disks (devices with `GenDisk` in their IDs) → never installed automatically, even as problem devices. Disks run on Windows' disk.inf, and the disk INFs in packs are filter drivers (SDIO's cruwblocker.inf is a write-blocking filter that fits every disk). Checking one by hand in the install window installs it. Picking for PC lists works the same way (only shows candidates). Extract all (`/all`) does not filter.
  - Storage controllers that work (classes SCSIAdapter and HDC) → never switched automatically. Packs hold drivers that fit many makers' controllers (SDIO's Enmotus envirtahci.inf fits every Intel SATA AHCI controller). One without a driver gets it installed. Picking for PC lists does not apply this.
  - No driver, problem devices (except code 22 "disabled"), the basic display (`PCI\CC_0300`) → install.
  - Working devices → install only when the **score is lower** than the current driver's and the `.cat` is for this Windows. **A driver that is only newer by date is not installed** ("Newer" is off in SDIO's defaults).
- The current driver's score comes from the registry (`Enum\<device>` → MatchingDeviceId and InfPath in `Control\Class\<Driver>`),
  scoring `%windir%\INF\<InfPath>` the same way. If the INF cannot be read, it is estimated from the ID position alone (assuming signed, FeatureScore 0xFF).
- The reason ends with `[matched <matching device ID>; current <current driver's MatchingDeviceId>]` and the scores (hex).
- SDIO's pack-specific folder rules (`intel_2nd\`, `_nb\`, `matchver\`, `matchmarker\` etc.) and the hardware blacklist are not followed.
- `list` shows the pick per device (+ install / - keep) and the reason. Reading the registry needs no administrator rights.

**Folder source**: besides the INFs in the folder, every `.zip`/`.7z`/`.wim` pack in the folder (subfolders included) is a candidate (image 1 of a WIM).
INFs inside packs show as `DP_Chipset.7z|AMD/x.inf` (`|` cannot appear in Windows file names, so it is the separator).
When installing, only the folders of the picked INFs are extracted per pack; with `/all` each pack is extracted whole. Unreadable packs are skipped with a notice.
Installing the picked drivers extracts packs one after another in the background and installs from each pack as soon as it is ready (one install at a time). If the source is not a fixed disk (network, USB stick, CD), everything is extracted before installing. A pack that failed to extract is extracted once more when its turn comes. `/all` extracts and installs pack by pack as before.
**Using SDIO indexes**: when there is `indexes\<pack name>.bin` next to the `.7z` pack (or `indexes\` in a parent folder, SDIO's usual layout),
INF data (models, HWIDs, section decorations, FeatureScore, CatalogFile, `.cat` OSAttr, DriverVer) is read from SDIO's index without opening the pack.
- Format: `"SDW"` + version (0x205/0x204) + an LZMA (extracted with 7-Zip) or uncompressed body. Arrays of structs (inffile 132B, manufacturer 16B, model 24B, HWID 12B, string pool).
  If the version differs or the structure does not fit, the index is dropped and the pack is read directly.
- SDIO's indexes keep INFs SDIO could not parse as empty entries (e.g. 237 of 289 in DP_Sound_Intel, mostly UTF-16 INFs).
  Only those INFs are extracted from the pack (`7z x @list`) and read directly, so the result is the same as reading the pack itself.
- Preview of all 109 SDIO packs: 534 s → 102 s.
- Indexes and packs are matched by name only (as in SDIO). If you replace a pack under the same name, delete or update the index.
- Where to look is changed in the GUI under **Tools ▾ → SDIO index location...**: automatic (`indexes\` in the pack folder → `indexes\` in parent folders, default) /
  only `indexes\` in the pack's folder / a chosen folder / off. Saved in `drvinst.ini` next to the exe (`SdioIndex=Auto|Same|Folder|Off`, `SdioIndexFolder=`) (the GUI uses driverpack_creator.ini).

**Own indexes (`.drvidx`)**: `drvinst index <folder|pack> [<save folder>]` or **Tools ▾ → Create indexes...** in the GUI.
Makes `<save folder>\<pack name>.drvidx` (gzip, tab-separated text) per pack. The default save folder is `<source>\indexes`. When the source has another pack of the same name, the later ones get `<folder holding the pack>_<pack name>.drvidx`, and every program looks for both names (`SameNameIndex`).
- An existing index is kept when the pack's size is unchanged (the modified time is ignored, so indexes still work after copying to another PC); only missing, stale or broken ones are remade.
- When remaking, an SDIO index (`.bin`) is used as the base if present, and only the INFs SDIO could not parse are read from the pack. Without one, all INFs in the pack are read.
- Preview and install use own index → SDIO index → pack, in that order. Indexes are looked for in `pack folder\indexes` and in `indexes\` of the folders above it;
  if kept elsewhere, tell the CLI with `/index:<folder>` (the GUI remembers the folder it made indexes in). INFs outside packs are not indexed (reading them directly is fast).
- Within an index folder, `<folder holding the pack>_<pack name>.drvidx` is tried first, so the index of another pack with the same name and size is not read.
- If you replace a pack with a different one of the same size, delete its index to have it read again.

**Continuing from a made pack** (driver pack window **Pack ▾ → Open a made pack...**, src\MyPacks.cs, src\MadePack.cs): each .7z/.zip/.wim pack made gets a separate `drvpack.txt`
(date made, source, and per INF the source path, path in the pack, DriverVer, device class and device), so only that file can be pulled out quickly, even from a solid 7z.
Opening a pack ticks the same drivers in the source now open and shows the version in the pack beside the one it would get now. With no source open it reads the record's source, else the last one.
INFs picked by hand are compared with `CheckPack`: for each hardware ID (per architecture) of the pack's INFs it finds the newest INF in the source, using only those that support both the old one's minimum Windows (model section decoration)
and its catalog signature OS. If there is a new version it uses that (or those), else the same version (found by ID even if the path changed), and if neither, "Not in source".
Packs picked with PC device lists also carry those lists (`drvpack.pcs\pcN.drvlist`) and the mode (`pclists=`, `pickmode=`, a `pc` mark at the end of INF lines), so the `pc` INFs are picked again from the source with those lists.
The table's "In the pack" version is what the same lists pick inside the pack (`FindInPack`).
A pack without a record opens as if all its INFs were picked by hand (`ManifestOf`; the pack is not changed). Original packs inside the source folder are refused.
The pack is made as `<name>.building-<process ID>-<random>.<ext>` and then swapped in. The existing pack is moved to `<name>.<ext>.replacing-<process ID>-<random>` meanwhile and restored if something fails. What a killed run leaves is deleted the next time the same pack is made.
A driver folder from a folder source goes in whole, `.bin` (firmware) and archives included (`CopyDirs`). Only SDIO's packs and their indexes (`.7z`, `.bin` and so on named `DP_name_number`) and `.drvidx` files are left out. When an INF lies at the top of the source, other archives count as packs of their own and are left out, with their number in the log.
Split packs carry `split=` (1 device class, 2 source pack) and `set=` (the name's prefix) in the record; for older records without them, `GuessSplit` works it out from the file name
`<set>_<key>` and the INFs' source packs (or Class). `SetOf` (same folder, set, split and extension) is one set, and opening one of its packs opens the whole set.
The source is not compared, because a skipped pack keeps the path the source had before it moved. It asks whether to delete old packs that were not rewritten (`DeleteStale`).
A pack whose record would be the same is skipped: made from the same versioned SDIO packs (`DP_..._26111`) with the same INFs. INFs are compared by their path in the pack and DriverVer, not by their path in the source, their order, the date, or the class and device names (written in the language of that time). So a moved source, SDIO's `drivers` folder in place of the SDIO base (WIM) or the other way round, or another language still skips (`SameAsMade`).
The **Packs to make** view uses the same comparison (`WouldSkip`) to show beforehand which packs are made and which are skipped.

**Create driver pack** (the first window of driverpack_creator.exe): lists every INF in a folder or pack file and makes a new pack from only the checked drivers.
- The list **folds by device class** like Device Manager (e.g. ▶ System devices → AMD PCI). All classes start folded;
  clicking a class row (or Enter, →/←) unfolds or folds it. The **Expand all / Collapse all** button above switches between the two.
  A class row's checkbox checks or clears that class (what the current filters show) at once, and shows ■ when only some are checked.
  **Ctrl+Shift+click** checks everything from the last clicked row to this one (or clears it if all are checked). A folded class row in the range adds its whole class.
  Each row shows the device name of the INF's model (resolved through `[Strings]`); with several models it reads like "AMD PCI and 2 more", and without a model (library-style INF) it shows the INF file name and sits at the end of its class.
  Class order: classes with device lists → classes registered on this PC (Device Manager) → by name. "(none)" and unregistered library INF classes come last.
- Columns: device, INF, version, picked by (PC match / Manual). Choosing a row shows the provider (`Provider`, resolved through `[Strings]`), date, OS, architecture and path in the pack on the right.
  Device classes are grouped by `ClassGuid` like Device Manager and shown with this PC's class description. Without a GUID, the GUID is looked up from the `Class` name,
  and classes this PC does not know keep the `Class` name.
  - OS: the `.cat`'s OSAttr (signed Windows: XP, 7, 10/11 …). Without a `.cat`, the model section decoration's minimum version (`10/11+`), else "unspecified".
  - Architecture: the decorations of the model sections present (`NTamd64` → amd64, none or `NT` → x86).
- Choose a device class on the left, and filter by OS, architecture and provider with **+ Filter** above the table. Values checked within one list mean "any of", and lists combine as "all of"
  (e.g. OS 10/11 + architecture x64 → only drivers that fit both). The number next to each value counts with the other lists' filters applied.
  The checkbox in the table's header checks only the drivers shown, all at once, and "Clear filters" shows everything again.
  Checks stay when filters change, so picks from several filters add up (the status line shows the number of hidden checks). Making a pack includes everything checked.
- The last source (folder/pack) is remembered as `LastSource` in `drvinst.ini` and filled in next time. The browse dialog also opens there.
- **A driver pack for several PCs**: collect only the device lists on each PC, then check those devices' drivers in a big source (SDIO etc.).
  1. On each PC, `drvinst collect [<file|folder>]` (default: `<computer name>.drvlist` in the current folder) or GUI **Lists ▾ → Save this PC's list...**.
     It holds the hardware and compatible IDs of devices using OEM drivers (`oem*.inf`) and of devices without a driver (except disabled ones), the current driver and the Windows version.
     Driver files are not collected (just the list, a few KB).
     To give it to someone else use **Lists ▾ → Save this PC's list for sharing...** (for a saved list, **Save for sharing** in Manage PC lists): `ForSharing` replaces the PC name with a random `PC-XXXXXX`
     and drops device instance paths (serial numbers), Bluetooth addresses and names people gave devices (Bluetooth, sound devices, phones, printers). The drivers picked are the same.
  2. In Create driver pack, load the source list and add ticks with **Add drivers ▾ → From a PC list folder...** (the `.drvlist` files in that folder, not subfolders) or **From PC list files...**. For this PC, click **For this PC**; no list has to be saved. Each PC is matched with its own Windows version and architecture.
     - Best one per device: the best by the same SDIO order as installing (signed for this Windows → score → date → version).
     - Installed version (or the best): the same version as installed on that PC if the source has it, else the best.
     - All matches: every INF that fits the device (several versions).
     - Changing how to pick afterwards picks again at once for the same PCs (`ChangeMode`). Ticks you set or cleared by hand and candidates you chose stay. After **Keep only what this PC needs** it does not pick again.
  3. Checks add to the existing ones, and the list stays folded (a class with checks shows a filled checkbox in its title).
     After picking, the middle switches to the **PC devices** view: for each device of the picked PCs (once per Windows and hardware ID) the picked INF, the number of candidates and the number of PCs that have it.
     Choosing a device lists its candidate INFs on the right in rank order (signature → ID rank → date → version), with the **Reason** (matched ID, rank, catalog signature, target Windows) under them.
     Clicking another candidate changes to that INF (the old INF is unchecked unless another device uses it).
     Each pick adds devices; **Selection ▾ → Clear the PC devices view (ticks stay)** empties them and turns hiding off (checks stay).
     In the **All INFs** view, **Hide classes the PCs lack** hides drivers of classes none of those PCs has. Classes of checked drivers are never hidden, and a PC's "Other devices" (devices of unknown class) do not count as a class it has
     (because for APOs, keyboard filters, touchpads and the like the device's and the INF's class can differ). The log shows "found M of N devices" per PC and the names of devices not found.
  With this PC (32 devices), 29 devices were found among all 51,523 INFs in SDIO (27 best INFs, 205 in all, each under a second). The 3 not found were virtual devices.
  SDIO is not required: the source can be an INF folder, .zip/.7z/.wim, or a folder of packs (31 of 32 with the driver store folder).

Screen language (src\Lang.cs, `T` in engine.cpp for native): the Korean text in the code is the key, wrapped as `T("설치")`. The translation is `lang\en.txt`, built into the exe; `lang\<code>.txt` next to the exe takes precedence.
When adding or changing text, update `lang\en.txt` too and check for missing entries with `tools\lang-check.ps1`. Self-tests that compare Korean text use the original through `Lang.Korean()`.

Every window (main, Create driver pack, saved device lists, index dialogs) uses the dark theme (UI draft B, src\Theme.cs). Message and confirm boxes, the folder picker (Explorer-style dialog), filter lists, context menus and tooltips are dark too.
Create driver pack, the install window and Manage PC lists use the inspector layout (top bar, list on the left, content in the middle, selection on the right, action bar at the bottom), and dialog buttons are in the bottom bar too. Create driver pack:
- Top: **Source ▾ · Pack ▾ · Add drivers ▾ · Selection ▾ · Lists ▾**, with **Tools ▾ · Install** and the theme button on the right.
- Below it: four cards (**All INFs / Selected INF / Target PCs / Unmatched**; clicking one goes to that list). With a made pack open they become **Original INFs / Added / Version changed / To remove**, and clicking one of the last three shows its INFs. **Summary** hides or shows the cards, **Details** the right panel.
- Middle: the **All INFs / Selected INF / PC devices** (**In the pack** with a made pack open) **/ Packs to make** views, **Search** (device name, INF path, provider, hardware ID), and **+ Filter** above the table (OS, architecture, provider).
- Left: the device classes (found/devices in the PC devices view, checked/INFs in the All INFs view; red when devices were not found) and hiding.
- Right: the chosen INF (what, why, path in the pack, Open folder, View INF).
- Bottom: the status and PC summary, **Log ▸**, the format, and **Pack settings** (**Create pack** in the Packs to make view).

**Driver lists** (.drvsel, INF lists in the driver pack window): keep the checked INFs as a list to check them again later.
- Use **Add drivers ▾** to add PC lists (.drvlist) or INF lists (.drvsel). Use **Selection ▾** to change how drivers are picked or narrow the selection. Use **Lists ▾** to save lists or replace the current ticks.
- Click a card at the top (**All INFs**, **Selected INF**, **Target PCs**, **Unmatched**) to show that list in the middle. The **Summary** button hides or shows the cards. Open **Pack settings** to choose the format, compression, split and destination. **Estimate size** shows the unpacked size. **Check for changed files** reports drivers changed after signing, which `/auto` will not install (it can be turned off). Review each file in **Packs to make** before clicking **Create pack**.
- **Lists ▾ → Save as an INF list...**: asks for a name and saves to `bin\selections\<name>.drvsel` (asks before replacing one with the same name). It appears by name under **Lists ▾ → Open INF list (replaces the ticks) ▸**
  and **Add drivers ▾ → Add INF list ▸** (keeps the ticks); rename or delete it in **Open the save folder**.
- Share with **Lists ▾ → Export to a file...** and add with **Add drivers ▾ → Add INF list file...**.
  Exported files use the **sharing format** (`SaveSharedSelection`): per INF the same data as an index (version, signed OS, models and hardware IDs), gzipped, without the source path. About 800 KB for 1,178 INFs.
- INFs missing from the current source are replaced with the closest match (`FitList`): per hardware ID, the newest INF that runs on the same architecture and Windows (an older one if that is all there is).
  Without IDs (lists holding only paths, library INFs) it looks for the same path whose pack name differs only by date (`_26104`). The counts go to the status line and the replaced INFs to the log.
- **Keep only what this PC needs / Keep only what PC lists need...**: picks, among the checked INFs only, those that fit the devices of those PCs (with the pick mode above) and unchecks the rest.
  For using only what your PC needs from a list you received. INFs whose catalog signature does not fit that PC's Windows are left out, with the count on the status line and the names in the log (picking in PC devices does not leave them out).
  If nothing fits, the checks stay as they were. The kept INFs are recorded in the pack as picked by hand, and no PC lists are stored.
- Opening a list replaces the current checks with its INFs (asking first if there are checks). If the source the list was made from differs from the current one and is on this PC,
  you choose between **Select similar drivers** (reads IDs from that source to match) and **Load its source**.
- The same source at a different path (a copied or moved folder, another drive): when opening, if the list's INFs are in the loaded source they are checked without asking.
  Even if some are missing, it does not ask when the source the list was made from lacks those packs too (packs changed by an SDIO update) (`FitsHere`).
  If nothing is loaded yet, it compares with `SameSource` (folder: hash of the relative paths and sizes of packs, INFs and catalogs; pack file: name and size).
  Merging also treats the same source as one with `SameSource`. If pack names change, as with another SDIO release, it is a different source.
  A one-folder difference (`F:\SDIO\drivers` vs `F:\SDIO`: `DP_X.7z|a/x.inf` vs `drivers/DP_X.7z|a/x.inf`) is matched by `Rebase`,
  which finds the prefix to add or drop from the paths themselves: when opening lists and made packs (when it matches more than as-is).
- Saved list format: UTF-8 text. First line `# drvinst driver selection 1`, second line `source=<source>`, then one INF path per line (as shown in the list; for a folder of packs, `pack.7z|folder/x.inf`).

**drvcollect.exe** (collector only, deployed to many PCs such as shared school PCs and run unattended): makes the device list above, uploads it to FTP or a shared folder, and exits.
```
drvcollect ftp://server/drvlists/ /user:<account> /password:<password>
drvcollect \\server\share\drvlists
drvcollect            (uses drvcollect.ini)
```
- `drvcollect.ini` (next to the exe, shipped with it): `Target=ftp://server/drvlists/`, `User=`, `Password=`. The command line wins.
- The Device Manager class (ClassGuid) is saved per device too (the 9th field of a device line; older drvinst reads past it).
- There is **one file per PC** (`<computer name>.drvlist`, about 12 KB, overwritten on each run), holding that PC's **hardware model key**.
- **Duplicates are handled in Create driver pack**: when several PC lists are picked, PCs with the same Windows are grouped and each distinct device is matched once,
  and the log says "N PCs, M hardware models (count, PC names)" and "found how many of K distinct devices, missing: …".
  - The model key is made from the IDs of built-in PCI and HD Audio devices (without revision) and the Windows architecture and major version (10.0). Since it is based on all devices,
    it does not depend on driver install state, installed software components (SWC), plugged-in USB devices or BIOS settings.
  - The first version named the file after a hash of "the collected devices" and skipped files with the same name; one computer lab's 49 PCs split into 19 kinds, and the differences of the 30 skipped PCs were lost.
    The collected devices varied with each PC's install state (the same LAN card drops out with Windows' own driver, Samsung/Intel app components present or not, two kinds of card readers).
    So the model key is based on hardware only, and every PC uploads and is merged (so an OEM driver on any PC of the same model is not lost).
- Upload: uploads under a temporary name (`.tmp`), deletes the previous list, then renames (so a half-uploaded file is never seen).
  On failure it waits 2–10 seconds and retries up to 3 times (when dozens of PCs start at once from a deployment tool).
  On servers that refuse renaming (write-only accounts etc.) it leaves the `.tmp` name and ends as a success.
- Exit codes: 0 saved, 1 usage, 2 failed. A one-line result (computer, Windows, model key, device count) is written to the console.
- Needs only .NET Framework 4.8 (standard on Windows 10/11) and no administrator rights (also runs as SYSTEM). Works on x86 and x64.
- Give the folder of collected `.drvlist` files to **Add drivers ▾ → From a PC list folder...** in Create driver pack.
- **Merge and save** in Manage PC lists: merges lists with the same Windows (down to the build) and the same model key into one file, written to `<folder>\merged\merged_<model key>_<arch>_<version>.drvlist`.
  Devices are the union without duplicates, and the computer field lists the PC names (comma-separated), so the picks and the PC count log are the same as with the original lists (Daegu 49 PCs → 2 files, the same INFs in all three modes).
  A merged list can be merged again with new PC lists.
- Driver pack window **Lists ▾ → Manage PC lists (merge, delete)...** (merging is only here): on the left the folder's `.drvlist` files (file, device count, PCs), on the right the chosen list's Windows, model key, device count, modified time and location,
  in the middle the chosen list's devices (driver INF, date, version, error code, hardware IDs). From the bottom bar you can delete the chosen lists (Del, after confirming), merge and save them (`merged` folder),
  or **Pick drivers for the selected lists** (in the open driver pack window, or a new one that loads the source list first).
  Devices are grouped by class like Device Manager and fold and unfold (click the title, Enter, ←/→). The class comes from the ClassGuid saved when collecting; older lists without that field
  guess it from IDs (PCI class code, HDAUDIO, USB class, SWC, etc.; in the Daegu 49-PC lists only a Citrix virtual adapter ended up in Other devices). ROOT\ virtual devices cannot be guessed.
  Rename a file with F2 or **Rename** (`.drvlist` is added if left out; a name already taken is refused).
- The device list folder last opened is remembered as `LastListFolder` in `drvinst.ini`, and the manage window, picking and merging PC lists and saving this PC's device list all start there.
  The Create indexes and SDIO index folder dialogs start from the path in their input box.
- Caution: the FTP password in the ini can be read on the PC, and FTP is not encrypted. Use an upload-only account that can write only to that folder.
  Checked with a local FTP server: upload, overwrite on re-run, wrong password (exit code 2). Merging the Daegu computer lab's 19 lists: 30 of 40 distinct devices found
  (the rest were software components, firmware and Citrix), 25 best INFs.
- Format: `.7z` (default, recommended), `.zip`, `.wim` (.7z and .zip use 7-Zip, with a built-in fallback for .zip; .wim uses wimlib).
  - **.7z is compressed the way SDIO does it**: solid, blocks of up to 512 MB before compression (`-ms=512m`), each block compressed on several cores in 64 MB chunks (`-m0=LZMA2:c=64m`, which also makes the dictionary 64 MB; 2.6x faster than whole-block chunks and 5-8% bigger), files sorted by type and name (`-mqs`, so the same file of several versions sits side by side), BCJ2. Compression levels: faster (`-mx=5`) / high compression (`-mx=7`, default).
    SDIO's Synaptics touchpad selection (8.4 GB): 7z defaults 3.4 GB → these settings 239 MB (the source pack is 393 MB).
  - In a .7z the INFs and catalogs go in **a block of their own**, without BCJ2 (the same structure as SDIO's packs). Reading the INFs then does not unpack the drivers into memory.
    With a single block, 32-bit SDIO could not read big packs. 8.1 GB test: size 425 MB → 410 MB, extracting only INFs 9.8 s → 1.2 s, 32-bit SDIO indexing 2.7 s.
    SDIO reads only .7z packs (put them in the `drivers` folder).
  - **.zip compresses each file on its own**, so a pack with many similar driver versions gets several times bigger than the source 7z (the same touchpad 4.3 GB, Sound_Intel 0.7 GB → 7.6 GB). In return it compresses fast (Net selection 30 s vs 7z 175 s).
  - .wim is compressed with wimlib: not compressed / XPRESS / LZX (default) / LZMS. The record goes in as files.
  - As one file, or split by device class or source pack into several `<name>_<class|pack>.<format>` files.
- Each INF brings its whole folder (subfolders included) (the same unit as installing). Other INFs in the same folder come along.
  Packs from a folder source go under a folder named after the pack (`DP_LAN.7z|x/a.inf` → `DP_LAN/x/a.inf`).
- Speed: several packs are extracted at once (half the cores, at most 8), and with 7-Zip present .zip is also compressed with 7-Zip multithreaded (`-mmt`)
  (.NET's built-in zip uses one core and took 208 s for 2.4 GB). SDIO packs are solid 7z with 2–3 blocks, so extracting a few folders means extracting most of the pack.
- **Index cache**: a pack without its own index is saved automatically to `%LOCALAPPDATA%\drvinst\indexes\<pack>_<path hash>.drvidx` after it is read once,
  so later list loads are fast (remade when the pack size changes). List loading also reads several packs at once.
- **Reading the source and the saved list**: the driver pack window does not read packs at start. When choosing a source or **Source ▾ → Read again** (**Read last source again** on the start page) reads it (making an index cache per pack),
  it writes a hash of the paths and sizes of the source's .inf/.cat/.zip/.7z/.wim files to `%LOCALAPPDATA%\drvinst\indexes\source_<source path hash>.txt`,
  and at the next start opens the list from the index cache if the hash is the same. If some pack could not be read, nothing is written.
- **Server GC** (`<exe>.exe.config`, source src\app.config): reading indexes makes many small objects, and the default (workstation) GC stopped all threads
  about 890 times over all of SDIO (reading packs at once took the same 7.9 s as reading them one by one). With server GC, loading the list takes 1.8–2.7 s instead of 6.0–6.5 s,
  and the list appears in the driver pack window in 3.5–4.5 s instead of about 8 s. Summaries (device names etc., Summarize) run in parallel too. Without the config file it runs at the old speed.
  Saving the whole list as one file took 11 s to open and 8.5 s to save for SDIO (52,758 INFs), slower than reading the per-pack index caches at once (8 s), so it is not used.
- The list uses indexes (own and SDIO's), so making indexes first makes it fast. The own index format is now 3 (2: device class and provider, 3: device names added), so older indexes are remade.
  Indexes you made yourself in `indexes\` need **Tools ▾ → Create indexes...** again to be fast (until then the SDIO index or the pack itself is read).

**Unpacked SDIO pack folders** (`DP_LAN_Intel_26111\`, `PackFolderName`) are read as one pack inside a folder source and indexed as `<folder name>.drvidx`. Whether one changed is judged only by the names and file sizes right under the folder (`PackSize`, the same value in native). Zips inside it are not treated as packs. All of SDIO (500,000 files, HDD): 249 s → 7.4 s.

**SDIO base** (driver pack window **Tools ▾ → Make/update SDIO base...**, src\WimBase.cs, src\BaseForm.cs): extracts all SDIO packs into one XPRESS `.wim`, one folder per pack (`DP_LAN_Intel_26111\`).
- Only the last five digits of the pack name (the version) are compared, and only new and changed packs are put in again. wimlib (third_party\wimlib, 1.14.5 as tested by the WimSmith project) is loaded as a DLL and used without mounting or administrator rights.
- The source is `.7z` packs or folders already extracted under the same name (`DP_X_26111\`). With the same version the folder is used. The user's folders are neither extracted nor deleted; they go into the WIM where they are.
- Extracted packs are written in one go every 10 GB (`BaseBatch`), because each write rewrites the whole file list. New content is appended and the header is changed last, so even if killed while writing, the WIM stays in its previous state (checked).
- The index is `indexes\<pack folder>.drvidx` inside the WIM (`IndexInWim`, read by every program through 7-Zip). It is added and removed in the same write as the pack, so the two never drift apart. If any top folder has no index, the indexes are not used and the INFs are read directly. Indexes an older version made next to the WIM (`<name>.parts`) are moved into the WIM on update (`FillBaseIndex`).
- Measured (SSD): making 8 packs (14 GB extracted) 111 s. Pulling out 12 INFs for a pack: 5.7 s → 0.4 s, the whole pack 9.3 s → 3.9 s (the rest is 7z compression), 0.5 s when made as .wim.
- Solid WIM is not used: the size gets close to 7z, but so does the extraction speed (2.8 GB pack: XPRESS 1,247 MB, 0.3 s; solid 382 MB, 6.1 s; 7z 281 MB, 6.7 s).
- Lists made from 7z packs (`DP_X_26111.7z|a/x.inf`) and the base (`DP_X_26111/a/x.inf`) are matched by `Rebase`.

**Selective extraction**: instead of extracting a whole archive, it reads the INFs first, matches them against this PC's hardware IDs (HardwareID+CompatibleID),
and extracts only the folders of the picked INFs (saves time and space with big packs). The design follows the sister project `pedrv`.

**INF matching rules** (the same as Windows; pedrv and SDIO do the same):
- For each line of `[Manufacturer]`, **only one** decoration that fits this OS is used (format `NTamd64.10.0...19041`: architecture.major.minor.product type.suite.build):
  among those with the same architecture, an OS version and build at or below the current one, and a matching product type (1 = client, 3 = server), the one with the highest OS version.
- Decorations without an architecture and the undecorated base section count as x86 only (the rule since Windows Server 2003 SP1). So x86-only INFs do not match on an x64 PC.
- Hardware/compatible IDs are read from the 2nd field onward of the chosen model section's lines (including IDs without a backslash like `*PNP0C0A`).
- OS information comes from `RtlGetVersion`, the architecture from the native value in the registry (running x64 emulation on ARM64 still counts as arm64).
- Folder names (`NTx86` etc.) are ignored. An INF in an x86 folder still matches like in Windows if it has an `NTamd64` section.
- .zip: selected per entry with .NET (no external tool needed)
- .7z: with `7z.exe`, extract INFs first → match → extract only matching folders. Without it, extract everything with `tar.exe`
- .wim: the same as .7z (7-Zip reads WIM). Add the image number as in `pack.wim:2` (default 1).
  7-Zip shows a WIM with several images as `1\`, `2\` folders, so the header's `Images = N` is checked and only the chosen image folder is used.
  Without 7-Zip, `dism /apply-image /index:N` extracts that whole image (administrator needed, no preview).
- `/all`: extract everything without selecting (an escape hatch when the matcher seems to miss a driver)

## Structure
```
src\DriverService.cs   Core engine: Scan(), ListMatchingInfs(), InstallFrom(path,all), Extract(), HwidSet matcher (no UI)
src\DriverPack.cs      INF summaries (device class, provider, OS, architecture) and making driver packs (partial of DriverService)
src\CatalogCheck.cs    compares the driver files going in a pack with their catalog (.cat) to find those changed after signing
src\Program.cs         CLI entry point (scan / list / install / index / selftest)
src\MainForm.cs        WinForms GUI (calls DriverService on background threads)
src\PackForm.cs        GUI Create driver pack window
src\MyPacks.cs         Made packs' records (drvpack.txt): write, read, compare with a source (partial of DriverService)
src\MadePack.cs        GUI continuing from a made pack (partial of PackForm)
src\WimBase.cs         wimlib calls and making, updating and tidying the SDIO base (partial of DriverService)
src\BaseForm.cs        GUI SDIO base window
tools\gui-smoke.ps1    Automatic GUI screen check script
build.cmd              csc build script (CLI + GUI)
src\app.config         Server GC setting. build.cmd copies it next to dev\drvinst, driverpack_creator and drvsetup as <exe>.exe.config
bin\                   Output (not in git)
```

## Status / roadmap
- [x] Basic core: hardware scan + folder-based matching install (pnputil)
- [x] Archive input: extract .zip/.7z/.wim to a temp folder and install (the "install" part of final goal #1)
- [x] Better selective install: read INFs first and match HWIDs → extract only matches (.zip/.7z). pnputil does the final install matching (after pedrv)
- [x] WIM selective extract: INFs first with 7-Zip → only matching folders, choose the image with `:N` (no mounting or wimlib needed)
- [x] INF section decorations: match only model sections for this OS's architecture and version (drops x86 and XP INFs from SDIO packs)
- [x] One best INF per device + install only when better than the current driver (several versions of the same driver do not pile up in the store)
- [x] Accept a folder of pack files as the source (SDIO-style layout split into many packs)
- [x] Read SDIO pack indexes (`indexes\*.bin`) + fill in only the INFs the index missed from the pack
- [x] Make and save own INF indexes (`.drvidx`) (CLI `index`, GUI Tools menu), re-indexing only changed packs
- [ ] ezdrv (EDv9) support: the BLOBs in `.infx` and `.db` are encrypted (a 32-byte `.key` per pack, not plain AES-256 ECB/CBC) → the decryption needs analysis
- [x] WinForms GUI: device list, source choice/drag & drop, preview, install (progress, results, rescan), restart as administrator
- [x] Create driver pack: pick from the INF list by OS, architecture, device class and provider, into one or several zip/7z/wim files
- [x] Built-in 7-Zip: build.cmd embeds 7z.exe, 7z.dll and License.txt from third_party\7zip as resources; when 7-Zip is not installed, each run extracts them to a new %TEMP%\drvinst_7z_* folder and deletes it on exit. (Earlier note: without 7-Zip, reading and selectively extracting .7z/.wim and fast multithreaded compression do not work → ship 7z.exe/7z.dll or download the official release on first use (LGPL and unRAR terms, download must be verified))
- [x] GUI polish: show install stages (waiting/extracting/extracted/installing)
- [ ] GUI polish: translate engine messages

## Cautions
- `install` changes the system and needs administrator rights. Run without them, it refuses and explains.
- Driver packs (data) are not included with this tool — bring your own. (Distributing packs is a separate licensing matter.)

## License
Copyright (C) 2026 Zerojinny

PackLoom is free software. You can use, change and redistribute it under the GNU GPL version 3 or (at your option) any later version. Full text: [LICENSE](LICENSE).
If you distribute a changed program, you must publish its source under the same terms. There is no warranty.

In the programs it appears in the **About and licenses** window (driverpack_creator: **Tools ▾**; drvsetup: **Settings**; drvsetupxp: the **About** button). The full text is built into those exes. drvinst and drvcollect show one line in their help.

Other projects used:
- **[Snappy Driver Installer Origin](https://www.glenn.delahoy.com/snappy-driver-installer-origin/)** (GPL 3 or later): driver scoring, sorting, install decisions and the index (`indexes\*.bin`) format were made to behave the same after reading its source.
- **[7-Zip](https://www.7-zip.org/)** (Copyright (C) Igor Pavlov, GNU LGPL, some code under the unRAR restriction and BSD): unmodified 7z.exe and 7z.dll are embedded in the exes and run as separate programs. Terms: [third_party/7zip/License.txt](third_party/7zip/License.txt) (x86: [third_party/7zip-x86/License.txt](third_party/7zip-x86/License.txt)).
- **[wimlib](https://wimlib.net/)** 1.14.5 (Copyright (C) Eric Biggers, LGPL 2.1 or later or GPL 3 or later, libdivsufsort-lite under MIT): an unmodified libwim-15.dll is embedded in driverpack_creator.exe and used for the SDIO base and .wim packs. Terms: [third_party/wimlib/COPYING.txt](third_party/wimlib/COPYING.txt) and the files next to it.
- **puff from [zlib](https://zlib.net/)** (Copyright (C) Mark Adler, zlib license): drvsetupxp's gzip extraction is a modified version of it. The terms are in `native/src/engine.cpp`.

Driver files are not covered by this license. Their copyright belongs to each manufacturer; check the manufacturer's terms before giving a pack you made to others.
