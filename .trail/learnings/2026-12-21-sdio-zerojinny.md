---
title: "다시 만들 때 건너뛰는 판단은 소스 경로를 보지 않는다: 같은 버전 SDIO 팩이면 소스를 옮겨도 건너뛴다"
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 1, tokens: 1772 }
id: l-29ed5e82
scope: repo
status: active
src: agent
touches:
  - src/MyPacks.cs
---

## Decided
사용자 요청: 소스를 다른 드라이브로 옮겼다고 같은 팩을 다시 압축하지 않는다. 그래서 기록을 비교할 때 created= 줄과 함께 source= 줄도 뺀다. INF 줄마다 버전이 붙은 팩 이름(DP_..._26111)이 있으므로, 같은 드라이버인지는 그대로 가려진다.

## Tried and ruled out
SameSource로 두 경로를 비교하기: 두 경로가 모두 있어야 비교할 수 있다. 소스를 옮겨 옛 경로가 없어지면 "다름"이 되어 다시 만든다.

## Watch out
건너뛴 팩의 기록에는 옛 소스 경로가 남는다. 그래서 내 팩 창에서 업데이트를 확인할 때 기준 소스가 옛 경로로 채워질 수 있다.

In the code: src/MyPacks.cs SameAsMade (정규식 ^(created|source)=), 같은 파일 selftest의 s5 폴더.
