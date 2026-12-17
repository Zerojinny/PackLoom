---
title: "기록 없이 만든 팩에도 나중에 기록을 넣을 수 있고, 소스 경로를 몰라도 새 버전 확인이 된다"
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 16, tokens: 115104 }
id: l-28f3716e
scope: repo
status: active
src: agent
touches:
  - README.md
  - manual.ko.md
  - src/MyPacks.cs
  - src/MyPacksForm.cs
  - CLAUDE.md
  - src/MainForm.cs
  - src/Workbench.cs
  - src/DriverPack.cs
  - src/DriverService.cs
  - src/PackForm.cs
---

## Decided
- 사용자 요청: 기록(drvpack.txt)이 생기기 전에 만든 팩에도 기록을 넣는다. 내 팩 관리 위 막대의 "기록 만들기..."로 팩을 고르고, 소스를 물은 뒤(비교할 소스, 없으면 마지막 소스; [아니요]는 소스 없이) 팩 안 INF로 기록을 만든다.
- 소스 경로는 소스 INF마다 PackPathOf(빌드가 팩 안에 두는 경로)를 만들어 팩 안 경로와 맞춰 찾는다. 못 찾으면 팩 안 경로를 그대로 둔다. 새 버전 확인(CheckPack)은 하드웨어 ID로 짝을 찾으므로(라이브러리 INF는 파일 이름과 버전) 이래도 동작한다. 하나도 못 찾으면 source=를 비운다.
- 만든 날은 팩 파일 수정 시각. PC 목록은 알 수 없어 넣지 않는다: 다시 만들기는 모든 INF를 손으로 체크한 것처럼 다룬다.
- 기록을 넣으면 팩 크기가 바뀌어 색인 캐시가 무효가 되므로, 같은 레코드로 캐시를 다시 쓴다(기록은 INF가 아님).

## Tried and ruled out
- 소스 폴더 안의 팩에도 넣게 두는 것: SDIO 원본 팩을 실수로 고르면 원본이 바뀌고 SDIO 색인(.bin)과 크기가 어긋난다. 소스 폴더 안의 팩은 거부한다.

## Watch out
- drvpack.txt는 폴더에 따로 생기는 파일이 아니라 각 팩 안 맨 위에 들어간다. "기록이 안 생겼다"는 문의는 대개 탐색기로 폴더를 본 것이거나, 내 팩 관리가 ini의 MyPackFolder(다른 폴더)를 연 경우였다.
- SDIO 원본 팩 자체에 기록을 넣으면 소스에서 0개를 찾는 게 정상이다(경로에 팩 이름 폴더가 없음).

In the code: src/MyPacks.cs AddRecord (ManifestText에 created 매개변수 추가), src/MyPacksForm.cs AddRecords, selftest는 TestMyPack의 "added record".
