---
title: "Driver pack groups device classes by ClassGuid, labelled with the PC's class description"
author: Zerojinny
date: 2026-12-11
branch: master
cost: { minutes: 8, tokens: 427290 }
id: l-91174b48
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverPack.cs
  - src/PackForm.cs
---

## Decided
The driver pack list groups device classes the way Device Manager does: by the INF's ClassGuid (or, without one, the GUID its Class name is registered under on this PC), shown as the class description Windows gives for that GUID. Before, it grouped by the Class name string, so Media/MEDIA/Sound-style spellings and Class/ClassGuid mismatches split or merged groups differently from Device Manager. A class this PC has not registered keeps the INF's Class name.

## Watch out
The description is whatever this PC's MUI resources say; on the 26300 build the Net class comes back as "Network adapters" in English even through SetupDiGetClassPropertyW and SHLoadIndirectString, so that is not a bug in the lookup. Labels (and per-class split file names) therefore differ between PCs with different languages.

In the code: DriverPack.cs ClassName/LookupClass (SetupDiClassGuidsFromName, SetupDiGetClassDescription, cached per guid|name); over the SDIO packs: 51,523 INFs, 477 groups.
