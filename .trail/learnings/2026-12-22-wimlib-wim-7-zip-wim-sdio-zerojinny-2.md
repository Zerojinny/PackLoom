---
title: "wimlib가 연 WIM 핸들을 7-Zip이 물려받지 않게 한다: 팩 WIM은 우리 핸들로 쓰고, SDIO base는 잠금으로 막되 base에 넣을 팩은 물려받지 않는 7-Zip으로 푼다"
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 1, tokens: 737 }
id: l-ef83985d
scope: repo
status: active
replaces: l-9604cfb7
src: agent
touches:
  - src/WimBase.cs
  - src/DriverService.cs
---

## Decided
- wimlib가 연 WIM 핸들을 7-Zip이 물려받으면 다음 쓰기가 wimlib error 52로 실패한다(60번 중 58번). 팩 WIM은 우리 핸들로 쓰고, SDIO base는 WIM이 열린 동안 잠금으로 7-Zip 시작을 막는다.
- 소스 업데이트의 압축 풀기만 물려받지 않는 7-Zip(RunAloneOrThrow)으로 잠금 없이 돌린다. 그래야 WIM 쓰기와 겹친다(60번 중 0번 실패).

## Watch out
- 출력이 필요한 7z l은 잠금을 기다리므로 팩 크기는 첫 쓰기 전에 읽는다.

In the code: src/WimBase.cs Create, With, UpdateBase; src/DriverService.cs ChildStart, Run, RunAloneOrThrow.
