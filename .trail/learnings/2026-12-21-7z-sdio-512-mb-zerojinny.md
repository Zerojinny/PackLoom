---
title: "7z 드라이버팩은 SDIO 팩처럼 압축 전 512 MB마다 블록을 나누고, 압축 수준은 빠르게와 높은 압축률 두 가지만 둔다"
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 7, tokens: 75531 }
id: l-0151c6da
scope: repo
status: active
src: agent
touches:
  - lang/en.txt
  - manual.ko.md
  - src/DriverPack.cs
  - src/PackForm.cs
---

## Decided
사용자 요청: "가장 작게"를 빼고 "SDIO와 같게"를 "높은 압축률"로 바꾸며, 블록을 SDIO처럼 나눈다.
- SDIO 팩은 INF/CAT 블록(BCJ2 없음, LZMA2) 하나와, 압축 전 약 512 MB(사전 128 MB의 4배)까지 담는 BCJ2 블록 여러 개로 되어 있다. 이전 PackLoom 팩은 INF 블록 하나와 나머지 전부를 담은 블록 하나였다.
- DP_Modem(압축 전 676 MB)으로 시험한 결과, 새 설정의 블록 배치가 SDIO 원본과 같았다(INF + 511.8 MB + 116.0 MB). 크기는 75.8 MB에서 74.7 MB로 줄었고(원본 74.0 MB), 시간은 43초에서 53초가 됐다(한 번만 잰 값).

## Tried and ruled out
- "가장 작게"(-mx=9): -md=128m -mqs=on -mf=BCJ2 -mmt=4에서는 -mx=7과 바이트까지 같은 파일이 나왔다(DP_LAN_Intel 291 MB → 24,626,146 바이트). 그래서 고를 이유가 없어 뺐다.

## Watch out
- 블록 배치는 내 팩 기록에 남지 않는다. 같은 목록으로 다시 만들면 예전 2블록 팩도 "바뀌지 않아 건너뜀"이 된다. 새 배치로 바꾸려면 팩을 지우고 다시 만든다.
- 블록 0에 담기는 파일 수는 SDIO와 다르다(SDIO는 .url 같은 작은 파일도 넣는다). 32비트 SDIO에서 INF를 읽는 데는 문제없다.

In the code:
- src/DriverPack.cs PackFolder: 7z 옵션 "-mx=N -md=128m -ms=512m -mqs=on -mf=BCJ2 -mmt=..."이다. INF/CAT 단계만 -mf=BCJ2를 -mf=off로 바꾼다.
- src/PackForm.cs: SevenZipMx = { 5, 7 }, SevenZipLevels = { 빠르게, 높은 압축률 }.
