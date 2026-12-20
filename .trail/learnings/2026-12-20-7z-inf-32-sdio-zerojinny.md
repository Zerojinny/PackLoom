---
title: 7z 드라이버팩은 INF와 카탈로그를 따로 한 블록에 넣어 32비트 SDIO에서도 읽히게 한다
author: Zerojinny
date: 2026-12-20
branch: master
cost: { minutes: 1, tokens: 4030 }
id: l-09402e5d
scope: repo
status: active
src: agent
touches:
  - src/DriverPack.cs
---

## Decided
.7z 팩을 만들 때 INF와 CAT을 먼저 한 블록으로 압축하고 나머지를 다음 블록에 넣는다. 사용자는 PackLoom 팩을 SDIO에서도 쓸 수 있기를 원한다. 한 블록이면 INF를 읽으려고 팩 전체를 메모리에 풀어야 해서 32비트 SDIO가 큰 팩에서 메모리 할당 오류를 끝없이 되풀이했다. 바꾼 뒤 크기는 늘지 않고 조금 줄었다(8.1GB 시험: 425MB → 410MB).
## Tried and ruled out
.zip, .wim 팩을 SDIO에서 쓰기: SDIO는 .7z만 팩으로 읽는다.
## Watch out
Windows 빌드 번호를 지정한 INF(NTamd64.10.0...22000)는 SDIO가 후보로 내놓지 않는다. SDIO의 원래 색인으로도 같으므로 팩의 문제가 아니다.
SDIO로 실제 설치하는 것은 시험하지 않았다.
In the code: src/DriverPack.cs PackFolder; 시험은 SDIO 사본에서 -nogui -disableinstall.
