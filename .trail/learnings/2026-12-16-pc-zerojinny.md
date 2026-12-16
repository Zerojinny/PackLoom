---
title: "내 팩을 다시 만들 때 PC 목록으로 고른 드라이버는 목록으로 다시 고른다"
author: Zerojinny
date: 2026-12-16
branch: master
cost: { minutes: 15, tokens: 178095 }
id: l-77503df4
scope: repo
status: active
src: agent
touches:
  - src/MainForm.cs
  - README.md
  - manual.ko.md
  - src/DriverPack.cs
  - src/MyPacks.cs
  - src/MyPacksForm.cs
  - src/PackForm.cs
  - build.cmd
  - src/DriverService.cs
---

## Decided
PC 장치 목록으로 고른 팩에는 그 목록(drvpack.pcs\pcN.drvlist)과 고른 방식을 넣는다. drvpack.txt에는 pclists=, pickmode=를 적고, PC 목록으로 고른 INF 줄 끝에 pc 표시를 붙인다.
다시 만들 때 pc INF는 새 버전 확인 결과를 쓰지 않고, 꺼낸 목록으로 새 소스에서 같은 방식으로 다시 고른다. 손으로 체크한 INF만 새 버전 확인 결과를 따른다. 장치마다 고르는 규칙(SDIO 규칙, 설치된 버전 등)을 그대로 쓰기 위해서다.
드라이버팩 창에서는 드라이버 목록 체크(OpenSelection)를 먼저 하고 PC 목록 고르기(PickForPcs)를 나중에 한다. 앞의 것은 체크를 통째로 바꾸고 뒤의 것은 더하기 때문이다. LoadList의 _pendingSel → _pendingPcs 순서가 이것이다.

In the code: src/MyPacks.cs (PackPcs, AddManifest, ExtractPcLists), src/MyPacksForm.cs Rebuild, src/PackForm.cs Rebuild/_pcPaths/_pcMode.

## Watch out
PC 장치 화면에서 후보를 직접 바꾼 것은 다시 고를 때 기본 규칙으로 돌아간다.
여러 방식으로 고른 경우 마지막 방식만 저장된다.
SaveDeviceList는 폴더를 만들지 않으므로 drvpack.pcs 폴더를 먼저 만들어야 한다.
