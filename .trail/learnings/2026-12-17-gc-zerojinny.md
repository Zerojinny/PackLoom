---
title: "드라이버팩 창은 불러오기로만 팩을 읽고, 목록 읽기는 서버 GC로 빠르게 한다"
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 27, tokens: 271035 }
id: l-7ae0aa95
scope: repo
status: active
src: agent
touches:
  - README.md
  - build.cmd
  - manual.ko.md
  - src/DriverService.cs
  - src/PackForm.cs
  - src/app.config
  - src/Theme.cs
  - src/Workbench.cs
  - src/MainForm.cs
---

## Decided
드라이버팩 창은 시작할 때 팩을 읽지 않고, 불러오기 단추로 읽는다(사용자 요청). 불러오기가 끝나면 소스의 상태값(.inf/.cat/.zip/.7z/.wim의 경로와 크기 해시)만 저장하고, 다음 시작 때 상태값이 같으면 팩별 색인 캐시로 목록을 연다. 읽지 못한 팩이 있으면 저장하지 않는다. 저장하면 다음 실행 때 그 팩이 빠진 목록이 열리기 때문이다.
팩을 동시에 읽어도 빨라지지 않았던 원인은 기본 워크스테이션 GC다. 색인을 읽으며 작은 객체를 많이 만들어 SDIO 전체에서 GC가 약 890번 일어나고, 그때마다 모든 스레드가 멈췄다. 그래서 하나씩 읽어도(7.9초) 8개씩 읽어도(8.1초) 시간이 같았다. 서버 GC를 켜자 목록 읽기가 6.0~6.5초에서 1.8~2.7초로 줄었다. .NET Framework는 exe 옆의 <exe>.exe.config로만 서버 GC를 켤 수 있어서, build.cmd가 src\app.config를 drvinst·driverpack_creator·drvsetup 옆에 복사한다.

In the code: DriverService.SaveSourceList/LoadSourceList/SourceStamp (%LOCALAPPDATA%\drvinst\indexes\source_<hash>.txt), PackForm.LoadList(reread, savedOnly), src\app.config, build.cmd.

## Tried and ruled out
목록 전체(INF 52,758개)를 색인 형식의 파일 하나로 저장하는 방식을 시험했다. 열기에 11초, 저장에 8.5초(17 MB)가 걸려, 팩별 캐시를 동시에 읽는 것(8초)보다 느렸다. 큰 파일 하나는 한 스레드로만 풀고 해석하기 때문이다.

## Watch out
exe를 복사할 때 .exe.config가 빠지면 오류 없이 예전 속도(약 2배 느림)로 돈다.
GC 효과는 PowerShell 리플렉션으로는 잴 수 없다. 그때는 powershell.exe의 GC 설정이 쓰이기 때문이다. 작은 exe를 따로 만들고 그 옆에 .config를 두거나, 실제 exe로 재야 한다.
색인 캐시 폴더를 지우면, 상태값이 같아도 시작할 때 팩을 다시 읽는다.
