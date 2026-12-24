---
title: "드라이버팩 창 메뉴는 'PC로 고르기'와 'INF 목록' 둘로 나누고, 고르는 방식을 바꾸면 바로 다시 고른다"
author: Zerojinny
date: 2026-12-24
branch: master
cost: { minutes: 1, tokens: 4036 }
id: l-52d50fce
scope: repo
status: active
src: agent
touches:
  - src/Theme.cs
  - src/PackForm.cs
  - src/DriverService.cs
---

## Decided
사용자가 시안을 보고 고른 배치다. 12월 23일의 "체크 / 목록" 나눔을 대신한다(릴리스 순서는 그 러닝 그대로). 그 나눔에서는 PC 목록과 INF 목록이 두 메뉴에 흩어져 있었다. 이제 다루는 대상으로 나눈다. 방식을 바꾸면 자동으로 고른 체크만 다시 고르고, 손으로 바꾼 것은 둔다. 필요한 것만 남긴 뒤에는 다시 고르지 않는다.

## Tried and ruled out
열린 메뉴의 단추를 다시 누르면 닫히게 할 때 메뉴가 닫힌 순간의 마우스 위치로 판단하기: 시험에서 위치가 단추 밖으로 나와 다시 열렸다. 같은 클릭의 MouseDown으로 판단한다.

## Watch out
설치 창은 이미 읽은 소스만 스스로 검색한다. 처음 읽는 소스는 몇 분 걸린다.

In the code: src/Theme.cs MenuButton, src/PackForm.cs ChangeMode, src/DriverService.cs SourceListSaved.
