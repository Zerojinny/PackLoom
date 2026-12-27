---
title: "드라이버팩 창 메뉴는 하는 일에 따라 소스, 팩, 드라이버 추가, 선택 관리, 목록 관리로 나눈다"
author: Zerojinny
date: 2026-12-27
branch: master
cost: { minutes: 2, tokens: 5206 }
id: l-8fab50e8
scope: repo
status: active
replaces: l-52d50fce
src: agent
touches:
  - src/PackForm.cs
  - src/PackWorkspace.cs
  - src/Theme.cs
  - src/DriverService.cs
  - native/src/app.cpp
---

## Decided
12월 24일의 "PC로 고르기 / INF 목록" 나눔을 대신한다. 사용자가 새 화면을 보고 그대로 두기로 했다. 이제 다루는 대상이 아니라 하는 일로 나눈다: 체크를 더하는 것은 드라이버 추가, 줄이거나 방식을 바꾸는 것은 선택 관리, 저장하거나 체크를 통째로 바꾸는 것은 목록 관리. 방식을 바꾸면 자동으로 고른 체크만 다시 고르는 것은 그대로다. 팩 만들기가 끝날 때의 알림창은 사용자가 원해서 둔다.
PC 사양 두 줄은 줄마다 글자 칸을 따로 둔다. SS_ENDELLIPSIS가 있는 STATIC은 줄바꿈을 버리고 한 줄로 그리기 때문에, GPU 이름과 "C:"가 붙고 Windows 버전이 잘렸다.

## Tried and ruled out
열린 메뉴의 단추를 다시 누를 때 마우스 위치로 닫힘을 판단하기: 다시 열렸다. 같은 클릭의 MouseDown으로 판단한다.
말줄임을 빼고 칸 하나로 두기: 좁은 창이나 GPU가 둘인 PC에서 첫 줄이 넘어가 둘째 줄이 밀려나므로 쓰지 않았다.

## Watch out
메뉴를 바꾸면 문서 6개와 가이드 그림이 어긋난다. 메뉴 이름만 대조하면 화면 설명(열, 단추, 순서)의 옛 내용을 놓친다.

In the code: src/PackForm.cs, src/PackWorkspace.cs, src/Theme.cs MenuButton.
자체 시험은 화면을 보지 않아 이 문제를 잡지 못했고, v0.9.7에 그대로 나갔다. drvsetupxp 화면을 바꾸면 창을 띄워 보통 크기와 가장 작은 크기로 찍어 본다. __COMPAT_LAYER=RunAsInvoker로 실행하면 UAC 없이 뜬다.

In the code: native/src/app.cpp ShowSpecs, Layout.
