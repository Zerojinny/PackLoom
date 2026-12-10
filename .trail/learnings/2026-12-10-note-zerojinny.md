---
title: "드라이버팩 목록의 분류 목록은 조합 가능한 조건 필터이고, 체크는 조건을 바꿔도 남는다"
author: Zerojinny
date: 2026-12-10
branch: master
cost: { minutes: 6, tokens: 49159 }
id: l-a76c7516
scope: repo
status: active
src: agent
touches:
  - src/DriverPack.cs
  - src/PackForm.cs
  - src/DriverService.cs
  - README.md
  - src/MainForm.cs
---

## Decided
- 사용자 요청: 드라이버팩 만들기의 왼쪽 목록(OS/아키텍처/장치 종류/제공자)을 "값을 체크하면 그 드라이버를 모두 선택"에서 **조건 필터**로 바꿨다. 한 목록 안은 OR, 목록끼리는 AND(10/11 + x64 = 둘 다). 오른쪽은 조건에 맞는 것만 보이고, "보이는 것 모두 선택/해제"로 체크한다.
- 체크는 조건을 바꿔도 남긴다(여러 조건으로 고른 것을 합치기 위해). 상태 줄에 안 보이는 체크 수를 보여 주고, 만들기는 체크 전부를 담는다.
- 각 값의 개수는 다른 목록의 조건을 적용한 수(그 값을 체크하면 보일 수)로 다시 센다.
- 마지막 소스는 drvinst.ini LastSource에 저장(GUI에서 폴더/파일을 고르거나 미리보기·설치·목록 읽기 때). 실행 인수가 없으면 그것으로 시작.

## Watch out
- 체크 목록 값의 글자(개수)를 바꿀 때 Items를 다시 넣지 않고 GroupItem.Count만 바꾸고 Invalidate한다(CheckedListBox는 그릴 때 ToString을 읽는다; 다시 넣으면 체크 상태가 흔들림).
- GUI 자동 점검은 bin\drvinst.ini에 시험 경로를 남기므로 끝나면 원래대로 돌려 둔다.

In the code: src/PackForm.cs ApplyFilter, QueueFilter, SetVisible, _visible; src/DriverService.cs LastSource, RememberSource, BrowseStart, Load/SaveSettings; src/MainForm.cs SourceOrComplain, BrowseFolder/BrowseFile.
