---
title: "경로만 다르고 내용이 같은 소스에서 만든 드라이버 목록은 같은 소스로 본다"
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 24, tokens: 37201 }
id: l-aaaea319
scope: repo
status: active
src: agent
touches:
  - README.md
  - manual.ko.md
  - src/DriverPack.cs
  - src/DriverService.cs
  - src/PackForm.cs
  - build.cmd
  - src/app.config
---

## Decided
드라이버 목록(.drvsel)의 INF 경로는 소스 기준의 상대 경로다(팩.7z|폴더/x.inf). 그래서 소스를 다른 드라이브나 USB로 복사하거나 옮겨도 목록이 그대로 맞는다. 사용자가 지적한 대로, 소스 경로 문자열만 비교하면 같은 팩인데도 다른 소스로 묻고 경고했다. 그래서 내용으로 판단한다.
- 목록을 열 때: 목록의 INF가 지금 불러온 소스에 모두 있으면 묻지 않고 체크한다. 그 소스에서 똑같이 체크되는지를 직접 확인하는 셈이라 가장 정확하기 때문이다. 아직 불러오지 않았으면 SameSource로 비교한다.
- 병합할 때: 소스를 불러오지 않으므로 SameSource로 같은 소스를 하나로 친다.
SameSource는 불러오기의 상태값(SourceStamp: 팩·INF·카탈로그의 상대 경로와 크기 해시)을 재사용한다. 상대 경로로 계산하므로 소스가 어디 있든 같은 값이 나온다. 팩 파일 하나는 이름과 크기가 같아야 같은 소스다.

In the code: DriverService.SameSource, DriverPack.cs MergeSelections, PackForm.OpenSelection.

## Watch out
두 경로가 모두 이 PC에 있어야 SameSource로 비교할 수 있다. 목록을 만든 경로가 없으면 열 때는 예전처럼 지금 소스에 체크하고, 병합할 때는 경고가 뜬다.
다른 판 SDIO처럼 팩 이름이 바뀌면(26040 → 26111) 다른 소스다. 이것은 내 팩 관리의 새 버전 확인이 맡는다.
팩 파일 하나는 크기만 보므로, 이름과 크기가 같은 다른 팩은 같은 소스로 잘못 볼 수 있다. 드물어서 그대로 두었다.
