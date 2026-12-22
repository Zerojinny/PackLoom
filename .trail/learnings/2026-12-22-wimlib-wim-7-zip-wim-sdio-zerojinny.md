---
title: "wimlib가 연 WIM 핸들을 7-Zip이 물려받지 않게 한다: 팩 WIM은 우리 핸들로 쓰고, SDIO base는 잠금으로 막되 base에 넣을 팩은 물려받지 않는 7-Zip으로 푼다"
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 1, tokens: 2525 }
id: l-9604cfb7
scope: repo
status: active
replaces: l-c362b935
src: agent
touches:
  - src/WimBase.cs
  - src/DriverService.cs
---

## Decided
- wimlib는 파일을 상속되는 핸들로 열어, 그 사이 시작된 7-Zip이 핸들을 쥐고 이름 바꾸기를 막는다(wimlib error 52).
- WIM 팩(Wimlib.Create): 상속 안 되는 FileStream을 _open_osfhandle로 fd로 바꿔 wimlib_write_to_fd로 쓴다.
- SDIO base(Wimlib.With): WIM이 열린 동안 Run은 ChildStart 잠금 때문에 7-Zip을 시작하지 않는다.
- 소스 업데이트에서 팩을 풀 때만 RunAloneOrThrow(CreateProcess, bInheritHandles=FALSE)를 쓴다. 잠금을 거치면 WIM 쓰기와 압축 풀기가 겹치지 못하기 때문이다. 출력 없이 종료 코드만 받는다.

## Tried and ruled out
- 잠금도 상속 끄기도 없이 7-Zip 실행: WIM 갱신과 다시 쓰기 60번 중 58번이 오류 52로 실패했다. RunAloneOrThrow로는 0번 실패했다.

## Watch out
- 출력이 필요한 7-Zip 호출(7z l 등)은 Run이라 잠금을 기다린다. UpdateBase는 팩 크기를 첫 쓰기 전에 모두 읽는다.
- With 안에서 Run을 부르면 멈춘다. 진행 표시는 BeginInvoke로 넘긴다.

In the code: src/WimBase.cs Create, With, UpdateBase; src/DriverService.cs ChildStart, Run, RunAloneOrThrow.
