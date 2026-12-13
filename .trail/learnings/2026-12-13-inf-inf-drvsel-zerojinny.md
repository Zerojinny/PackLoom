---
title: "드라이버팩 창의 체크한 INF는 소스와 INF 경로만 담은 .drvsel 텍스트 파일로 저장·내보내기·가져오기 한다"
author: Zerojinny
date: 2026-12-13
branch: master
cost: { minutes: 23, tokens: 82981 }
id: l-dbbd8380
scope: repo
status: active
src: agent
touches:
  - src/Theme.cs
  - README.md
  - src/ListsForm.cs
  - src/MainForm.cs
  - src/PackForm.cs
  - src/Program.cs
  - src/DriverPack.cs
---

## Decided
- 사용자가 만든 "드라이버 목록" = 드라이버팩 창에서 체크한 INF. 파일은 UTF-8 텍스트: 머리 줄, source=<소스>, INF 경로 줄들(Record.Path 그대로). 경로로만 맞추므로 같은 소스(또는 같은 팩 이름·구조)에서 다시 체크된다.
- "저장"은 앱 폴더(exe 옆 selections\)에 이름으로, "내보내기/가져오기"는 아무 위치. 저장한 것은 메뉴가 열릴 때마다 폴더를 다시 읽어 보여 주고, 이름 바꾸기·지우기는 탐색기(저장 폴더 열기)에 맡겼다.
- 열기는 지금 체크를 바꾼다(더하지 않음). 체크가 있으면 묻는다. 다른 소스에서 만든 목록이면 그 소스를 읽을지 묻고, 읽은 뒤에 적용(_pendingSel).

## Tried and ruled out
- 창을 연 직후 목록이나 PC 목록이 소스를 읽기 시작해도 Shown 처리기가 소스를 한 번 더 읽어 방금 적용한 체크를 지웠다(목록 관리 창의 "드라이버팩 고르기"로 새 창을 열 때도 같은 위험). Shown은 이미 읽었거나 읽는 중이면 건너뛴다.

## Watch out
- 테스트를 PowerShell 안에서 돌리면 AppDomain BaseDirectory가 PowerShell 폴더라 selections\ 와 drvinst.ini가 C:\WINDOWS\System32\WindowsPowerShell\v1.0\ 에 생긴다. 테스트 뒤 지울 것.

In the code: src/DriverPack.cs (SaveSelection, LoadSelection, SelectionFolder), src/PackForm.cs (OpenSelection, FillSavedMenu, Shown), src/Theme.cs (Dark.Ask).
