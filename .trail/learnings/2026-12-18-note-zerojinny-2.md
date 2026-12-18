---
title: "설명이 떠 있는 동안 목록은 아래 줄도 원래 줄로 답하므로, 마우스가 있는 줄은 줄 높이로 계산한다"
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 1, tokens: 6949 }
id: l-1e0ffad7
scope: repo
status: active
src: agent
touches:
  - build.cmd
  - native/src/app.cpp
---

## Decided
- 맨 위 줄의 위치와 줄 높이로 줄을 직접 계산하고, 줄이나 칸이 바뀌면 설명을 껐다 켠다. 설명이 떠 있는 동안 ListView의 위치 판정은 설명이 덮은 아래 줄들까지 원래 줄로 답하기 때문이다(1번 줄의 설명이 뜨면 2~4번 줄 높이도 1번 줄). 설명을 닫으면 판정이 다시 맞는다.

## Tried and ruled out
- 위치 판정 결과가 바뀔 때만 설명 닫기: 위로 옮길 때만 동작했다. 설명은 아래쪽만 덮기 때문에 아래로 옮기면 줄이 바뀐 것을 모른다.

## Watch out
- Git Bash에서 "cmd //c build.cmd"는 파일을 찾지 못하고 아무것도 하지 않는다. 출력을 error로만 걸러 보았기 때문에 성공처럼 보였고, 고치지 않은 exe를 사용자가 시험했다. 전체 경로로 부르고 "BUILD OK" 줄을 확인한다.
- 마우스 오버는 화면 밖 창으로 시험할 수 없다. 화면에 창을 띄우고 커서를 몇 픽셀씩 위, 아래 양쪽으로 옮겨 본 뒤 되돌린다.

In the code: Workbench.cs RowAt/PopTip, native/src/app.cpp ListProc. TTM_ACTIVATE 0 다음 1. 커서는 SetCursorPos. 빌드: cmd //c "f:\\Sync\\mydriver\\build.cmd"
