---
title: "팩은 설치하는 동안 뒤에서 미리 풀고, 소스가 네트워크나 USB 메모리면 모두 푼 다음 설치한다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 1, tokens: 2346 }
id: l-04c04195
scope: repo
status: active
src: agent
touches:
  - README.md
  - manual.ko.md
  - native/src/app.cpp
  - native/src/engine.cpp
  - src/DriverService.cs
  - src/MainForm.cs
---

## Decided
사용자 요청: 모두 먼저 풀고 설치하거나, 설치하는 동안 다른 팩을 푼다. 둘을 함께 쓴다. 고정 디스크의 소스는 팩을 차례로 풀면서 준비된 팩부터 설치해 가장 빨리 끝난다. 네트워크, USB 메모리, CD 소스는 랜이나 USB 드라이버를 설치할 때 연결이 끊겨 풀던 팩이 실패할 수 있기 때문에 모두 푼 다음 설치한다.
풀지 못한 팩은 차례가 왔을 때 한 번 더 푼다. 그 사이 연결이 돌아오거나, 앞 팩이 지워져 디스크 공간이 생겼을 수 있기 때문이다. 그래도 안 되면 그 팩만 실패로 하고 계속한다.
설치는 한 번에 하나만 한다. 실패 원인을 setupapi 로그에서 설치 시작 뒤에 늘어난 부분으로 찾기 때문이다.

## Tried and ruled out
- 늘 모두 풀고 설치하기: 안전하지만 첫 설치가 그만큼 늦어지기 때문에 뺐다.
- /all도 미리 풀기: SDIO 전체처럼 큰 소스는 한꺼번에 풀면 디스크 공간을 너무 많이 쓰기 때문에 뺐다. 예전처럼 팩마다 풀고 설치한다.

## Watch out
- USB 외장 하드는 Windows가 고정 디스크로 알려 주므로 설치하면서 푼다. 끊기면 한 번 더 풀기가 대신한다.
- "설치 후 삭제"여도 여러 팩이 한동안 함께 풀려 있어 공간이 더 필요하다.
- 푸는 중과 설치 중 알림이 섞여 오므로 상태 줄은 설치 중인 것이 없을 때만 푸는 중을 보여야 한다.
- 실제 드라이버, USB 메모리, XP PC에서는 시험하지 않았다(가짜 설치와 진짜 7z 팩, localhost 공유 경로로 확인).

In the code: src/DriverService.cs (InstallSelected, Unpack, OnFixedDrive), native/src/engine.cpp (같은 이름, UnpackThread), src/MainForm.cs ShowProgress, native/src/app.cpp ShowStep.
