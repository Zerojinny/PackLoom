---
title: "설치는 묻지 않고 시작하고, 설치 뒤 새로 권장된 드라이버만 이어서 설치한다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 11, tokens: 98282 }
id: l-4a8a2f68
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
  - src/PackForm.cs
  - src/Workbench.cs
---

## Decided
사용자 요청: 설치 시작 확인 창을 없애고, 설치 뒤 다시 검색해 새로 나온 드라이버도 묻지 않고 이어서 설치한다.
이어서 설치할 때는 설치를 시작한 시점에 이미 권장된 드라이버를 모두 뺀다(체크했든 풀었든). 사용자가 체크를 푼 장치가 묻지 않고 설치되는 일을 막고, 매번 빼는 목록이 늘어나므로 반복도 반드시 끝난다.
결과는 이어진 설치까지 합쳐서 보인다. 앞에서 난 실패가 뒤의 성공에 가려지지 않게 하기 위해서다.
/auto는 한 번만 설치하고 닫히며, 재부팅 예약이 있으면 첫 설치 뒤 재부팅한다. AutoInstall=1의 대기 창은 취소할 수 있어야 해서 남겼다.

## Tried and ruled out
이미 시도해 결과가 기록된 장치만 빼기: 체크를 푼 장치가 다시 체크되어 묻지 않고 설치되고, 결과가 보고되지 않은 장치가 있으면 끝없이 반복될 수 있다.

## Watch out
표의 체크박스는 Windows가 클릭을 받는 자리보다 8픽셀 오른쪽에 그려진다. HitTest의 StateImage만 보면 오른쪽 절반이 눌리지 않으므로, 체크박스가 있는 새 목록도 같은 판정 함수를 쓴다.
다른 프로세스에서 보낸 클릭은 MouseClick을 쓰는 INF 목록에 듣지 않는다(창을 맨 위에 둬도 같음). 그 목록은 시험용 exe 안에서 OnMouseClick을 불러 시험한다.

In the code: src/MainForm.cs (_seen, Install followUp, Preview), src/Workbench.cs (Wb.OnCheck, Wb.Table), src/PackForm.cs, native/src/app.cpp (g.seen, StartInstall, WM_APP_PREVIEWED)
