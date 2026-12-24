---
title: "만든 팩 관리 창과 기록 만들기를 없애고, 만든 팩을 드라이버팩 창에서 열어 이어서 고친다"
author: Zerojinny
date: 2026-12-24
branch: master
cost: { minutes: 1, tokens: 7405 }
id: l-ecdbf2db
scope: repo
status: active
replaces: l-28f3716e
src: agent
touches:
  - src/MyPacks.cs
---

## Decided
사용자 의견: 내 팩 관리는 새로 만드는 것만큼 오래 걸리고, 용량만 늘고, 드라이버 추가가 어렵다. 그래서 창을 없앴다. 만든 팩을 드라이버팩 창에서 열어 팩에 든 버전과 새 버전을 나란히 보고, 만들 팩과 건너뛸 팩을 미리 본다.
기록이 없는 팩은 모두 직접 고른 것으로 연다. 팩에 기록을 써 넣지 않는다.
## Tried and ruled out
한 벌인지 볼 때 소스 경로도 비교하기: 건너뛴 팩에는 옛 경로가 남아 한 벌이 갈라졌다.
기록 전체를 비교해 건너뛰기: 장치 종류 이름이 만들 때의 언어로 적혀, 영어로 열면 같은 58개 중 42개를 다시 만들려 했다.
## Watch out
팩에 이미 더 새 INF가 함께 있으면 "새 버전"으로 세지 않는다. 세면 바뀔 것이 없는데 새 버전 207개로 나왔다.
In the code: src/MadePack.cs, SameAsMade와 SetOf(src/MyPacks.cs).
