---
title: "강조 버튼의 포커스 테두리는 채움을 안으로 줄여 바탕 위에 그리고, 화면 밖 시험에서는 키보드 포커스 표시를 직접 켠다"
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 9, tokens: 101253 }
id: l-f4f702f1
scope: repo
status: active
src: agent
touches:
  - src/MainForm.cs
  - src/Theme.cs
  - src/Workbench.cs
  - build.cmd
  - native/build.cmd
  - native/src/app.cpp
  - src/packloom.ico
  - tools/make-icon.ps1
---

## Decided
- 포커스 테두리는 Dark.Accent라서 강조(Accent) 버튼 위에서는 채움과 같은 색(1.00:1)이라 보이지 않았다. 포커스일 때만 채움을 5px(k 배) 안으로 줄이고, 2px 테두리는 버튼 가장자리에 그린다. 그 사이 3px은 바탕색이라 테두리 대비가 다크 6.54:1, 라이트 6.04:1이 된다. 다른 버튼 종류는 그대로 둔다.
- 설치 창의 실패(장치 검색, 미리보기, 설치)는 Fail(무엇이, 왜, 다음 할 일) 한 곳으로 모은다. 이유는 로그에, "무엇 + 다음 할 일"은 상태 줄에 쓴다. drvsetup은 로그 줄이 0px이고 로그 단추도 없어서, 이유가 상태 줄의 "미리보기 실패" 한 단어뿐이었다. 그래서 drvsetup에서는 경고 창으로도 띄운다.
- Dark.Message는 yes/no로 버튼 이름을 받는다. 설치 확인은 "설치/취소", 재부팅 안내는 "재부팅/재부팅 취소"다. 인자가 없으면 예/아니요, 확인/취소로 나온다.

## Tried and ruled out
- 채움을 3px만 줄이기: 테두리 펜(2px, 안티앨리어싱)이 채움과 맞닿아 한 덩어리로 보였다.

## Watch out
- 화면 밖 시험(리플렉션 + DrawToBitmap)에서는 Focus()로 포커스가 가도 ShowFocusCues가 false다. 그래서 테두리가 아예 그려지지 않아 고치기 전과 후가 똑같아 보인다. 창과 버튼 핸들에 WM_UPDATEUISTATE(0x128)를 wParam (3<<16)|2(UIS_CLEAR, HIDEFOCUS|HIDEACCEL)로 보낸 뒤 그린다. 리플렉션으로 ShowFocusCues가 True인지 먼저 확인한다.
- drvsetup을 /auto로 실행하다 실패하면 Fail의 경고 창이 사람이 누를 때까지 기다린다. 무인 설치에서 문제가 되면 auto일 때는 창을 건너뛴다.

In the code: src/Workbench.cs WbButton.OnPaint(ring, gap); src/MainForm.cs Fail(), ScheduleReboot, UseExtractFolder, Install의 확인 창; src/Theme.cs Dark.Message(yes, no).
