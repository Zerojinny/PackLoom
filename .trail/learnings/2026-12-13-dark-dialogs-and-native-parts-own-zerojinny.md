---
title: "Dark dialogs and native parts: own message box, Explorer folder picker, forced app dark mode"
author: Zerojinny
date: 2026-12-13
branch: master
cost: { minutes: 9, tokens: 124329 }
id: l-9214a5e3
scope: repo
status: active
replaces: l-df6df8d5
src: agent
touches:
  - src/Theme.cs
  - src/MainForm.cs
---

## Decided
- Every MessageBox is Dark.Message (a themed form with the same signature); every FolderBrowserDialog is Dark.PickFolder (IFileOpenDialog with FOS_PICKFOLDERS), which follows Windows' dark mode. The .NET Framework FolderBrowserDialog is the old tree dialog and stays light.
- GuiProgram calls Dark.AppMode (uxtheme #135 SetPreferredAppMode(ForceDark) + #136 FlushMenuThemes) so native menus, tooltips and edit boxes are dark. Combo boxes and themed lists also get uxtheme #133 AllowDarkModeForWindow before SetWindowTheme. All in try/catch: undocumented ordinals.
- Filter lists are DarkCheckedListBox: CheckedListBox is owner-drawn internally, so overriding OnDrawItem replaces the light check glyph.
- Multiline text boxes (logs) take DarkMode_Explorer for dark scroll bars; single-line ones keep DarkMode_CFD (a read-only one ignores ForeColor otherwise).
## Watch out
- In PowerShell screenshot tests call [Windows.Forms.Application]::EnableVisualStyles() and Dark.AppMode first, like the app does. Without visual styles the combo arrow comes out as a classic light 3D button and looks like a theming bug; the combo "dark arrow" check of the earlier commit was taken that way and was in fact light.
- Read pixel values from the saved PNG (Bitmap.GetPixel) when a capture looks off; the image preview showed a dark log box as white.
- In the folder picker under a PowerShell test the bottom labels (Folder:, Select Folder) were English; the app's own UI language decides them.
In the code: src/Theme.cs (AppMode, Message, PickFolder, DarkWindow, DarkCheckedListBox), GuiProgram in src/MainForm.cs.
