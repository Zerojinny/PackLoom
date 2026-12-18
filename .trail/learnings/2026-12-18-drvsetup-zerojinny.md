---
title: "drvsetup에는 드라이버 찾기 단추가 없고 검색할 때마다 자동으로 찾으며, 설치 창 단추 이름은 드라이버 찾기다"
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 1, tokens: 5717 }
id: l-b9d8790b
scope: repo
status: active
src: agent
touches:
  - src/MainForm.cs
  - native/src/app.cpp
---

## Decided
- 사용자 요청: drvsetup 창에서 미리보기 단추를 없앴다. 대신 장치를 검색할 때마다(시작할 때, 설치를 마친 뒤) 소스가 있으면 드라이버를 자동으로 찾는다. 설정에서 소스를 바꿀 때와 '설치'를 누를 때도 찾는다. 이전에는 시작할 때 한 번만 찾았다(_autoPreview는 지움).
- driverpack_creator 설치 창의 단추 이름은 "드라이버 찾기"다. 사용자가 처음 요청한 이름은 "장치 검색"이었지만, 왼쪽의 "장치 다시 검색"(이 PC 장치를 다시 읽는 단추)과 거의 같아 사용자에게 물었고, 사용자가 다른 이름을 골랐다. 상태 줄, 로그 머리말, 실패 문구, 상세 칸의 "미리보기"도 모두 바꿨다.
- drvsetupxp도 같다. 단추가 없고, 시작할 때·설치 뒤·소스를 고를 때(폴더.../팩 파일..., 소스 칸에서 Enter) 찾는다. Enter는 소스 칸에서만 받는다. 목록에서 Enter로 다시 찾으면 사용자의 체크가 사라지기 때문이다.

## Watch out
- drvsetup은 설치를 마칠 때마다 드라이버를 다시 찾으므로, 큰 소스(SDIO 전체)에서는 설치 뒤 그만큼 더 기다린다.
- 사용자 지시: drvsetup을 바꾸면 drvsetupxp에도 같은 변경을 넣는다.

In the code: src/MainForm.cs Rescan(_installOnly이면 Preview), Setup(_preview, "드라이버 찾기"), bottomItems; native/src/app.cpp BrowseFolder/BrowseFile, WM_COMMAND IDOK, Layout.
