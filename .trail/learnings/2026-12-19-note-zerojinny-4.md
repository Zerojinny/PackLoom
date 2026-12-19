---
title: "알림창은 되돌릴 수 없는 일과 실제로 골라야 하는 질문에만 쓰고, 나머지는 상태 줄이나 입력 칸 아래에 보인다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 6, tokens: 106062 }
id: l-e6353163
scope: repo
status: active
src: agent
touches:
  - README.md
  - lang/en.txt
  - native/src/app.cpp
  - src/MainForm.cs
  - src/MyPacksForm.cs
  - src/PackForm.cs
  - src/Theme.cs
  - manual.ko.md
  - native/src/engine.cpp
  - native/src/engine.h
---

## Decided
사용자 의견: 알림창이 다른 프로그램보다 지나치게 많다. 그래서 37곳 중 22곳을 없앴다.
안내, 결과, 실패, 먼저 할 일은 상태 줄에 보이고, 문제면 점을 빨간색으로 한다(drvsetupxp는 빨간 글씨). 입력 창에서는 잘못된 칸 아래에 이유를 보이고 창을 닫지 않는다.
알림창은 삭제, 덮어쓰기, 내용이 빠지는 팩 만들기, 재부팅, 작업 중 닫기, 실제로 골라야 하는 질문에만 남겼다.
소스가 다른 드라이버 목록을 병합할 때도 이제 묻지 않는다. 첫 소스로 병합하고 어느 소스를 썼는지 상태 줄에 알린다(전에는 경고하고 물었다).

## Tried and ruled out
지금 체크를 목록 내용으로 바꿀 때 묻는 창 없애기: 되돌리기 기능이 없어 체크를 잃으므로 남겼다. 없애려면 되돌리기를 먼저 만든다.
입력 오류를 고치게 하려고 관련 설정을 대신 켜기: 꺼진 "자동 설치"의 대기 시간이 잘못됐을 때 자동 설치를 켰더니 그대로 저장됐다. 쓰지 않는 값은 검사하지 않고 저장돼 있던 값을 지킨다.

## Watch out
빨간 점은 다음에 상태 줄을 바꾸는 곳에서 함께 꺼야 한다. 설정을 저장한 뒤에도 빨간 점이 남은 적이 있다.
drvsetup에는 로그가 없어 실패 원인을 상태 줄 끝 괄호에 함께 넣는다.

In the code: src/MainForm.cs (Notice, Fail, EditSetupSettings), src/PackForm.cs (Notice, BadName, MergeSelections), src/MyPacksForm.cs (Rebuild), src/Theme.cs (Dark.Require, Dark.ErrorLabel, Dark.Ask), native/src/app.cpp (Status, WM_CTLCOLORSTATIC)
