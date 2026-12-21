---
title: "wimlib가 연 WIM 핸들을 7-Zip이 물려받지 않게 한다: 내가 만드는 WIM 팩은 우리 핸들로 쓰고, SDIO base는 WIM을 연 동안 7-Zip 시작을 막는다"
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 1, tokens: 1040 }
id: l-c362b935
scope: repo
status: active
replaces: l-ac0e5e85
src: agent
touches:
  - src/WimBase.cs
  - src/DriverService.cs
---

## Decided
- wimlib는 파일을 상속되는 핸들로 열어, 그 사이 시작된 7-Zip이 핸들을 쥐고 이름 바꾸기를 막는다.
- WIM 팩(Wimlib.Create): 상속 안 되는 FileStream을 _open_osfhandle(UCRT)로 fd로 바꿔 wimlib_write_to_fd로 쓴다. 잠금이 없어 4개 동시 만들기 속도는 그대로다.
- SDIO base(Wimlib.With): 핸들을 넘길 방법이 없어서, DriverService.ChildStart 잠금을 쓴다. WIM이 열린 동안 Run은 7-Zip을 시작하지 않는다.
- WIM 팩은 7-Zip이 아니라 wimlib로 압축하고(7-Zip은 Copy만), 기록도 넣는다. 기본이 아닌 압축 수준은 기록에 level=로 남긴다.

## Tried and ruled out
- wimlib_write에 파일 이름 넘기기: 54개 중 31개가 이름 바꾸기에서 실패했다.
- 잠금 없는 SDIO base 쓰기: 7-Zip을 함께 돌리면 "wimlib error 52"로 실패했다(60번 중 33번째부터). 잠금 뒤에는 모두 성공했다.

## Watch out
- _close(fd)가 핸들을 닫으므로 SafeFileHandle은 SetHandleAsInvalid로 버린다.
- With 안에서 7-Zip을 부르거나 진행 표시를 Invoke로 하면 멈춘다.
- drvcollect 빌드에도 WimBase.cs가 필요하다.

In the code: src/WimBase.cs Create, With; src/DriverService.cs ChildStart, Run.
