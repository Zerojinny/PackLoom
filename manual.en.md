# PackLoom User Manual

[한국어](manual.ko.md) · **English** · [README](README.en.md) · [Walkthrough: make your own driver packs from SDIO](guide.en.md)

PackLoom is the name of this set of programs. The executables are driverpack_creator.exe, drvsetup.exe, drvsetupxp.exe and drvcollect.exe.

A tool that picks **only the drivers that fit this PC's hardware** from driver folders or driver packs (.zip/.7z/.wim) and installs them, and that gathers just the drivers you need into your own driver pack.
It picks the one best driver for each device and installs it only when it is better than the current driver (the same rules as SDIO).
However, **disk drivers are never picked automatically.** Disks run on Windows' own driver, and the ones in packs are filter drivers such as write blockers; installing the wrong one can stop Windows from starting. If you need one, check it by hand in the install window. **Extract all** skips these rules and adds every INF in the source, so use it with care.

## 1. The programs

| File | Use | Administrator rights |
|---|---|---|
| `drvsetup.exe` | A small install-only window. Take only this to the PC you install on. | Asked for at start |
| `driverpack_creator.exe` | The full window: create driver packs (first window), install (**Install drivers** button), indexes, device list management | Only for installing |
| `drvcollect.exe` | Collects each PC's device list and uploads it to FTP or a shared folder | Not needed |
| `drvsetupxp.exe` | A C++ installer for Windows XP and 7. Install only (chapter 11) | Asked for at start (Vista and later) |

Each exe works on its own. They do not call each other, so copy only the ones you need.
With drvsetup.exe and driverpack_creator.exe, also copy the `<exe name>.exe.config` next to them.
They work without it, but reading the list of a big source (all of SDIO) is about twice as slow.

## 2. Before you start

- Windows 10 or 11. The .NET Framework 4.8 it needs is already part of Windows.
  On XP or Windows 7 use `drvsetupxp.exe` (chapter 11).
- You do not need to install 7-Zip. `driverpack_creator.exe`, `drvsetup.exe` and `drvsetupxp.exe` contain 7-Zip (7z.exe, 7z.dll), so they read `.7z` and `.wim` packs right away. An installed 7-Zip is used first if there is one.
- Bring your own drivers (SDIO packs, manufacturer driver folders, etc.). This tool contains no drivers.

## 3. Quick start: install drivers on this PC

1. Run `drvsetup.exe` and click **Yes** in the UAC window.
2. In **Settings**, choose a driver folder or pack file as the **Source**.
   For SDIO, choose the `drivers` folder and all packs in it are used.
   If you set no source, the `drivers` folder in the folder of `drvsetup.exe` is used (if there is one).
3. It scans devices, finds drivers automatically, and shows the devices to install already checked.
4. Check the selection and click **Install**. It installs right away without asking again.
   If installing turns up new devices, it goes on to install them without asking. Devices you unchecked yourself and devices it already tried are left out. (drvsetup, drvsetupxp)
   When there is nothing more to install, the button becomes **Finish**, which closes the window. If a driver needs a restart to take effect, a box lets you choose **Restart now** or **Just close**. Checking a failed device again or turning on Extract all brings back **Install**. (drvsetup, drvsetupxp)
5. Afterwards it rescans devices and shows the result on the status line at the bottom of the window (no separate message box).

Next time the last source is filled in, and finding drivers runs automatically at start.
It also finds drivers again when it rescans devices after installing (drvsetup.exe has no **Find drivers** button).

## 4. The install window (drvsetup.exe and driverpack_creator.exe)

- **Source**: a driver folder or a `.zip` / `.7z` / `.wim` file. You can also drag it onto the window or give it as an argument.
  - A folder is used together with the INFs in it and every pack file, subfolders included.
  - Add the WIM image number as in `pack.wim:2` (default 1).
- **Extract to**: where drivers taken from packs are extracted. Empty means `C:\drivers`, and in it each pack gets a folder named after the devices, date and time, like `NVIDIA GeForce RTX 3060 Ti_20261219_092232`. When the name is long or there are many devices, the rest is shortened to a count like `+2`. Extract all uses the pack name.
  By default they are kept after installing; turn on **Delete after install** to delete them.
- **Packs are extracted ahead while installing.** Installing starts as soon as the first pack is extracted, and the remaining packs keep extracting in the background. If the source is a network folder or USB stick, the connection could drop during installing, so everything is extracted before installing starts.
- **Find drivers** (driverpack_creator.exe's install window): without installing, shows the driver picked for each device and the reason (install / keep the current driver).
- **Checkboxes**: only checked devices are installed. Unchecking leaves a device out; checking a keep-recommended device installs it too.
- **Extract all**: picks nothing and adds the whole source so Windows chooses. A last resort when some device gets no driver.
- Device colors: **drvsetup.exe** and **drvsetupxp.exe** show every device that will get a driver in blue, and use red only for devices whose install failed.
  In driverpack_creator.exe's install window, red = problem device, blue = install recommended, gray = no matching driver in the source, or disabled.
- **Status** (driverpack_creator.exe's install window): this PC's current state. **OK** = works with an added driver, **Windows driver** = works with a driver that comes with Windows, **Not installed** = no driver, not working (code 28), **Disabled** = turned off in Device Manager (code 22).
- **Disks are not checked in bulk.** Checking the list header or a device class row leaves disks out. If you really need one, check that device by hand. Extract all extracts disks too.
- **No driver**: devices that are fine in Windows but have no driver, and for which the source has no matching driver either (extra functions of Bluetooth earphones, etc.). Usually you can leave them.
  In driverpack_creator.exe's install window they are under **No driver** on the left; in drvsetup.exe, next to the device count at the top (hover to see names).
  They are also in the log (including the `/auto` log), and drvsetupxp.exe shows them in the log and on the status line.
- Choose a device and press **Ctrl+C** to copy its name and hardware IDs.

**The drvsetup.exe window** is simpler.
- At the top it shows only the source in use. Source, Extract to, Delete after install, automatic install, automatic restart and the restart notice are changed in the **Settings** window.
  Clicking **OK** saves to the ini right away, and if the source changed, drivers are found again.
- The device list shows only **device and decision**, one line each. Hovering a device line briefly shows the picked INF and version (current → new) and why it was picked.
  Example: `alta2dp.inf · 10.0.26100.1 → 1.8.3.1` / `Install: a better match than the current driver`.
  **Advanced ▸** shows the **picked driver** and **hardware ID** columns and **Extract all**, and widens the window.
  **Simple ◂** folds them again (and clears the Extract all check).

driverpack_creator.exe starts with the Create driver pack window, and the **Install** button at the top right opens this install window separately.
The install window looks like the driver pack window. It adds a device class list on the left, details of the chosen device on the right and **Search** (Ctrl+F),
and the **Source ▾** (Folder... / Pack file...) and **Extract to ▾** (Choose folder, Use the default folder, Delete after install) buttons at the top change them directly.
Click **Log ▸** at the bottom to open the log. The checkbox in the list header checks or clears every device shown (except disks).
Devices appear under device classes (bold rows) as in Device Manager. A class row's checkbox checks or clears every device in that class that has a driver to install (no class rows when one class is chosen on the left).
The sun/moon button switches between light and dark mode (drvsetup.exe has it too).
The **Tools ▾** menu (My packs, merge driver packs or folders, indexes) is at the top right of the Create driver pack window.
Saving this PC's device list and managing PC lists are in the **Lists ▾** menu of the same window.
Without administrator rights only finding drivers works; click **Restart as administrator** to install (the whole driverpack_creator.exe restarts as administrator and opens the install window right away).

> An administrator window does not accept files dragged from a normal Explorer (a Windows limit).
> If a network drive mapped by a normal account (Z: etc.) does not show, use a `\\server\share` path.

## 5. Unattended install and automatic restart

drvsetup.exe can install without asking and restart after a set time.
**It restarts only if at least one driver was installed**; it does not when there was nothing to install or everything failed.

Write it in `drvsetup.ini` next to the exe (chapter 9).

```ini
Source=SDIO\drivers
AutoInstall=1
RebootAfter=60
```

| Run | What happens |
|---|---|
| `drvsetup.exe` (with the ini above) | Scan devices → find drivers → wait 10 s (**Cancel** possible) → install checked devices → restart after 60 s. **Cancel** in the result window stops the restart. |
| `drvsetup.exe /auto D:\SDIO\drivers` | For unattended deployment. Installs without asking and, **whether it succeeds or fails**, leaves a log file and exit code and closes the window (below). |
| `drvsetup.exe /auto /reboot:30 D:\SDIO\drivers` | As above, and if drivers were installed, schedules a restart in 30 s and closes. The command line wins over the ini. |

- drvsetup.exe's automatic install shows an "Installing in N seconds" window first. Clicking **Cancel** installs nothing and stays in the window (closes with `/auto`),
  so you can fix the checks and click **Install** yourself. **Install now** does not wait.
  The wait is `AutoInstallDelay` (default 10 s, `0` installs right away), also changed in the **Settings...** window.
- `AutoInstall=1` in the ini is for runs a person starts, so the result stays in the window after installing. For deployments that must close at the end, use `/auto`.
- The restart runs as a Windows countdown, and the signed-in user sees a notice. Running `shutdown /a` in a command window cancels it.
- `RebootAfter=0` restarts right away; `-1` does not restart (default).
- Adding `RebootSilent=1` (command line `/rebootsilent`) makes drvsetup.exe schedule the restart and close at once without the result window (Cancel button). To stop the restart, use `shutdown /a`. The default is `0` (show the result window).
- driverpack_creator.exe does not use these settings.

### Unattended deployment (`/auto`)

```bat
start "" /wait drvsetup.exe /auto D:\SDIO\drivers
echo Exit code %errorlevel%
rem the next task goes here
```

In PowerShell, wait like this: `$p = Start-Process drvsetup.exe -ArgumentList '/auto','D:\SDIO\drivers' -Wait -PassThru; $p.ExitCode`.

- **Log**: `logs\drvsetup_<PC name>_<date_time>.log` next to the exe. If it cannot write there (a read-only shared folder, etc.), it is left in `%TEMP%`. For drvsetupxp.exe the file name starts with `drvsetupxp_`.
- **Restart**: with `/reboot:N` it schedules without a notice window and closes at once. Give N enough time for the following tasks to finish before the restart, or make the restart the last task.
- The 10-second wait before installing still applies. To remove it, write `AutoInstallDelay=0` in the ini. Clicking **Cancel** during the wait closes without installing.
- A driver that does not finish within 15 minutes counts as failed. drvsetup.exe moves on to the next driver; drvsetupxp.exe stops without installing the remaining drivers.
- Run it with administrator rights. Otherwise it stops at the UAC window.

| Exit code | Meaning |
|---|---|
| 0 | Installed, or no driver to install |
| 3010 | Installed, restart needed |
| 1 | Failed (scan or extraction error, no INF in the source, nothing to install but some pack could not be read, etc.) |
| 2 | No source, or not administrator |
| 1223 | Canceled, or the window was closed by hand |
| 1460 | A driver install did not finish in time |
| Other | The error code of a failed driver install (also when only some failed). See the log for details. |

Some error codes come out negative, so in batch files compare like `if not "%errorlevel%"=="0"` instead of `if errorlevel 1` (3010 is success).

## 6. Making a driver pack for several PCs

To follow it from the start with screenshots, see [Walkthrough: make your own driver packs from SDIO](guide.en.md).

When there are many PCs, as in a computer lab, collect only **each PC's device list**, then pick from a big source (SDIO etc.) just the drivers those PCs need and make a small pack.

**① Collect device lists**: on each PC, run one of these. A list is about 12 KB per PC.

```
drvcollect \\server\share\drvlists
drvcollect ftp://server/drvlists/ /user:<account> /password:<password>
drvcollect D:\drvlists
```

With `drvcollect.ini` next to the exe it runs without arguments: `Target=`, `User=`, `Password=`.
The result is `<computer name>.drvlist`, overwritten on each run. No administrator rights are needed.

> Anyone on the PC can read the FTP password in the ini, and FTP is not encrypted. Use an upload-only account that can write only to that folder.

**② Pick drivers**: open driverpack_creator.exe (its first window is Create driver pack).

1. In **Source ▾**, choose the big source (e.g. SDIO's `drivers` folder).
   Opening the window does not read the packs. **Load** reads the whole source and saves that list,
   and at the next start, if the source is the same (the names and sizes of the packs, INFs and catalog files are unchanged), the saved list opens right away.
   If the source changed, nothing is read and the log tells you to click **Load**.
2. Choose the collected lists with **Ticks ▾ → Add PC list folder... / Add PC list files...**. Drivers are checked to fit each PC's Windows version.
3. In **Pick ▾**, choose how to pick.
   - Best one per device: the best by the same rules as installing (default)
   - Installed version: the version installed on that PC if the source has it, else the best
   - All matches: every INF that fits (several versions)
4. In the **PC devices** view in the middle, check the INF picked for each device and the candidates. Double-click another candidate to switch.
5. If you want drivers beyond the automatic picks, check them by hand in the **All INFs** view.
   Turning on **Hide classes the PCs lack** on the left hides classes the loaded PCs do not have (e.g. the INFs for Bluetooth or card readers if the PCs have none),
   so there is less to choose from. It only changes the view: the checks and the pack to make stay the same, and turning it off shows them again.
   - It can be turned on only after loading PC device lists. With only a driver list (`.drvsel`) imported, there is no PC information, so it stays off.
   - Drivers whose INF class differs from the actual device, such as APO components and keyboard filters, may be hidden too.
     That is why drivers already checked are always shown, whatever their class.

**③ Make the pack**: choose the format (`.7z` recommended / `.zip` / `.wim`) and how to split, then click **Create**.
  The same format menu also sets the compression level: `.7z` faster / **high compression** (default, the same settings as SDIO's packs with 512 MB blocks),
  `.wim` not compressed / XPRESS / **LZX** (default) / LZMS.
`.7z` compresses the way SDIO does and is the smallest. `.zip` is fast but can be several times bigger.
While it works, a small progress window at the bottom right shows the packs made, the ones being made, the time taken and an estimate of the time left. The time left is worked out from the unpacked size and appears once the first pack is made. Closing the progress window does not stop the job. **Rebuild all with new versions**, merging packs or folders, building indexes, a first **Load** of a source and comparing with the source and **+ Create record** in My packs show the same window. It does not appear for a job that ends within a second. A merge shows progress and the time left only in step 1 (unpacking); in step 2 (compressing) the bar just moves.

- **Merging lists**: with many device lists, merge them with **Merge and save** in **Lists ▾ → Manage PC lists (merge, delete)...**. Lists of the same model and the same Windows are merged into one file in the `merged` folder.
- **Merging packs**: in **Tools ▾ → Merge driver packs...**, choose two or more packs and the file to save.
  They are merged by driver folder (a folder with an INF): folders with the same content go in once, and when the path is the same but the content differs, both are kept as `<folder>~2`.
  **Tools ▾ → Merge driver folders...** makes one pack the same way from several driver folders (select with Ctrl or Shift+click).
  On the command line packs and folders can be mixed. Pack files (.7z/.zip/.wim) inside a folder are not added, so choose packs as packs.
  All packs are extracted and compressed again, so big packs take a lot of time and temporary space (`%TEMP%`).
- **Picking by filter**: even without device lists, you can filter by OS, architecture, device class and provider in the **All INFs** view and check drivers.
  **Ctrl+Shift+click** checks a range at once.

### My packs: rebuilding a pack with new versions

Every `.7z`/`.zip`/`.wim` pack made in this window carries a `drvpack.txt` (date made, source, and for each INF its source path, version and device).
It has no effect on installing or on other programs.

The window looks like the driver pack window: a top bar (folder, refresh, search, **+ Create record**, theme), your pack cards on the left,
the pack's INF table in the middle, the chosen pack and source on the right, and a bottom bar (comparison result, log, **Rebuild**).

1. In **Tools ▾ → My packs...**, choose the folder holding your packs with the **Folder** button; packs with a record appear as cards, in order of the date made
   (name, size, time made, INF count, "New: n" for checked packs). **Search** (Ctrl+F) filters packs and the table by pack name and by the devices and INFs inside.
2. Choose a pack, check **Compare with** on the right (default: the source the pack was made from; its button switches to a folder, a pack file, or Use its own source), and click **Check for new versions**.
   Each INF gets a colored status, and the number cards on the right and the bottom bar show counts. Filter with **All / New version / Same / Not in source** above the table.
   Hover a row for the details (split into several INFs, number of missing IDs) and the source INFs that rebuilding would use.
   Results stay per pack, so they are still there when you come back from another pack (Refresh clears them).
   **Check all** above the pack list compares every pack in the list with the one source now in **Compare with**. Packs with newer versions get "New: n" on their card,
   and the bottom bar shows how many packs were checked and how many have newer versions.
   Then **Rebuild all with new versions** in the bottom bar rebuilds every pack with newer versions, one after another, without the driver pack window. If part of the source (a pack, folder or INF) cannot be read, the packs made from it are not rebuilt and count as failed; the existing packs are kept.
   It asks once with the list of packs to rebuild, picks for each pack as **Rebuild** in step 3 does (a split pack with its whole set),
   and uses the compression level chosen in the driver pack window's format menu. A box shows the result at the end, and old packs not made this time are offered for deletion.
   - **New version** (blue): the source has a newer driver that supports the same hardware IDs on the same architecture.
     Only drivers that also run on the Windows the old one ran on are picked (the model section's minimum Windows version, the catalog signature OS).
     If the IDs are split across several INFs, all of those INFs are used.
   - **Same**: the source has the same version. Even when a pack is renamed in a new release, as SDIO does, it is found by hardware ID (**Same (source path changed)**).
   - **Not in source** (orange; **Partly missing** if only some IDs are missing): the source has no driver for those IDs, or only older ones. Rebuilding leaves it out.
3. **Rebuild** makes the driver pack window read that source and check the new-version and same-version INFs.
   After reviewing the checks, clicking **Create** offers to save under the original pack name. The pack is swapped in only when finished, so if making it fails, the original pack stays.
   A pack whose record would be the same (made from the same versioned SDIO packs with the same INFs) is skipped and left as it is, even if the source has moved to another folder or drive.

**Packs picked with PC lists**: if PC device lists were in use when the pack was made, those lists (`drvpack.pcs\pcN.drvlist`) and the pick mode go into the pack too.
"PC lists: n · mode" appears under the chosen pack. When rebuilding, those INFs are picked again from the new source with the PC lists
(the same mode) instead of the new-version results, and only INFs you checked by hand follow the new-version results. Candidates you switched by hand in the PC devices view go back to the default rules when picked again.

**Split packs** (the `<name>_<key>` packs made in the driver pack window with the format set to "Split by device class/Split by source pack"): handled as one set.
**Rebuild** on any of them shows the whole set and asks to confirm, picks again with the PC lists at once (INFs picked by hand follow each pack's
new-version results), and sets up the driver pack window with the same split mode and name. Rebuilding one pack alone would let the PC lists pick drivers that belong in other packs too.
After making them, it asks whether to delete old packs that were not rebuilt this time (such as those whose source pack was renamed in a new release).
Newly made packs record the split mode; packs made earlier are recognized as a set when the file name and the INFs' source packs (or device classes) match.

**Packs without a record** (made before records existed, etc.): choose `.7z`/`.zip` packs (several at once) with **+ Create record** in the top bar to build a record from the INFs inside and add it.
It asks for the source (the 'Compare with' source on the right, or the last source if empty) and looks up each INF's original path in it. You can also make it without a source.
INFs not found keep their path in the pack; the new-version check finds drivers by hardware ID, so it still works. The date made is the pack file's modified time.
Which PC lists were used cannot be known and is not stored, so rebuilding treats every INF as checked by hand.
Packs that already have a record, `.wim` packs and source packs inside the source folder get no record.

**Add drivers ▾**: a menu in the bottom bar. It opens the driver pack window with the chosen pack's INFs (a split pack: its whole set) ticked at their versions.
It needs no new-version check. Press **Create pack** to make it again under the same name.
- **Pick in the driver pack window**: add PC lists or tick more INFs in the window.
- **Add PC list files...**: opens it with the drivers picked for the chosen `.drvlist` files (several allowed) added. These PC lists go into the pack's record too, so the next **Rebuild** picks for them again.
- **Add INF list file...**: opens it with the chosen `.drvsel`'s INFs added. When rebuilt, they follow the new-version check like INFs ticked by hand.
  If the list comes from another source, its own source is not read; the same or similar drivers in this source are added.
The source is the 'Compare with' source on the right. Only INFs whose recorded path is not in that source (a new SDIO release, etc.) are looked up as the new-version check does and replaced; the log lists them.
Those not found are left out, and the bottom bar shows how many with a red dot. INFs picked by PC lists are picked again with those PC lists, as **Rebuild** does.

The folder last opened is remembered as `MyPackFolder` in the ini.

## 7. Saving driver lists (.drvsel)

You can keep the INFs checked in the driver pack window as a list and check them again later.
**Ticks ▾** in the top bar holds what changes the ticks (Add / Replace (clears the ticks) / Narrow), and **Lists ▾** holds saving and sharing files. **Lists ▾** never changes the ticks.

- **Lists ▾ → Save ticks as an INF list...**: saves under a name to `selections\<name>.drvsel`. It appears in **Ticks ▾** under **Open saved INF list / Add saved INF list ▸**.
- **Lists ▾ → Export ticks to file... / Ticks ▾ → Open INF list file...**: exchange lists with another PC or another person.
- **Ticks ▾ → Replace: Open saved INF list ▸ / Open INF list file...**: clears the ticks and ticks the list's INFs.
- **Ticks ▾ → Add: Add saved INF list ▸ / Add INF list file...**: keeps the ticks and ticks the list's INFs as well; the count newly ticked is shown. A list from another source is matched to this source without asking.
  The exported file holds each INF's version and hardware IDs, so similar drivers can be found even if the receiver's source differs. Source paths are not included.
  Versions of the program from before 2026-12-20 cannot open it.
- **INFs missing from the current source** are replaced with the newest driver that supports the same hardware IDs. A Windows 11-only driver does not replace one for Windows 10. One for a later Windows 10 build (for example 1809 and up instead of 1709) does.
  If there are only older versions, the older one is checked and the count is reported. The status line shows "unchanged, similar, not found" counts, and the log shows the replaced INFs.
- **Lists ▾ → Merge several INF lists...** (the ticks stay as they are): choose several `.drvsel` files to merge them into one without duplicates under a new name.
  It warns when the lists come from different sources. INF paths are relative to the source, so they only fit when the packs are the same.
  A source with the same content at a different path (a folder copied to another drive or USB, etc.) counts as the same source and gives no warning.
  Folders are the same source when the relative paths and sizes of the packs, INFs and catalog files in them are the same; pack files, when their names and sizes are the same.
  Both paths must exist on this PC to compare them.
- **Ticks ▾ → Narrow: Keep only what this PC needs**: keeps only the checked INFs that fit this PC's devices and unchecks the rest. Use it to take just your PC's drivers from a big list you received.
  **Keep only what PC lists need...** does the same with saved PC device lists (`.drvlist`). It follows the pick mode in the top bar (best one, etc.).
  Drivers whose (catalog) signature does not fit that PC's Windows are not kept. The count left out is on the status line and the file names in the log.
  To use one anyway, choose that device in the **PC devices** view and click that INF among the candidates on the right.
  Devices that run well on a driver that comes with Windows are not included. Devices with no matching INF appear in the **PC devices** view.
- Opening a list replaces the current checks with the list's contents. If the source the list was made from differs from the current one, you choose between **Select similar drivers** and **Load its source**.
  But if the list's INFs are in the source loaded now, it is treated as the same source at a different path and checked without asking.
  Even if an SDIO update changed some packs, it does not ask when the source the list was made from lacks those packs too. INFs not found are in the log.
  A saved list holds only paths, so if the source it was made from is not on this PC, it looks for the same path whose pack name differs only by date.
  A one-folder difference (e.g. the list was made from `F:\SDIO\drivers`, the current source is `F:\SDIO`) also counts as the same source.
  My packs' new-version check works the same way, so comparing with the folder above or below the one the pack was made from still shows **Same**.

**To give a PC device list (`.drvlist`) to someone else**, use **Save this PC's list for sharing...** in **Lists ▾**. For a list already saved, choose it in **Manage PC lists**
and click **Save for sharing** to save it under a new name in the `shared` folder. The PC name, serial numbers, Bluetooth addresses and device names you gave (Bluetooth, phones, printers, etc.) are removed, and the drivers picked are the same.

## 8. Indexes for speed

Big packs take time to read. With an index, the list is read without opening the pack.

- **SDIO indexes**: SDIO's `indexes\*.bin` are used automatically. If they are elsewhere, set it in **Tools ▾ → SDIO index location...**.
- **Own indexes**: **Tools ▾ → Create indexes...**. Makes a `.drvidx` per pack, by default in `<source>\indexes`.
  Only packs whose size changed are redone. The modified time is ignored, so indexes keep working after copying the packs and the `indexes` folder to another PC or USB.
- **Unpacked SDIO pack folders** (`DP_..._26111`) are also treated as one pack each and get an index per folder. When the names and sizes right under the folder change, they are read again.
  If you changed only something deeper, delete that folder's `.drvidx` and load again. Zips that drivers carry inside these folders are not treated as packs.
- A pack without an index is saved automatically to `%LOCALAPPDATA%\drvinst\indexes` once read, and is faster from then on.
- A source read with **Load** in the driver pack window leaves a `source_<hash>.txt` (a hash of the source files' names and sizes) in the same folder,
  and at the next start, if the source is unchanged, the list opens from these indexes.

### SDIO base: one WIM with the packs extracted

To take a few drivers out of an SDIO pack (.7z), most of the pack must be extracted. If you make packs often, extract all SDIO packs into one WIM (the base)
and use that WIM as the source. Drivers come out almost instantly.

1. Open **Tools ▾ → Make/update SDIO base...**.
2. Choose the **SDIO folder** (the one with the `drivers` folder) and the **Base WIM file**, and click Create. You can also choose a WIM you made earlier. If it has pack folders like `DP_..._26111` at the top, it continues from there.
3. When done, click **Open as source**, or choose that WIM as the source.

- **After updating SDIO**, click **Update** in the same window. It compares the numbers at the end of the pack names and puts in only new and changed packs.
- **Pack folders you already extracted** can be used too. Choose a place holding folders like `DP_..._26111` as the **SDIO folder**, and they go in directly without extracting and without temporary space. These folders are only read.
  When a `.7z` and a folder are in the same place, the higher version is used, and with the same version the folder. Half-extracted folders cannot be told apart, so use only fully extracted folders. Later updates can be done by choosing the SDIO folder instead.
- **Also remove packs that the SDIO folder no longer has**: removes packs that SDIO renamed or dropped from the WIM. Unchecked, they stay.
- **Stop**, or closing the window, finishes the pack being extracted and stops; the next run continues.
- **Tidy WIM**: old files of changed packs stay inside the WIM, which grows little by little. Click it now and then to shrink it. It needs as much free space as the WIM.
- No administrator rights or mounting are needed. For all of SDIO the WIM is about 140 GB, and while making it the temp folder (`%TEMP%`) needs about 40 GB free. If that is short, it extracts on the drive holding the WIM.
- **Do not delete the original SDIO folder.** SDIO cannot read the WIM, and its updates also come as 7z packs.
- The indexes go in the `indexes` folder inside the WIM. Moving or copying just the WIM file still opens the list right away.
  A WIM without indexes (made by another tool), or one with indexes next to it as in older versions, gets them inside the WIM by clicking **Update** once in this window, and the indexes next to it are deleted.
- Driver lists (.drvsel) made from 7z packs are checked in the base as they are, as long as the pack versions are the same.

## 9. Settings file

drvsetup.exe and drvsetupxp.exe read `drvsetup.ini` next to the exe. If there is none, drvsetup.exe creates it the first time it saves settings.
If only an older `drvinst.ini` exists, that one is read and saved instead.
driverpack_creator.exe uses only its own `driverpack_creator.ini` (same keys). So things changed in that window, such as the SDIO index location, do not carry over to drvsetup.exe.

| Key | Value | Description |
|---|---|---|
| `Source` (`LastSource`) | folder or pack | The source used at start. Changes when you use another source in the GUI. If empty, drvsetup.exe and drvsetupxp.exe use the `drivers` folder next to the exe (not saved to the ini). |
| `ExtractFolder` | folder | Extract to. Empty means `C:\drivers` |
| `DeleteExtracted` | 0 / 1 | Delete extracted drivers after installing |
| `AutoInstall` | 0 / 1 | Unattended install (drvsetup.exe) |
| `AutoInstallDelay` | seconds (default 10) | Time to wait so the automatic install can be canceled. 0 = install right away (drvsetup.exe) |
| `RebootAfter` | seconds (-1 = never) | Time from installing to restarting (drvsetup.exe) |
| `RebootSilent` | 0 / 1 | 1 schedules the restart and closes without the result window (drvsetup.exe) |
| `Theme` | dark / light | Window colors (default dark). Saved when changed with the sun/moon button at the top right of the driver pack window. |
| `Language` | auto / ko / en / language code | Screen language. `auto` (default) follows the Windows display language, and English if that language is not available. See "Screen language" below. |
| `SdioIndex` | Auto / Same / Folder / Off | Where to look for SDIO indexes |
| `SdioIndexFolder` | folder | The location when `SdioIndex=Folder` |
| `SdioFolder`, `BaseWim` | folder, file | The SDIO folder and WIM file of the SDIO base window (driverpack_creator.exe) |
| `LastListFolder` | folder | The folder the device list window opens in |
| `MyPackFolder` | folder | The folder the My packs window opens |

- Paths may be **relative**. They are resolved from the folder holding the ini, so they point to the same place when run from Task Scheduler or remote deployment.
  Relative paths stay relative when the GUI saves the ini again (so it works even when the drive letter changes, as with USB).
- Command-line options (`/auto`, `/reboot:N`, `/rebootsilent`) win over the ini.

### Screen language

drvsetup.exe, every window of driverpack_creator.exe, and drvsetupxp.exe come in Korean and English.

- To change it: in drvsetup.exe use **Settings › Language**; in driverpack_creator.exe, **Tools ▾ › Language**. For the other programs, write `Language=en` or similar in the ini. It changes the next time the program starts.
- To add another language: make a `lang` folder next to the exe, copy the project's `lang\en.txt` under the language code's name (`lang\ja.txt`, `lang\zh-TW.txt`) and translate the `>` lines. Save as UTF-8. It shows up in the language list in Settings right away.
  - Missing text appears in English.
  - Text whose placeholders such as `{0}`, `%s`, `%d` differ from the original is not used, and English is shown instead.
- To change just a few phrases: in the same way, put only the phrases to change in `lang\en.txt` or `lang\ko.txt`.
- Device class names ("Disk drives") come from Windows, so they appear in the Windows display language.
- Most install lines in the log and most command-line output are in English, whatever the language.

### About and licenses

A window showing the copyright, the full license text (GNU GPL 3 or later), the source code address and the projects used.
Open it in drvsetup.exe with **Settings › About and licenses...**, in driverpack_creator.exe with **Tools ▾ › About and licenses...**, and in drvsetupxp.exe with the **About** button at the bottom.
drvcollect.exe shows the copyright and license in one line in its help (`drvcollect /?`).

## 10. Troubleshooting

- **.7z/.wim packs cannot be read ("needs 7-Zip")**: the built-in 7-Zip could not be extracted to the temp folder (%TEMP%). Check that the temp folder is writable, or install 7-Zip.
- **It says there is no matching driver for a device**: choose the device, copy its hardware IDs with Ctrl+C, and check whether the source has that ID.
  If it does but is still not picked, try installing with **Extract all** (`/all`).
- **It says "keep the current driver" but you want to change it**: drivers that are only newer by date are not installed (SDIO's default). If you want it, check that device by hand.
- **A driver install fails**: look at the `setupapi:` lines under that INF in the log. They copy the failure code and error lines (`!!!`) Windows left in
  `C:\Windows\INF\setupapi.dev.log` (e.g. signature or catalog problems, access denied, low disk space).
- **The Install button is off**: you are not administrator. Click **Restart as administrator**.
- **The Extract to folder keeps growing**: by default extracted drivers are kept. Check **Delete after install** or set `DeleteExtracted=1`.
- **You want to stop a scheduled restart**: `shutdown /a` in a command window.
- **`drvinst_*` folders are left in the temp folder (%TEMP%)**: they are deleted automatically the next time packs are read. Folders of running programs are not touched.
  `drvinst_inf_*`, `drvinst_pack_*` and the like left by older versions are deleted once they are a day old.
- **drvsetup.exe's automatic install closes right away with "no driver to install"**: it closes when there is nothing to install, so you cannot see why.
  Copy `drvsetupxp.exe` to the same folder and run `drvsetupxp list .\drivers > list.txt 2>&1` (installs nothing).
  It lists the driver picked for each device and why others were skipped, and unreadable packs show as `skipped:` lines.

## 11. The C++ version for XP and Windows 7 (drvsetupxp.exe)

An installer that runs from Windows XP to 11 without .NET. It only installs; making, merging driver packs, device lists and creating indexes
are done in the C# tools. The rules for picking drivers (SDIO rules) are the same as the C# version, so the same source gives the same drivers.

**Which file to use**

| File | Where |
|---|---|
| `native\bin\x86\drvsetupxp.exe` | 32-bit Windows (XP, 7, etc.) |
| `native\bin\x64\drvsetupxp.exe` | 64-bit Windows (XP x64, 7 and later). On 64-bit Windows the x86 build can only find drivers; Windows blocks installing. |

**How to use it**

- Run without arguments: the install window opens, with the source box (**Folder...**, **Pack file...**), the checked list, the log and the **Install** button.
  Like drvsetup.exe there is no **Find drivers** button; drivers are found automatically at start, after installing, and when you choose a source (**Folder...** / **Pack file...**, or Enter in the source box).
  As in drvsetup.exe, devices appear one per line under device class rows (checking a class row = the whole class), with the columns device, decision and picked driver.
  Hovering a device line briefly shows the INF and version (current → new) and why it was picked.
  When running with `AutoInstall=1` in the ini, failures and results do not stop it with message boxes; they go to the status line and log (the restart notice still appears). `/auto` always closes at the end.
- `drvsetupxp.exe <source>`: opens the window with the source filled in.
- Command line:

  ```
  drvsetupxp list <source>                   Show the driver picked for each device without installing
  drvsetupxp install [/reboot:N] <source>    Install the picked drivers
  drvsetupxp scan                            This PC's device list
  drvsetupxp selftest                        Self-test
  ```
- Window options: `/auto` (install automatically, then always close), `/reboot:N`, `/rebootsilent`. The same as chapter 5 (but there is no wait before installing).
- Settings: `drvsetup.ini` next to the exe, or `drvinst.ini` if there is none (chapter 9). The keys used are `Source`, `ExtractFolder`, `DeleteExtracted`, `AutoInstall`,
  `RebootAfter`, `RebootSilent` and `Language`. The ini is only read, never saved.

**Differences from the C# version**

- **7-Zip is built in** (as in the C# version). The x86 build contains 32-bit 7-Zip 26.06 and the x64 build 64-bit 7-Zip; both run on XP.
  It looks first for `7z.exe` next to the exe, then an installed 7-Zip, then 7-Zip on PATH; otherwise it extracts the built-in 7-Zip to the temp folder (%TEMP%) the first time it is needed and deletes it
  at the end (a folder left by a forced exit is deleted on the next run). If the temp folder is not writable, packs without an index are skipped with `skipped: ... needs 7-Zip`.
- SDIO's `indexes\*.bin` indexes are not read. Make indexes with driverpack_creator's **Tools ▾ → Create indexes...**, or let 7-Zip read the packs directly.
- How it installs: on Vista and later the same way as `pnputil /add-driver /install`; on XP it copies the INF into the driver store and then updates the driver of each chosen device.
- Install failure causes (`setupapi:` lines) appear only on Vista and later. XP's `setupapi.log` is not read.

**Building it yourself**

Run `native\build.cmd` and the files are made in `native\bin\x86` and `native\bin\x64`. To make exes that run on XP,
add the XP tools to **Visual Studio 2022 Build Tools** (VS 2026 does not have this component).

```
vs_BuildTools.exe --add Microsoft.VisualStudio.Component.VC.v141.x86.x64 --add Microsoft.VisualStudio.Component.WinXP
```

If the build prints `Toolset: v141_xp ...`, it is for XP. If it prints `WARNING: XP toolset not installed`, the exe runs only on Windows 7 and later.

## 12. What's new

### 2026-12-20

- You can extract all SDIO packs into one WIM and, after updating SDIO, refresh only the changed packs (chapter 8, "SDIO base").
- Driver lists can be shared with others as exported files, and similar drivers are checked even when the source differs (chapter 7).
- Among the checked INFs, you can keep only what your PC or PC lists need (chapter 7).
- PC device lists can be saved for sharing without personal information (chapter 7).
- The license can be viewed in the programs (chapter 9, "About and licenses").
- The command-line tool `drvinst.exe` is now for development only and is no longer shipped. For unattended installs use `drvsetup.exe /auto` (chapter 5).
- The settings file drvsetup.exe creates is now named `drvsetup.ini`. An existing `drvinst.ini` is still used (chapter 9).

### 2026-12-17

- When opening or merging driver lists, a source with the same content at a different path is no longer treated as a different source (chapter 7).
- The Create driver pack window no longer reads packs at start. The **Load** button reads them, and the list is saved and opened right away at the next start if the source is the same (chapter 6).
  **Reload** in **Source ▾** became **Load**.
- `.exe.config` files now sit next to drvsetup.exe, driverpack_creator.exe and drvinst.exe (chapter 1). Reading lists is faster
  (all of SDIO, 52,758 INFs: the list appears in the driver pack window in 3.5–4.5 s instead of about 8 s).

### 2026-12-16

- `drvinst-gui.exe` was renamed to **`driverpack_creator.exe`**. Its settings are kept separately in `driverpack_creator.ini` (chapter 9).
- driverpack_creator.exe starts with the Create driver pack window, and the **Install drivers** button opens the install window separately (chapter 4).
- The **Tools ▾** menu moved from the install window to the Create driver pack window.
- **My packs**: packs you make carry a record (`drvpack.txt`), and can be compared with new versions in a source and rebuilt (chapter 6).
  When rebuilding under the same name fails, the original pack is not deleted.
  Packs picked with PC lists also store those lists, and are picked again with the PC lists when rebuilt.
- The install window shows the picked driver's INF file name and version (current version → pack version) under the device name.
- Recommended devices with no driver or running on Windows' own driver are shown with the new driver's product name (e.g. NVIDIA GeForce RTX 3060 Ti). The name Windows shows now appears when you hover. (Same in drvsetup and drvsetupxp.)
- While installing, the device being installed is highlighted, and progress shows at the bottom like `Installing (3/15): device name`. Installed devices disappear from the **Needs a driver** list, and failed devices stay in red with their code. When installing ends, it reports the numbers of successes and failures and the names of failed devices. Devices recommended again right after being installed are marked `Failed (code 5)`, `Not applied` (installed, but Windows keeps using the current driver) or `Applied after a restart`, and are not checked automatically (until the window closes). Extract all picks no devices, so it shows none of this. (Same in drvsetup and drvsetupxp.)

### 2026-12-15

**Installing (drvsetup.exe, drvinst.exe, driverpack_creator.exe)**

- **Built-in 7-Zip**: even on PCs without 7-Zip, `.7z`/`.wim` packs are read and only the needed drivers extracted.
  An installed 7-Zip is used first; only when there is none, the 7-Zip inside the exe is extracted once to the temp folder the first time it is needed.
  If even that fails, `.7z` is read with Windows' `tar.exe`.
  (Before, on PCs without 7-Zip no pack could be read, so drvsetup often closed right away with "no driver to install".)
- **Indexes look only at pack size**: indexes keep working after copying packs and the `indexes` folder to another PC or USB, which changes the modified time (chapter 8).
  Indexes are remade only when a pack's size changes.
- **Close without a window after scheduling a restart**: `RebootSilent=1` or `drvsetup.exe /rebootsilent`. It closes without the result window (Cancel button) and the restart goes ahead (chapter 5).
- **Install failure causes**: when an install fails, the failure code and error lines from `setupapi.dev.log` are added to the log (chapter 10).

**The C++ version for XP and Windows 7 (drvsetupxp.exe, chapter 11)**

- A new installer that runs from Windows XP to 11 without .NET. It only installs, and picks drivers by the same rules as the C# version.
- 7-Zip is built in too (32-bit 7-Zip 26.06 in the x86 build, 64-bit 7-Zip in the x64 build). Both run on XP.
- To build it yourself, use the XP tools (v141) of VS 2022 Build Tools. VS 2026 does not have them.

**The drvsetup.exe window (chapters 4 and 5)**

- A **Settings...** button chooses the source, Extract to, Delete after install, automatic install, automatic restart and the restart notice in one window.
- The device list shows only device and decision; **Advanced ▸** unfolds the picked driver and hardware ID columns and Extract all.
- Before an automatic install, a window lets you **Cancel** for 10 seconds by default (`AutoInstallDelay`).

**Temp folder cleanup (all programs)**

- Fixed `%TEMP%\drvinst_inf_*` and similar folders made while reading packs piling up instead of being deleted.
  The main cause was read-only files in packs (7-Zip keeps the read-only attribute when extracting).
- All temp folders of one run now live inside a single `%TEMP%\drvinst_run_*` and are deleted at the end.
  Folders left after force-closing the window or ending it in Task Manager are deleted on the next run.
  Folders left by older versions are deleted after a day.
- **Delete after install** (`DeleteExtracted=1`) now also deletes driver folders containing read-only files.
