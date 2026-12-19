---
title: "재부팅이 필요하면 마침을 누를 때 한 번만 묻고, 그 재부팅은 다른 프로그램을 강제로 닫지 않는다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 11, tokens: 70908 }
id: l-264a8f2c
scope: repo
status: active
src: agent
touches:
  - lang/en.txt
  - manual.ko.md
  - native/src/app.cpp
  - native/src/engine.cpp
  - native/src/engine.h
  - src/DriverService.cs
  - src/MainForm.cs
---

## Decided
사용자 요청: 설치한 드라이버가 재부팅을 요구하면 마침을 누를 때 "지금 재부팅"과 "그냥 종료" 중에서 고른다. 실제로 골라야 하는 질문이기 때문에 알림창을 줄이는 원칙의 예외다.
필요 여부는 전체 종료 코드가 아니라 INF마다 나온 3010으로 따로 기억한다. 하나라도 실패하면 전체 코드는 실패 코드가 되어 재부팅 필요가 묻히기 때문이다.
자동 재부팅(RebootAfter)을 쓰면 설치 직후에 이미 물으므로 마침에서 다시 묻지 않는다. 자동 재부팅의 조건(하나라도 설치되면 재부팅)은 예전 결정 그대로다.
사용자가 앞에 있으므로 다른 프로그램을 강제로 닫지 않는다. 강제로 닫으면 저장하지 않은 작업을 잃기 때문이다. 무인용 예약 재부팅은 멈추면 안 되기 때문에 예전처럼 강제로 닫는다.

## Tried and ruled out
- 단추 이름 "재부팅하지 않고 종료": drvsetupxp는 Windows 기본 메시지 상자의 단추 글자만 바꾸고 너비는 그대로라서 글자가 잘렸다. 그래서 "그냥 종료"로 줄였다.

## Watch out
- drvsetupxp의 알림창 단추 이름은 "재부팅 취소" 정도로 짧게 쓰고, 화면을 찍어 확인한다.
- 시험할 때는 exe 옆에 가짜 shutdown.exe를 꼭 둔다. 세션이 관리자라서 없으면 개발 PC가 정말 재부팅된다. drvsetupxp는 Windows 함수를 직접 부르므로 Reboot을 막은 복사본으로 시험한다.
- X로 닫으면 묻지 않는다. 실제 재부팅과 XP PC에서는 시험하지 않았다.

In the code: src/MainForm.cs CloseOrReboot, src/DriverService.cs RebootNeeded, native/src/app.cpp CloseOrReboot와 Ask, native/src/engine.cpp Reboot(force).
