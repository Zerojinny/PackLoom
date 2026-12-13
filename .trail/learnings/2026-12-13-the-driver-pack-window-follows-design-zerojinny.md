---
title: "The driver pack window follows design F: devices with their chosen INF, ranked candidates and why"
author: Zerojinny
date: 2026-12-13
branch: master
cost: { minutes: 20, tokens: 205893 }
id: l-9fe39f85
scope: repo
status: active
src: agent
touches:
  - src/PackForm.cs
  - src/Theme.cs
  - src/DriverPack.cs
---

## Decided
- The user picked UI design F (inspector) from the second set of mock-ups (D Swiss light, E coverage console, F inspector). The pack window is: menu buttons on top (source, PC lists, pick mode, filters) with a search box; device classes on the left; a "PC 장치 / 모든 INF" switch in the center; the selected INF with "왜 이것인가" and the log on the right.
- PickForPcs takes an optional report (List<DevicePick>): per distinct device, every matching INF ranked best first with the matched ID, and which one it took. The window lists one row per Windows + hardware IDs (as the log counts devices), so the same device with another installed driver version is not listed twice.
- Ranking ties are broken by record order, because the pick keeps the first of equals: otherwise the chosen INF showed as rank 11 of equals.
- The class filter list moved from the filter lists to the left class list; OS, architecture and provider stay in the "조건" drop-down.
- The theme colours stay the app's (amber accent), not the mock-up's blue, so all windows still match.
## Tried and ruled out
- Hiding the PC device panel when the form is built and showing it later: its window (and its ListView's native items) was destroyed under WinForms after the next message pump; the list showed nothing and Items[i] all returned item 0. Both views now stay visible and the shown one is brought to the front.
## Watch out
- The class list means INF classes in the INF view and device classes in the PC view; ApplyFilter ignores it in the PC view.
- In PowerShell, Select-Object -First on a script's output ends it early with exit code 255; that is not a crash.
In the code: src/PackForm.cs (SetView, RefreshNav, FillDevices, FillCandidates, ShowInspector, UseSelectedCandidate), src/DriverPack.cs (DevicePick, PickCandidate, PickForPcs report). Regression script scratch: packclearF.ps1.
