# PackLoom User Manual

[한국어](manual.ko.md) · **English** · [README](README.en.md) · [Walkthrough: make your own driver packs from SDIO](guide.en.md)

PackLoom is the name of this set of programs. The executables are driverpack_creator.exe, drvsetup.exe, drvsetupxp.exe and drvcollect.exe.

A tool that picks **only the drivers that fit this PC's hardware** from driver folders or driver packs (.zip/.7z/.wim) and installs them, and that gathers just the drivers you need into your own driver pack.
It picks the one best driver for each device and installs it only when it is better than the current driver (the same rules as SDIO).
However, **disk drivers are never picked automatically.** Disks run on Windows' own driver, and the ones in packs are filter drivers such as write blockers; installing the wrong one can stop Windows from starting. If you need one, check it by hand in the install window. **A storage controller (SATA, NVMe, RAID) that works is not switched automatically either.** Packs hold drivers that fit controllers of many makers, and switching to one can freeze the PC or stop it from starting. A controller without a driver still gets one. **Extract all** skips these rules and adds every INF in the source, so use it with care.

## 1. The programs

| File | Use | Administrator rights |
|---|---|---|
| `drvsetup.exe` | Install-only program. Take only this to the PC you install on. | Asked for at start |
| `driverpack_creator.exe` | The full window: create driver packs (first window), install (**Install** button), indexes, device list management | Only for installing |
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
- The **Status** column in **drvsetup.exe** distinguishes new installs from driver changes. Failed installs appear in red.
  In driverpack_creator.exe's install window, red = problem device, blue = install recommended, gray = no matching driver in the source, or disabled.
- **Status** (driverpack_creator.exe's install window): this PC's current state. **OK** = works with an added driver, **Windows driver** = works with a driver that comes with Windows, **Not installed** = no driver, not working (code 28), **Disabled** = turned off in Device Manager (code 22).
- **Disks and working storage controllers are not checked in bulk.** Checking the list header or a device class row leaves them out. If you really need one, check that device by hand. Extract all extracts disks too.
- **No driver**: devices that are fine in Windows but have no driver, and for which the source has no matching driver either (extra functions of Bluetooth earphones, etc.). Usually you can leave them.
  Look under **No driver** in driverpack_creator.exe or select **No match** in drvsetup.exe.
  They are also in the log (including the `/auto` log), and drvsetupxp.exe shows them in the log and on the status line.
- Choose a device and press **Ctrl+C** to copy its name and hardware IDs.

**drvsetup.exe starts in Manage mode.**

Both modes show the CPU, RAM, GPU, free and total space on C:, and the Windows version. Hover for full model names and the OS build. SSD/HDD is inferred from the reported seek penalty. Unsupported disks show **Unknown**. Virtual disks and RAID may differ from the underlying media.

- Select a card to filter by **New install**, **Changes**, **Keep** or **No match**. Changes include both updates and replacements that are a better match. No match includes problem devices without a matching driver in the source.
- Switch between **Install targets**, **All devices** and **Problem devices**. Press Ctrl+F to search names and hardware IDs. Checked devices hidden by a filter are still included, so check the total on the Install button.
- Open **Selected device details** to see the driver and why it was picked. **Advanced ▸** reveals the INF, hardware ID and Extract all. Collapsing Advanced or entering Simple mode clears Extract all.
- **Simple mode** highlights the selection count and **Install drivers** button. Switching back to **Manage mode** keeps your ticks. **View install list** clears the search and returns to Install targets. Switching modes does not start installation.
- Use **Settings** to change the source, extraction folder, cleanup, automatic installation and restart options. **OK** saves the ini and searches again if the source changed.
- drvsetupxp.exe also switches between Manage mode and Simple mode. It uses native Windows controls and hides the list and log in Simple mode.

driverpack_creator.exe starts with the Create driver pack window, and the **Install** button at the top right opens this install window separately.
The install window looks like the driver pack window. It adds a device class list on the left, details of the chosen device on the right and **Search** (Ctrl+F),
and the **Source ▾** (Folder... / Pack file...) and **Extract to ▾** (Choose folder, Use the default folder, Delete after install) buttons at the top change them directly.
Click **Log ▸** at the bottom to open the log. The checkbox in the list header checks or clears every device shown (except disks).
Devices appear under device classes (bold rows) as in Device Manager. A class row's checkbox checks or clears every device in that class that has a driver to install (no class rows when one class is chosen on the left).
The sun/moon button switches between light and dark mode (drvsetup.exe has it too).
Choosing a source finds its drivers right away. When the window opens, it finds them by itself if the driver pack window has read that source before; for a new source click **Find drivers**.
Creating indexes, the SDIO base, merging packs and saving PC lists are not in this install window but in the driver pack window's **Tools ▾**, **Pack ▾** and **Lists ▾** menus (chapters 6 to 8).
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
  The wait is `AutoInstallDelay` (default 10 s, `0` installs right away), also changed in the **Settings** window.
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
  Each driver is written down as its install starts. If the PC froze during an install, the last line of the log is the driver being installed.
- **Restart**: with `/reboot:N` it schedules without a notice window and closes at once. Give N enough time for the following tasks to finish before the restart, or make the restart the last task.
- The 10-second wait before installing still applies. To remove it, write `AutoInstallDelay=0` in the ini. Clicking **Cancel** during the wait closes without installing.
- A driver that does not finish within 15 minutes counts as failed. drvsetup.exe moves on to the next driver, but at the second timeout it takes Windows' installer to be stuck and ends without installing the rest (restart the PC and run it again). drvsetupxp.exe ends like that at the first timeout.
- When Windows asks "Would you like to install this device software?" about a driver signed by its maker but not by Microsoft, `/auto` (and only `/auto`) clicks **Install** and notes it in the log. It clears "Always trust" first, so the maker is not added to the trusted publishers. The warning on Windows XP is not clicked.
- When Windows shows its red "can't verify the publisher of this driver software" window, `/auto` (and only `/auto`) answers by looking at the driver's files, and notes it in the log.
  - No signature file (`.cat`): **Install**.
  - A driver in which SDIO's pack replaced NVIDIA's setup files (`NvContainerSetup.exe`, `NvCplSetupInt.exe`) with a small program: **Install**, only when it is that known file (checked by SHA-256). The program has no signature, so use this only with SDIO packs you trust.
  - Any other driver with a signature file (changed after signing, or a signature Windows doesn't trust): **Don't install**.
- For those NVIDIA drivers with setup files replaced by SDIO, Windows installs only the driver, without the NVIDIA Control Panel and the Display Container service. So after the driver, the two NVIDIA `setup.exe` files unpacked in the pack are run silently. This happens without `/auto` too.
  - They run only with a valid NVIDIA signature, and the result is noted in the log. If they fail, the driver still counts as installed.
  - The service starts after a restart. They are not run when installing with `/all`, or on Windows XP.
- Drivers that Windows turns down at once without a window are not installed with `/auto` either (exit codes such as `-2146762496` and `-536870325`).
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

1. In **Source ▾**, choose the big source (e.g. SDIO's `drivers` folder). Without SDIO, open its developer's download page with **Source ▾ → Get SDIO driver packs (web)**.
   This reads the whole source and saves that list. Opening the window does not read the packs:
   at the next start, if the source is the same (the names and sizes of the packs, INFs and catalog files are unchanged), the saved list opens right away.
   If the source changed, nothing is read and the middle shows a **Read last source again** button. To read an open source again, click **Source ▾ → Read again**.
2. Choose the collected lists with **Add drivers ▾ → From a PC list folder... / From PC list files...**. Drivers are checked to fit each PC's Windows version.
   For the PC you are using, click **For this PC**; no list has to be saved.
3. Under **Selection ▾ → How to pick**, choose how to pick. Changing it later picks again at once for the same PCs; ticks and candidates you changed by hand stay.
   - Best one per device: the best by the same rules as installing (default)
   - Installed version: the version installed on that PC if the source has it, else the best
   - All matches: every INF that fits (several versions)
4. In the **PC devices** view in the middle, check the INF picked for each device and the candidates. To switch, choose the device and click another candidate on the right.
5. If you want drivers beyond the automatic picks, check them by hand in the **All INFs** view.
   Turning on **Hide classes the PCs lack** on the left hides classes the loaded PCs do not have (e.g. the INFs for Bluetooth or card readers if the PCs have none),
   so there is less to choose from. It only changes the view: the checks and the pack to make stay the same, and turning it off shows them again.
   - It can be turned on only after loading PC device lists. With only a driver list (`.drvsel`) imported, there is no PC information, so it stays off.
   - Drivers whose INF class differs from the actual device, such as APO components and keyboard filters, may be hidden too.
     That is why drivers already checked are always shown, whatever their class.

**③ Make the pack**: Click a card at the top (**All INFs**, **Selected INF**, **Target PCs**, **Unmatched**) to show that list in the middle. The **Summary** button hides or shows the cards. Open **Pack settings** to choose the format, compression, split and destination. **Estimate size** shows the unpacked size. Review each file in **Packs to make** before clicking **Create pack**.
  Compression depends on the format. `.7z` faster / **high compression** (default, the same settings as SDIO's packs with 512 MB blocks),
  `.wim` not compressed / XPRESS / **LZX** (default) / LZMS.
`.7z` compresses the way SDIO does and is the smallest. `.zip` is fast but can be several times bigger.
While it works, a small progress window at the bottom right shows the packs made, the ones being made, the time taken and an estimate of the time left. The time left is worked out from the unpacked size and appears once the first pack is made. Closing the progress window does not stop the job. Merging packs or folders, building indexes, a first reading of a source and opening a made pack show the same window. It does not appear for a job that ends within a second. A merge shows progress and the time left only in step 1 (unpacking); in step 2 (compressing) the bar just moves.

- **Merging lists**: with many device lists, merge them with **Merge and save** in **Lists ▾ → Manage PC lists (merge, delete)...**. Lists of the same model and the same Windows are merged into one file in the `merged` folder.
- **Merging packs**: in **Pack ▾ → Merge driver packs...**, choose two or more packs and the file to save.
  They are merged by driver folder (a folder with an INF): folders with the same content go in once, and when the path is the same but the content differs, both are kept as `<folder>~2`.
  **Pack ▾ → Merge driver folders...** makes one pack the same way from several driver folders (select with Ctrl or Shift+click).
  On the command line packs and folders can be mixed. Pack files (.7z/.zip/.wim) inside a folder are not added, so choose packs as packs.
  All packs are extracted and compressed again, so big packs take a lot of time and temporary space (on the drive of `%LOCALAPPDATA%`).
- **Picking by filter**: even without device lists, you can filter by OS, architecture, device class, provider and signature in the **All INFs** view and check drivers.
  **Ctrl+Shift+click** checks a range at once.
- **Drivers without a signature**: in the **All INFs** view, an INF with no signature file (catalog, `.cat`), or whose signature file names no Windows version, has **No signature** beside its name. Windows may refuse to install it.
  In the **PC devices** view, **Not signed for it** means the INF picked is not signed for that PC's Windows. Such an INF is picked when nothing better fits.
  The count is on the status line and in the result of making a pack, and the file names are in the log. They are only marked, not left out of the pack: uncheck them to leave them out. To see only such INFs, check **No signature** under **Signature** in **+ Filter**.
  Only the Windows versions written in the signature file are read. Whether the signature is genuine and whether it is Microsoft's are not checked.
- **Check for changed files**: when making a pack, driver files are compared with their signature file (`.cat`), and drivers changed after signing are reported. `/auto` does not install such drivers (chapter 5), so you know before handing the pack out.
  Turn it on or off with **Check for changed files** under **Pack settings** (on at first; the choice is saved). The count is in the result of making a pack, and the INFs with their changed files are in the log. They are only reported, not left out of the pack.
  - For a pack picked with PC lists, only the architectures of those PCs (x86, amd64, arm64) count. Without PC lists, an INF changed for only some of its architectures is just logged.
  - NVIDIA drivers whose setup files SDIO replaced are installed by `/auto`, so they are not counted, only logged.
  - Packs skipped as unchanged and merged packs or folders are not checked. Needs Windows 8 or later.

### Continuing from a made pack: updating it or adding drivers

Every `.7z`/`.zip`/`.wim` pack made in this window carries a `drvpack.txt` (date made, source, and for each INF its source path, version and device).
It has no effect on installing or on other programs. With this record, a pack made before can be opened again and changed.

1. Read the source to compare with (a new SDIO folder, for example), then choose the pack with **Pack ▾ → Open a made pack...** in the top bar.
   With no source read, the source the pack was made from is read, or the last source if that is gone. If you change the source later, the pack is compared again with the new one.
2. **Continuing pack** appears below the top bar, and the pack's drivers are ticked in the source now open.
   The **In the pack** view shows the version **In the pack** beside the **New version**. The buttons above the table filter by state.
   - **New version**: the source has a newer driver, which replaces it. For INFs picked by hand, only drivers for the same hardware IDs on the same architecture and Windows are taken.
   - **Added**: a driver for a device the pack had none for.
   - **Same**: the same version. Even when SDIO renames a pack in a new release, it is found by hardware ID.
   - **Older version**: the source has only an older version than the pack.
   - **Partly missing** / **Not in source**: the source lacks some or all of the devices the INF served. They are left out of the new pack.
   - **None**: neither the pack nor the source has a driver for the device.
3. To add drivers, add PC lists with **Add drivers ▾**, tick them under **All INFs**, or use **Add drivers ▾ → Add INF list**.
   The cards at the top, **Added**, **Version changed** and **To remove**, show those INFs with the version in the pack and the new version.
4. Click **Pack settings**, check what will be done, then click **Create pack**. It keeps the original name and asks only before replacing files. To use another name, set it with **Choose output...**. The pack is swapped in only when finished, so if making it fails, the original pack stays.

Click **Close** to stop. The ticks stay.

**Packs picked with PC lists**: the PC device lists used and the pick mode are in the pack too, so opening it picks again from the source with the same lists.
Candidates you switched by hand go back to the default rules when picked again.

**Split packs** (the `<name>_<key>` packs): opening one opens the whole set in the same folder. Making one pack alone would let the PC lists pick drivers that belong in other packs too.
The **Packs to make** view shows what happens to each pack before you start.
- **Create**: its contents changed, so it is made again.
- **Skipped**: its contents are the same, so it stays as it is. Only packs picked by hand from SDIO's own packs (`DP_name_number`) are skipped. Packs picked with PC lists are always made again.
  Files you changed yourself inside an unpacked SDIO pack folder (`DP_name_number`) are not noticed. Delete the made pack and make it again.
  Up to v0.9.5, packs made from unpacked folders lacked `.bin` (firmware), `.zip`, `.7z` and `.wim` files. Delete those packs and make them again too. Packs made from SDIO's `.7z` packs or the SDIO base (WIM) are fine.
- **Dropped**: an old pack not made this time (one SDIO renamed, for example). You are asked at the end whether to delete it.

**Size**: INFs picked by hand are replaced by the newest INF for each hardware ID, so when one INF becomes several, the pack can grow.
**Untick all and pick for PCs ▾**, on the right of the **Packs to make** view, picks afresh only the drivers the PC devices need.

**Packs without a record** open as if all their INFs were picked by hand. Making the pack again adds a record. Original packs inside the source folder are not opened.

The folder a pack was last opened from or made in is remembered as `MyPackFolder` in the ini.

## 7. Saving driver lists (.drvsel)

You can keep the INFs checked in the driver pack window as a list and check them again later.
Use **Add drivers ▾** to add PC lists (.drvlist) or INF lists (.drvsel). Use **Selection ▾** to change how drivers are picked or narrow the selection. Use **Lists ▾** to save lists or replace the current ticks.

- **Lists ▾ → Save as an INF list...**: saves under a name to `selections\<name>.drvsel`. It appears in Lists and Add drivers under **Open INF list ▸** and **Add INF list ▸**.
- **Lists ▾ → Export to a file... / Replace ticks from an INF list file...**: exchange lists with another PC or another person.
- **Lists ▾ → Open INF list (replaces the ticks) ▸**: clears the ticks and ticks the list's INFs.
- **Add drivers ▾ → Add INF list ▸**: keeps the ticks and ticks the list's INFs as well; the count newly ticked is shown. A list from another source is matched to this source without asking.
  The exported file holds each INF's version and hardware IDs, so similar drivers can be found even if the receiver's source differs. Source paths are not included.
  Versions of the program from before 2026-12-20 cannot open it.
- **INFs missing from the current source** are replaced with the newest driver that supports the same hardware IDs. A Windows 11-only driver does not replace one for Windows 10. One for a later Windows 10 build (for example 1809 and up instead of 1709) does.
  If there are only older versions, the older one is checked and the count is reported. The status line shows "unchanged, similar, not found" counts, and the log shows the replaced INFs.
- **Lists ▾ → Merge several INF lists...** (the ticks stay as they are): choose several `.drvsel` files to merge them into one without duplicates under a new name.
  It warns when the lists come from different sources. INF paths are relative to the source, so they only fit when the packs are the same.
  A source with the same content at a different path (a folder copied to another drive or USB, etc.) counts as the same source and gives no warning.
  Folders are the same source when the relative paths and sizes of the packs, INFs and catalog files in them are the same; pack files, when their names and sizes are the same.
  Both paths must exist on this PC to compare them.
- **Selection ▾ → Keep only what this PC needs**: keeps only the checked INFs that fit this PC's devices and unchecks the rest. Use it to take just your PC's drivers from a big list you received.
  **Keep only what PC lists need...** does the same with saved PC device lists (`.drvlist`). It follows **Selection ▾ → How to pick** (best one, etc.).
  Drivers whose (catalog) signature does not fit that PC's Windows are not kept. The count left out is on the status line and the file names in the log.
  To use one anyway, choose that device in the **PC devices** view and click that INF among the candidates on the right.
  Devices that run well on a driver that comes with Windows are not included. Devices with no matching INF appear in the **PC devices** view.
- Opening a list replaces the current checks with the list's contents. If the source the list was made from differs from the current one, you choose between **Select similar drivers** and **Load its source**.
  But if the list's INFs are in the source loaded now, it is treated as the same source at a different path and checked without asking.
  Even if an SDIO update changed some packs, it does not ask when the source the list was made from lacks those packs too. INFs not found are in the log.
  A saved list holds only paths, so if the source it was made from is not on this PC, it looks for the same path whose pack name differs only by date.
  A one-folder difference (e.g. the list was made from `F:\SDIO\drivers`, the current source is `F:\SDIO`) also counts as the same source.
  Opening a made pack works the same way, so comparing with the folder above or below the one the pack was made from still shows **Same**.

**To give a PC device list (`.drvlist`) to someone else**, use **Save this PC's list for sharing...** in **Lists ▾**. For a list already saved, choose it in **Manage PC lists**
and click **Save for sharing** to save it under a new name in the `shared` folder. The PC name, serial numbers, Bluetooth addresses and device names you gave (Bluetooth, phones, printers, etc.) are removed, and the drivers picked are the same.

## 8. Indexes for speed

Big packs take time to read. With an index, the list is read without opening the pack.

- **SDIO indexes**: SDIO's `indexes\*.bin` are used automatically. If they are elsewhere, set it in **Tools ▾ → SDIO index location...**.
- **Own indexes**: **Tools ▾ → Create indexes...**. Makes a `.drvidx` per pack, by default in `<source>\indexes`.
  Only packs whose size changed are redone. The modified time is ignored, so indexes keep working after copying the packs and the `indexes` folder to another PC or USB.
  If you replaced a pack with a different one of the same size, delete its `.drvidx` and load again.
- **Unpacked SDIO pack folders** (`DP_..._26111`) are also treated as one pack each and get an index per folder. When the names and sizes right under the folder change, they are read again.
  If you changed only something deeper, delete that folder's `.drvidx` and load again. Zips that drivers carry inside these folders are not treated as packs.
- A pack without an index is saved automatically to `%LOCALAPPDATA%\drvinst\indexes` once read, and is faster from then on.
- A source read in the driver pack window leaves a `source_<hash>.txt` (a hash of the source files' names and sizes) in the same folder,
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
- No administrator rights or mounting are needed. For all of SDIO the WIM is about 140 GB, and while making it the drive of the temp folder (usually C:) needs about 40 GB free. If that is short, it extracts on the drive holding the WIM.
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
| `MyPackFolder` | folder | The folder where opening and saving made packs starts |
| `CheckFiles` | 0 / 1 (default 1) | Check for files changed after signing when making a pack (driverpack_creator.exe, chapter 6) |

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

### Check for updates

**Tools ▾ › Check for updates** in driverpack_creator.exe checks GitHub for the latest version and shows the answer in a message box. If there is a newer one, **Open download page** in the box takes you there.
It checks only when you click it, and does not download or replace any file itself.

## 10. Troubleshooting

- **.7z/.wim packs cannot be read ("needs 7-Zip")**: the built-in 7-Zip could not be extracted to the temp folder (%TEMP%). Check that the temp folder is writable, or install 7-Zip.
- **It says there is no matching driver for a device**: choose the device, copy its hardware IDs with Ctrl+C, and check whether the source has that ID.
  If it does but is still not picked, try installing with **Extract all** (`/all`).
- **It says "keep the current driver" but you want to change it**: drivers that are only newer by date are not installed (SDIO's default). If you want it, check that device by hand.
- **A driver install fails**: look at the `setupapi:` lines under that INF in the log. They copy the failure code and error lines (`!!!`) Windows left in
  `C:\Windows\INF\setupapi.dev.log` (e.g. signature or catalog problems, access denied, low disk space).
- **The status line says "Something unexpected went wrong"**: this is a bug in the program. If what you were doing has stopped, restart the program.
  Click **Log ▸** and copy the text from "Unexpected error:" on; sending it helps to get it fixed. It is lost when the program closes.
- **The Install button is off**: you are not administrator. Click **Restart as administrator**.
- **The Extract to folder keeps growing**: by default extracted drivers are kept. Check **Delete after install** or set `DeleteExtracted=1`.
- **You want to stop a scheduled restart**: `shutdown /a` in a command window.
- **`drvinst_*` folders are left in `%LOCALAPPDATA%` or `%TEMP%`**: they are deleted automatically the next time packs are read. Folders of running programs are not touched.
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
  As in drvsetup.exe, devices appear one per line under device class rows (checking a class row = the whole class), with the columns device, decision, current version, selected version and picked driver.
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

### 2026-12-30 (v0.9.12)

- Fixed the drvsetup.exe window going "Not responding" in the middle of an install, so that `/auto` never ended. It happened at some window heights, when installed devices left the list and its scroll bar went away (v0.9.7 to v0.9.11).
- driverpack_creator.exe now has **Tools ▾ › Check for updates** (chapter 9).
- **Source ▾ → Get SDIO driver packs (web)** opens SDIO's download page (chapter 6).

### 2026-12-30 (v0.9.11)

- When something unexpected goes wrong in the driver pack or install window, the status line says so with a red dot and the details go to the log, instead of a .NET error box (chapter 10).
- Making a pack now reports drivers whose files were changed after signing, which `/auto` will not install. Turn it off with **Check for changed files** under **Pack settings** (chapter 6).
- The folder for temporary files moved from `%TEMP%` to `%LOCALAPPDATA%\drvinst_run_*`. Windows' automatic disk cleanup deletes files with old dates from `%TEMP%`, so driver files could go missing while a pack was being made. On a PC whose `%TEMP%` was moved elsewhere, that folder is still used.
- If unpacked files are deleted while a pack is being made or merged, it is now reported as failed instead of leaving a pack with files missing.

### 2026-12-28

- A storage controller that works is no longer switched automatically. It could be switched to another maker's SATA driver, which can freeze the PC or stop it from starting. If you need to, check it by hand in the install window (chapter 1).
- With `/auto`, a program left running by a driver could defeat the 15-minute limit and make the install wait forever. Fixed (chapter 5).
- The log now records each driver as its install starts and ends, so after a freeze you can tell which driver it was (chapter 5).
- With `/auto`, once two drivers have passed the 15-minute limit, the rest are not installed. Before, every remaining driver could wait 15 minutes (chapter 5).
- With `/auto`, Windows' question about a driver's publisher is answered with **Install** automatically. Before, nobody was there to answer and the driver was not installed (chapter 5).
- The driver pack window marks INFs without a signature with **No signature**, and devices whose INF is not signed for the PC's Windows with **Not signed for it**, and shows how many there are (chapter 6).
- **+ Filter** in the driver pack window now has **Signature**, so you can see only the INFs without one (chapter 6).
- When Windows shows its red "can't verify the publisher" window, `/auto` answers by looking at the driver's files. It installs the NVIDIA drivers whose setup files SDIO replaced, and refuses other drivers changed after signing. v0.9.9 clicked **Install** for changed drivers too (chapter 5).
- With those NVIDIA drivers, the NVIDIA Control Panel and the Display Container service, which used to be left out, are now installed too (chapter 5).

### 2026-12-27

- The driver pack window's menus are now **Source ▾**, **Pack ▾**, **Add drivers ▾**, **Selection ▾**, **Lists ▾** and **Tools ▾** (chapters 6 and 7). **Pick for PCs ▾** and **INF lists ▾** are gone. Adding ticks from lists is under **Add drivers ▾**; saving lists and replacing the ticks are under **Lists ▾**.
- Merging packs is under **Pack ▾**, and the **Install** button at the top right opens the install window.
- Cards at the top count all INFs, selected INFs, target PCs and unmatched devices, and clicking one shows its list. With a made pack open they show what is added, changed in version and to be removed (chapter 6).
- The format, compression, split and destination are all set under **Pack settings**, where you check the packs to make before clicking **Create pack**. **Estimate size** shows the unpacked size (chapter 6).
- drvsetup.exe now shows the PC's specs, cards by status, and the current and selected versions, and has a **Simple mode**. drvsetupxp.exe can switch to Simple mode too (chapter 4).

### 2026-12-24

- The driver pack window's menus are now **Pick for PCs ▾** (PCs and PC lists) and **INF lists ▾** (the ticks as lists). **Ticks ▾** and **Lists ▾** are gone.
- **Pick for PCs ▾ → For this PC** picks right away without saving a list first (chapter 6).
- Changing how to pick picks again at once for the PCs already picked for. Ticks you changed by hand stay (chapter 6).
- **Load** became **Source ▾ → Read again**, and until a source is read the middle shows buttons to choose one.
- The **My packs** window is gone. Instead, **Open a made pack...** continues a pack in the driver pack window. It shows the version in the pack beside the new one, and for a split set which packs will be made or skipped (chapter 6).
  Checking and rebuilding many packs at once and **+ Create record** are gone too. Packs without a record can be opened as they are.
- The install window finds drivers by itself when it opens if the driver pack window has read that source before (chapter 4).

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
