---
title: "SDIO base의 색인은 WIM 옆이 아니라 WIM 안에 두고, 팩과 한 번에 넣고 뺀다"
author: Zerojinny
date: 2026-12-20
branch: master
cost: { minutes: 1, tokens: 1880 }
id: l-93fe0320
scope: repo
status: active
src: agent
touches:
  - src/WimBase.cs
  - src/DriverService.cs
  - native/src/engine.cpp
---

## Decided
사용자 요청: 색인을 WIM 파일에 넣고 거기서 읽는다. 옆에 두면 WIM만 옮겼을 때 색인이 빠져 몇 분씩 다시 읽기 때문이다. 팩과 같은 쓰기에 넣고 빼므로 도중에 멈춰도 어긋나지 않는다.
팩 폴더마다 색인 파일 하나를 WIM의 indexes 폴더에 둔다. 예전에 WIM 옆에 만든 색인은 업데이트할 때 안으로 옮기고 옆의 것은 지운다.
In the code: FillBaseIndex, UnindexedFolders (src/WimBase.cs), IndexInWim (src/DriverService.cs, native/src/engine.cpp).
## Tried and ruled out
WIM 크기로 색인이 맞는지 보기: 색인을 안에 넣는 순간 크기가 바뀌기 때문에 뺐다. 대신 맨 위의 모든 폴더에 색인이 있는지만 본다.
## Watch out
7-Zip은 업데이트로 밀려난 옛 파일을 맨 위의 "[DELETED]" 폴더로 보여 준다. 실제 폴더로 세면 색인이 빠진 것으로 잘못 본다.
색인을 안에 넣은 WIM은 이 변경 전의 프로그램에서는 색인 없는 WIM으로 보여 느리게 열린다.
실제 139GB WIM 복사본: 옮기기 16초, 45MB 늘어남, 목록 열기 9.7초.
