---
title: "스크롤된 장치 목록에서 줄을 지워 한 화면에 들어가게 될 때는 먼저 맨 위로 올린다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 7, tokens: 54107 }
id: l-cb5714f6
scope: repo
status: active
src: agent
touches:
  - src/MainForm.cs
  - README.md
  - lang/en.txt
  - native/src/app.cpp
  - src/MyPacksForm.cs
  - src/PackForm.cs
  - src/Theme.cs
---

## Decided
증상: 설치하는 동안 남은 장치가 목록에서 보이지 않거나 한두 줄 아래로 밀려 나온다. 개수와 설치 단추의 숫자는 맞다.
원인: 목록이 조금 스크롤된 상태(맨 위가 1번째 줄)에서 두 줄(장치와 종류 줄)이 한꺼번에 지워져 남은 줄이 한 화면에 들어가면, Windows 목록이 맨 위 위치를 -1로 만들고 그대로 굳는다. 목록을 비우고 다시 채워도 풀리지 않는다.
그래서 지운 뒤 남을 줄이 한 화면에 들어갈 수 있으면, 지우기 전에 첫 줄이 보이게 올린다. 사용자가 실제 PC에서 해결된 것을 확인했다.

## Tried and ruled out
디스플레이 드라이버의 화면 깜빡임을 원인으로 보기: 디스플레이 드라이버 없이도 똑같이 재현됐다. 우연히 같은 때에 겹친 것이다.
줄을 지우는 동안 화면 갱신을 끄지 않기(BeginUpdate 제거): 결과가 똑같았다.
drvsetupxp에도 같은 수정 넣기: 같은 조건(짝수, 홀수 줄 수, 아래로 스크롤)에서 원래 정상이라 넣지 않았다.

## Watch out
장치가 적어 스크롤이 생기지 않으면 나타나지 않는다. 시험할 때는 장치를 15개 이상 두고 창 높이를 바꿔 가며 맨 위 위치(LVM_GETTOPINDEX)가 -1이 되는지 본다.

In the code: src/MainForm.cs (ShowProgress, LVM_GETCOUNTPERPAGE 0x1028, EnsureVisible(0))
