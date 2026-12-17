---
title: PC 목록으로 나눠 만든 팩은 한 벌 통째로 다시 만든다
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 1, tokens: 38887 }
id: l-0a6f2662
scope: repo
status: active
src: agent
touches:
  - README.md
  - manual.ko.md
  - src/DriverPack.cs
  - src/MyPacks.cs
  - src/MyPacksForm.cs
  - src/PackForm.cs
  - src/DriverService.cs
  - src/Workbench.cs
---

## Decided
- 장치 종류별/원본 팩별로 나눠 만든 내 팩은 하나만 다시 만들지 않고 같은 벌 전체를 다시 만든다. PC 목록으로 새 소스에서 다시 고르면 모든 팩의 드라이버가 함께 골라지기 때문에, 조각 하나만 다시 만들면 다른 조각의 드라이버까지 들어간다.
- 기록(drvpack.txt)에 split=(1 장치 종류, 2 원본 팩)와 set=(벌 이름)을 적는다. 이 값이 없는 예전 기록은 파일 이름 규칙 `<set>_<SafeName(키)>`와 항목들의 원본 팩 이름(또는 장치 종류)이 하나로 같은지로 알아본다.
- 다시 만든 뒤 새 벌에 없는 예전 파일은 실패가 없을 때만 지울지 물어본다.

## Tried and ruled out
- 팩마다 하드웨어 ID가 겹치는 것만 남기는 방법: 새 소스에서는 가장 좋은 드라이버가 다른 원본 팩으로 옮겨 가기도 해서, 걸러 내면 빠지는 드라이버가 생긴다.

## Watch out
- 예전 로그의 "소스 INF 0개"는 손으로 고른 INF만 센 숫자였다. 모든 INF가 PC 목록으로 골라진 팩에서는 0이 정상이다.
- 사용자가 이름을 바꾼 파일은 한 벌로 알아보지 못한다.
- 다시 만들 때 벌 이름이 바뀌면 예전 파일이 지울 후보로 나온다.

In the code: MyPacks.cs ManifestText/ParseManifest(split=, set=), GuessSplit, SetOf, SourcePackName; MyPacksForm.cs Rebuild; PackForm.cs Rebuild(split, set), Make, DeleteStale; DriverPack.cs BuildDriverPack(split, set).
