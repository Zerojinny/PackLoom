---
title: "SDIO 팩은 SDIO 색인을 읽되, 색인이 해석 못 한 INF는 팩에서 보충한다"
author: Zerojinny
date: 2026-12-10
branch: master
cost: { minutes: 9, tokens: 84552 }
id: l-55abe6be
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverService.cs
  - src/MainForm.cs
  - src/Program.cs
---

## Decided
- 사용자 요청: SDIO 팩(.7z)은 SDIO가 만든 indexes\<팩이름>.bin을 읽어 팩을 열지 않고 후보를 만든다. 찾는 곳: 팩 옆 indexes\, 상위 ..\indexes\.
- 형식(indexing.cpp saveindex): "SDW" + int 0x205(0x204도 동일) + LZMA-alone(7-Zip `e`로 풂, exit 1 경고는 무시) 또는 비압축 본문. 배열마다 int bytes, int count, raw: inffile 132B(infpath, inffilename, fields[11], cats[11]=OSAttr, Version d,m,y,v1..v4), manufacturer 16B(inffile, name, sections=문자열풀 안의 int 배열 [base, deco1..], n), model 24B(manufacturer, sect_pos, desc, install, install_picked, feature), HWID 12B(model, inf_pos, id), 문자열 풀. 구조 크기가 안 맞으면 null → 팩 직접 읽기.

## Watch out
- SDIO 색인은 불완전하다: SDIO가 해석 못 한 INF는 fields 전부 0, manufacturer 없음으로 남는다(DP_Sound_Intel 289개 중 237개, IntelSSTAPO·logi_lamparray 같은 UTF-16 INF). 색인만 믿으면 후보가 빠진다(처음 49초 실행에서 Intel SST, Logitech, Realtek LAN, CSR 후보 누락). 그래서 그런 INF만 7z @목록으로 골라 풀어 직접 읽는다 → 결과가 직접 읽기와 같고 534초 → 102초.
- 7-Zip은 LZMA-alone 파일을 만들지 못한다("구현되지 않았습니다"). selftest는 비압축 본문 색인을 쓴다.
- 동점(같은 날짜·버전)인 동일 드라이버(AMDInterface 10x64/11x64)는 색인/직접 읽기에서 고르는 순서가 다를 수 있다.

In the code: src/DriverService.cs FindSdioIndex, ReadSdioIndex, ParseSdioIndex, ListMatchingInfsPicked, TestSdioIndexBody; HwidSet.PickCatalog/RankOf/SetOsAttr/Has.
