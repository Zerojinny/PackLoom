---
title: "7z 드라이버팩은 SDIO 팩처럼 압축 전 512 MB마다 블록을 나누고, 압축 수준은 빠르게와 높은 압축률 두 가지만 둔다"
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 1, tokens: 713 }
id: l-2f80d912
scope: repo
status: active
replaces: l-0151c6da
src: agent
touches:
  - src/DriverPack.cs
  - src/PackForm.cs
---

## Decided
사용자 요청으로 SDIO 팩과 같게 블록을 나눈다: BCJ2 없는 INF/CAT 블록 하나, 그리고 압축 전 최대 512 MB의 BCJ2 블록들. DP_Modem에서 블록 배치가 SDIO와 같았고 크기는 75.8 → 74.7 MB가 됐다.

## Tried and ruled out
"가장 작게"(-mx=9): 지금 옵션에서는 -mx=7과 같은 파일이 나와서 뺐다.

## Watch out
블록 배치는 팩 기록에 남지 않는다. 그래서 예전에 만든 팩은 "바뀌지 않아 건너뜀"이 된다. 새 배치로 바꾸려면 지우고 다시 만든다.

In the code: src/DriverPack.cs PackFolder (-ms=512m, INF 단계는 -mf=off), src/PackForm.cs SevenZipMx = { 5, 7 }.
