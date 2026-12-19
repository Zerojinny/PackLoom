---
title: "드라이버 목록의 INF가 일부 없어도, 목록을 만든 소스에도 없으면 다른 소스로 묻지 않는다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 1, tokens: 2475 }
id: l-18bd187b
scope: repo
status: active
src: agent
---

## Decided
목록을 열 때 "다른 소스에서 만들었습니다"는 그 소스를 읽으면 더 찾을 INF가 있을 때만 묻는다. 빠진 INF의 팩이 목록을 만든 소스에도 없으면 다시 읽어도 얻는 것이 없기 때문이다. SDIO 업데이트는 팩 이름을 바꾸므로, 오래된 목록에는 이런 INF가 몇 개씩 생긴다.
예전에는 INF가 하나도 빠짐없이 맞아야 같은 소스로 보았기 때문에, 1178개 중 3개가 없다는 이유로 F:\SDIO와 F:\SDIO\drivers를 다른 소스로 물었고, 취소하면 하나도 체크되지 않았다.
In the code: DriverService.FitsHere, Rebase, PackForm.OpenSelection. 시험은 MyPacks.cs TestMyPack.

## Tried and ruled out
맞는 비율로 같은 소스인지 정하기: 다른 판 SDIO끼리도 INF의 40~61%가 맞기 때문에 기준값을 정하기 어렵다. 그래서 쓰지 않았다.

## Watch out
소스를 아직 불러오지 않았으면 비교할 INF가 없기 때문에 SameSource만 쓴다. 폴더 한 단계 차이는 여기서 걸러지지 않고, 목록을 만든 소스를 묻지 않고 읽는다.
