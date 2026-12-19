---
title: "팩을 다시 만들 때 기존 팩은 새 팩이 자리를 잡은 뒤에 지운다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 1, tokens: 3260 }
id: l-5011c545
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverPack.cs
---

## Decided
기존 팩을 옆으로 옮겨 두고, 새 팩이 들어간 뒤에 지우며, 실패하면 되돌린다. 기존 팩을 먼저 지우면 이름 바꾸기가 실패했을 때 기존 팩과 새 팩이 모두 사라지기 때문이다 (because deleting first loses both packs when the rename fails).
In the code: src/DriverPack.cs SwapIn, 옮겨 둔 이름은 <팩 이름>.replacing.

## Tried and ruled out
File.Replace(part, full, null): 백업 이름이 없으면 일부 실패(ERROR_UNABLE_TO_MOVE_REPLACEMENT)에서 기존 파일이 사라질 수 있기 때문에 쓰지 않았다. Windows 문서 기준이고 재현하지는 않았다.

## Watch out
읽기 전용 파일은 옮길 수는 있지만 지울 수 없기 때문에, 옮기기 전에 거부한다. 그러지 않으면 .replacing 파일이 남아 다음 만들기까지 막는다.
