# Walkthrough: make your own driver packs from SDIO

[한국어](guide.ko.md) · **English** · [User manual](manual.en.md) · [README](README.en.md)

SDIO (Snappy Driver Installer Origin) driver packs hold drivers for every PC, tens of GB in all.
With PackLoom's `driverpack_creator.exe` you can pick **just the drivers your PC, or your PCs, need** and make small driver packs from them.
This page walks through it step by step, with screenshots.

> **You don't have to do it all yourself.** PC device lists (`.drvlist`) and INF lists (`.drvsel`) are small files you can share.
> With just a device list you can make a pack for a PC without going to it, and with an INF list someone else picked you can make the same pack from your own SDIO without picking again.
> Even if the receiver's SDIO release differs, the same or similar drivers are found. See [section 4](#4-share-device-lists-and-inf-lists).

1. [Before you start](#before-you-start)
2. [Load the SDIO drivers](#1-load-the-sdio-drivers)
3. [A pack for this PC](#2-a-pack-for-this-pc)
4. [A pack for many PCs](#3-a-pack-for-many-pcs)
5. [Share device lists and INF lists](#4-share-device-lists-and-inf-lists)
6. [Split packs](#5-split-packs)
7. [After an SDIO update: rebuild your packs](#6-after-an-sdio-update-rebuild-your-packs)
8. [Faster: the SDIO base](#7-faster-the-sdio-base)

## Before you start

- **PackLoom**: download the zip from [Releases](https://github.com/Zerojinny/PackLoom/releases) and unpack it.
  Keep `driverpack_creator.exe` and `driverpack_creator.exe.config` in the same folder (without the .config, reading a big source is about 2 times slower).
- **SDIO**: download it from the [SDIO site](https://www.snappy-driver-installer.org/), run it, and download the driver packs. **Source ▾ → Get SDIO driver packs (web)** in the driver pack window opens a download page too.
  Packs such as `DP_LAN_Intel_26111.7z` then appear in the `drivers` folder inside the SDIO folder. This page calls it `C:\SDIO\drivers`.
- You don't need to install 7-Zip. It is built into PackLoom.

## 1. Load the SDIO drivers

1. Run `driverpack_creator.exe`. Its first window is the Create driver pack window.
2. In the top bar, choose **Source ▾ → Folder...** (or **Choose folder** in the middle) and pick `C:\SDIO\drivers`.
3. It reads the INF list of every SDIO pack right away.
   The first time takes a few minutes (about 4 minutes for 110 packs). The list is saved, so the next time it opens at once if the packs haven't changed.

![The Create driver pack window with SDIO loaded](docs/guide/en-01-loaded.png)

The window has four parts.

- **Device class on the left**: drivers grouped by class, as in Device Manager. Click a class to show only its INFs in the middle. The numbers are "selected/all".
- **The list in the middle**: **All INFs** shows every INF in the source. **PC devices** shows the devices picked with PC lists (section 2). The INFs you tick go into the pack.
- **The right panel**: details of the selected line (version, supported Windows, path in the pack).
- Click a card at the top (**All INFs**, **Selected INF**, **Target PCs**, **Unmatched**) to show that list in the middle. The **Summary** button hides or shows the cards. Open **Pack settings** to choose the format, compression, split and destination. **Estimate size** shows the unpacked size. With **Check for changed files** on, it reports drivers changed after signing, which `/auto` will not install. Review each file in **Packs to make** before clicking **Create pack**.

> You can make a pack by ticking INFs by hand in All INFs. But SDIO has over 50,000 INFs, so they are usually picked automatically from a PC's device list, as in the next section.

## 2. A pack for this PC

Make a pack to use when you reinstall this PC.

1. Choose **Add drivers ▾ → For this PC**.
   To ask someone else to make the pack, save a list with **Lists ▾ → Save this PC's list for sharing...** and send it (section 4).
2. The middle switches to the **PC devices** view, and the INF picked for each device is ticked.

![Picked with this PC's device list](docs/guide/en-02-this-pc.png)

- **How to pick** in **Selection ▾** sets the rule. Changing it picks again at once; ticks you changed by hand stay.
  - **Best one per device** (default): the one best driver for each device, by the same rules as installing
  - **Installed**: the version installed on that PC now if the source has it, otherwise the best one
  - **All matches**: every matching driver (several versions)
- Click a device to see its **Candidate INFs** on the right, best first. Click another candidate to use it instead. **Reason** says why the first one was picked.
- A class number in red (for example 5/6 for network adapters) means a device the source has no driver for.
  In this example, 16 of 17 devices have a match. Click **Unmatched** to see the remaining device. Devices that work with Windows' own drivers are not in the list.

3. In **Pack settings**, check .7z, high compression and One file, then click **Create pack**.
4. Name the file to save (for example `MyPC.7z`) and the pack is made. A box with the time it took appears at the end.

You can use the pack as the source of `drvsetup.exe`, or unpack it and install from Device Manager. A `.7z` pack also works in SDIO when you put it in SDIO's `drivers` folder.

## 3. A pack for many PCs

With many PCs, such as a computer lab, collect only each PC's device list, then pick the drivers all those PCs need at once.

1. **Collect the device lists**: run `drvcollect.exe` on each PC to gather their device lists in one folder.
   A shared folder, FTP, or a USB drive all work. See [user manual section 6](manual.en.md#6-making-a-driver-pack-for-several-pcs) for how.
2. Choose **Add drivers ▾ → From a PC list folder...** and pick that folder.
3. In the example below, 103 of 105 devices across 12 PCs have a match. The same device on many PCs is shown as one line and picked once.

![Picked with the lists of 12 PCs](docs/guide/en-03-pcs.png)

- `4/12` in the **PC** column means 4 of the 12 PCs have this device.
- **Target** on the right shows the Windows version of the PCs with that device. Drivers are picked to run on each PC's Windows.
  (The device classes in this screenshot are in Korean because the lists were collected on Korean Windows.)
- To add more drivers, tick them by hand in the **All INFs** view.
  Turn on **Hide classes the PCs lack** at the bottom left to hide classes these PCs don't have, so there is less to look through.
- Save what you ticked with **Lists ▾ → Save as an INF list...** and open it again later.

You can share the selection you picked and fine-tuned with others through **Lists ▾ → Export to a file...** (section 4).

Then click **Pack settings** and **Create pack** as in section 2. The PC lists go into the pack too, so a later rebuild (section 6) picks again for the same PCs.

## 4. Share device lists and INF lists

Apart from SDIO, making a pack takes only two small files. You can send them by email or chat, so **the person who needs a pack and the person who makes it don't have to be the same.**

| File | What it holds | Size | What the receiver does |
|---|---|---|---|
| PC device list `.drvlist` | One PC's devices and current drivers | about 12 KB per PC | **Add drivers ▾ → From PC list files...** |
| INF list `.drvsel` | The selected INFs' versions and hardware IDs | about 800 KB for 1,000-odd INFs | **Lists ▾ → Replace ticks from an INF list file...** |

**Share device lists**: make a pack for a PC without going to it, and without SDIO on that PC.

- The person who needs the pack: in `driverpack_creator.exe`, save with **Lists ▾ → Save this PC's list for sharing...** and send it.
  For many PCs, pick the lists collected with `drvcollect.exe` in **Lists ▾ → Manage PC lists (merge, delete)...** and click **Save for sharing**; they are saved for sharing in the `shared` folder.
- A list saved for sharing leaves out the PC name, serial numbers, Bluetooth addresses, and names people gave their devices (Bluetooth, phones, printers and so on). The drivers picked are the same.
- The person who makes the pack: pick with the list as in section 2 or 3, make the pack, and send it back.

**Share INF lists**: a list one person picked from device lists and fine-tuned by hand can be used by others as it is. Another school or a colleague with the same models takes it and makes the same pack from their own SDIO, without picking again.

- The sender: when the selection is done, save it with **Lists ▾ → Export to a file...** and send it.
- The receiver: load SDIO as in section 1, then open it with **Lists ▾ → Replace ticks from an INF list file...**. Then click **Pack settings** and **Create pack**.
- The exported file holds each INF's version and hardware IDs, not source paths, so it works even if the receiver's SDIO release differs.
  The same INF is ticked if it is there; otherwise the newest driver that supports the same hardware IDs (a Windows 11-only driver does not replace one for Windows 10).
  The status line shows "INFs in the list: n, as they are: n, similar: n, not found: n", and the log lists the replaced INFs.
- If a list you got is big, keep only what you need with **Selection ▾ → Keep only what this PC needs** or **Keep only what PC lists need...**.
- Combine lists from several people into one with **Lists ▾ → Merge several INF lists...**, or add them to the ticks one by one with **Add drivers ▾ → Add INF list file...**.
- PackLoom 0.9.0 or later can open them (programs from before 2026-12-20 can't).

See [user manual section 7](manual.en.md#7-saving-driver-lists-drvsel) for details.

## 5. Split packs

If one pack is too big, or you want to rebuild only what changed after an SDIO update, split the pack.

Click **Pack settings** and choose a method under **Split**.

![Preview of 37 files with Split by source pack](docs/guide/en-04-bar.png)

| Pack settings | What it does |
|---|---|
| **One file** | One pack (default). |
| **Split by device class** | One pack per device class, such as `drivers_Network adapters.7z` |
| **Split by source pack** | One pack per SDIO pack, such as `drivers_DP_LAN_Intel_26111.7z` |
| `.7z` / `.zip` / `.wim` | The pack's file type. `.7z` is the smallest and SDIO can read it (recommended). |
| **faster** / **high compression** | The `.7z` compression level. High compression (default) is the same setting as SDIO's packs. |

With SDIO as the source, **Split by source pack** is recommended.
When you rebuild after an SDIO update, a pack made from an SDIO pack whose version hasn't changed, with the same drivers, is skipped instead of compressed again, which is much faster.

Click **Create pack** and give a name (for example `drivers`); the packs are named with `_<class or source pack name>` after it.
Packs are made 4 at a time, biggest first.

## 6. After an SDIO update: rebuild your packs

An SDIO update brings new driver versions. Open a pack you made before, compare it with the new versions, and make it again.
This works because a pack made with PackLoom carries a record (`drvpack.txt`) of which drivers it took and from where.

1. Run SDIO and update its driver packs.
2. In the driver pack window, read the updated SDIO with **Source ▾ → Read again**.
3. Click **Pack ▾ → Open a made pack...** in the top bar and choose the pack. For split packs, choosing one opens the whole set.
4. In the **In the pack** table, check the version **In the pack** against the **New version**.
   - Click the cards **Added**, **Version changed** or **To remove** at the top to see just those INFs.
   - A driver **Not in source** is left out of the new pack.
   - A pack made with PC lists is picked again with the same PC lists. To add drivers, add PC lists with **Add drivers ▾**.
   - For split packs, the **Packs to make** view shows which packs will be made and which skipped.

In the example below, adding two INFs means only 2 of the 58 packs need rebuilding. The other 56 are skipped.

![A split set opened in the Packs to make view](docs/guide/en-05-made.png)

5. Click **Pack settings**, check what will be done, then click **Create pack**. The packs are made again under their original names, after asking before it replaces files.
   You are asked at the end whether to delete old packs not made this time (for example ones SDIO renamed).

## 7. Faster: the SDIO base

SDIO packs are solidly compressed, so taking even a few drivers out means unpacking most of the pack. Most of the time spent making a pack goes into unpacking.
The **SDIO base** is every SDIO pack unpacked into one `.wim` file. With this WIM as the source, almost no time goes into unpacking.

1. In the driver pack window, open **Tools ▾ → Make/update SDIO base...**.
2. Set **SDIO folder** to `C:\SDIO\drivers` and **Base WIM file** to the WIM to make (for example `C:\temp\SDIO.wim`).
3. Click **Create**. The first time takes long, because every pack must be unpacked, and it needs a lot of free space (141.6 GB for the WIM in this example).
4. When it is done, click **Open as source**. The driver pack window's source becomes this WIM. From there, everything is as in section 1.

![The SDIO base window](docs/guide/en-06-base.png)

After an SDIO update, open this window again and click **Update**. Only new and changed packs are put in again.
When the WIM matches the SDIO folder, it says "Up to date" as above, and **Update** can't be clicked.
Turn on **Also remove packs that the SDIO folder no longer has** to take old packs that SDIO deleted out of the WIM as well.

Use this WIM as the source when you open a made pack too, so making it again is faster.

## More

- Installing from your packs: [user manual sections 3–4](manual.en.md#3-quick-start-install-drivers-on-this-pc)
- Unattended install and automatic restart: [user manual section 5](manual.en.md#5-unattended-install-and-automatic-restart)
- Saving and sharing driver lists (.drvsel): [user manual section 7](manual.en.md#7-saving-driver-lists-drvsel)
- Installing on XP and Windows 7 PCs: [user manual section 11](manual.en.md#11-the-c-version-for-xp-and-windows-7-drvsetupxpexe)
