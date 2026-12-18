---
title: "PackLoom 아이콘은 스크립트로 다시 그리고, 256px만 PNG로 담고, 창 아이콘은 테마 적용 한 곳에서 넣는다"
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 13, tokens: 154095 }
id: l-6849deb8
scope: repo
status: active
src: agent
touches:
  - build.cmd
  - native/build.cmd
  - native/src/app.cpp
  - src/Theme.cs
  - src/packloom.ico
  - tools/make-icon.ps1
  - README.md
  - manual.ko.md
  - src/MainForm.cs
---

## Decided
- 사용자가 아이콘 시안 세 가지(상자+씨실, 칩+상자, P 모노그램) 중 C: P 모노그램(파란 #2459D6 타일, 흰 P, 아래 연한 파란 씨실 한 줄)을 골랐다.
- 아이콘은 손으로 그린 파일이 아니라 스크립트가 System.Drawing으로 64x64 설계 격자에서 그린다. 모양을 바꾸려면 스크립트를 고치고 다시 실행한다.
- ico 안: 16·24·32·48은 32비트 DIB(아래에서 위 BGRA + 빈 AND 마스크), 256만 PNG. XP와 .NET Icon은 PNG 프레임을 못 읽거나 건너뛴다(.NET은 256을 요청해도 48을 준다).
- 창 아이콘은 모든 창과 대화상자가 거치는 Dark.Apply 한 곳에서 넣는다. 창마다 넣지 않는다.

## Tried and ruled out
- Icon.ExtractAssociatedIcon으로 exe 아이콘을 창에 쓰기: 32px 하나만 와서 제목 표시줄의 16px이 흐려진다. 그래서 ico를 리소스로도 넣어 new Icon(stream)으로 읽는다.

## Watch out
- drvsetupxp는 RegisterClassW의 hIcon만으로는 작은 아이콘이 32px을 줄인 것이 된다. RegisterClassExW + hIconSm(SM_CXSMICON 크기 LoadImageW)을 쓴다.
- 탐색기가 예전 아이콘을 캐시해 새 빌드 뒤에도 잠시 옛 아이콘이 보일 수 있다.

In the code: tools/make-icon.ps1 → src/packloom.ico; build.cmd (ICON=/win32icon, WINICON는 /resource:src\packloom.ico,packloom.ico도); src/Theme.cs Dark.AppIcon/LoadIcon과 Apply; native/build.cmd가 만드는 app.rc의 "1 ICON"; native/src/app.cpp wWinMain의 WNDCLASSEXW.
