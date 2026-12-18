---
title: "디스크 드라이버는 자동으로 고르지 않는다: 팩의 디스크 INF는 모든 디스크에 맞는 필터다"
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 1, tokens: 6949 }
id: l-de9cb09b
scope: repo
status: active
src: agent
touches:
  - native/src/engine.cpp
---

## Decided
- 사용자 요청: 디스크 장치는 문제가 있다고 나와도 자동 선택에서 뺀다. SDIO의 쓰기 차단 필터 하나가 이 PC의 디스크 7개 모두에 설치 권장으로 나왔고, 무인 설치라면 묻지 않고 설치해 Windows가 시작되지 않을 수 있었기 때문이다.
- 점수가 아니라 장치 쪽에서 막는다. 같은 공통 ID끼리 비교하면 Windows 기본 드라이버가 서명 점수에서 져서 밀리기 때문이다(순위 규칙 자체는 SDIO와 같다).
- 디스크인지는 장치 ID에 GenDisk가 있는지로 본다. 모든 디스크가 갖고 있고, 장치 종류가 없는 예전 PC 목록에도 들어 있기 때문이다.
- 사람이 직접 체크하면 설치된다. PC 목록으로 고르기도 후보만 보여 주고 고르지 않는다.

## Tried and ruled out
- 그 INF 하나만 이름으로 막기: 다음 SDIO에 다른 디스크 필터가 들어오면 다시 뚫리기 때문에 쓰지 않았다.
- INF의 LowerFilters를 읽어 필터를 가려내기: 색인에는 AddReg 내용이 없어 INF를 다시 풀어야 하기 때문에 쓰지 않았다.

## Watch out
- 전체 추출(/all)은 거르지 않는다. SDIO 전체에 쓰면 안 된다.
- 설치 창에서 디스크 종류 줄이나 전체 체크를 누르면 디스크도 체크된다.

In the code: DriverService.IsDisk/ShouldInstall, DriverPack.cs PickForPcs, native/src/engine.cpp ShouldInstall. 문제의 INF: DP_DiskDrive_SDIO01_26114.7z|cru/allx64/CRUWBlocker_install_1.2.1.1/cruwblocker.inf
