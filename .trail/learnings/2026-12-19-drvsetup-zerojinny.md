---
title: "drvsetup은 장치 상태를 보이지 않고 설치할 장치를 모두 파란색으로 보이며, 상태는 설치 창에서만 네 가지로 나눈다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 14, tokens: 334938 }
id: l-bc87a668
scope: repo
status: active
src: agent
touches:
  - README.md
  - lang/en.txt
  - manual.ko.md
  - native/src/app.cpp
  - src/MainForm.cs
  - native/src/engine.cpp
  - native/src/engine.h
  - src/DriverService.cs
---

## Decided
사용자 의견: 똑같이 드라이버를 설치하기 전인데 어떤 장치는 "정상"(파랑), 어떤 장치는 "드라이버 없음"(빨강)으로 나와 혼란스럽다. 그래서 drvsetup과 drvsetupxp에서 상태 칸을 없애고 설치할 장치를 모두 파란색으로 통일했다. 설치만 하는 사람에게는 무엇을 설치할지만 중요하기 때문이다.
빨간색은 설치에 실패한 장치에만 쓴다. 설치 전부터 빨간색이면 실패한 것처럼 보이기 때문이다.
설치 창은 정상 / 기본 드라이버 / 설치 안 됨(코드 28) / 사용 안 함(코드 22)으로 나눈다. Windows 기본 드라이버로 도는 장치를 "정상"이라고만 하면 제조사 드라이버가 이미 있는 것처럼 보이기 때문이다.

상태가 갈리던 원인: Windows에 기본 드라이버가 있는 장치(NVIDIA 그래픽 등)는 문제 코드 없이 돌고, 없는 장치(AMD GPIO AMDIF030, PCI 1485와 148A, SMBus 790B)는 코드 28이 된다. 팩이나 색인의 문제가 아니었다. 같은 AMD라도 GPIO AMDI0030과 PSP 1486은 기본 INF가 있다.

## Tried and ruled out
- 문구만 바꾸기("드라이버 없음 (28)"을 "설치 안 됨"으로): drvsetup에서는 그래도 장치마다 다르게 보여 사용자가 칸 자체를 없애 달라고 했다.
- 팩과 색인을 의심하기: PC 목록의 장치를 코드 28로 바꿔 재현하니 사용자가 만든 팩만으로도 6개 모두 설치 권장이었다.

## Watch out
- 상태 칸이 없으므로, 맞는 드라이버가 없는 문제 장치는 판단 칸에 "소스에 맞는 드라이버 없음"이라고 적어야 목록에 있는 이유를 알 수 있다.
- C# 목록은 칸 순서를 여러 곳에서 번호로 쓰기 때문에 drvsetup의 상태 칸은 지우지 않고 너비 0으로 숨겼다. drvsetupxp는 칸을 정말 지워 판단이 1번 칸이다.
- 시험용 drvsetupxp에 ini가 없으면 실제 C:\drivers에 폴더를 만든다. 시험할 때는 풀 폴더를 꼭 정한다.

In the code: src/MainForm.cs FillDevices, Status, ShortReason, native/src/app.cpp FillList, ShowStep, NM_CUSTOMDRAW.
