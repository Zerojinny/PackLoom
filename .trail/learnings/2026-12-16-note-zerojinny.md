---
title: "드라이버팩 창이 메인이 된 뒤에도 마지막 소스로 시작한다"
author: Zerojinny
date: 2026-12-16
branch: master
cost: { minutes: 11, tokens: 148452 }
id: l-6c82bb67
scope: repo
status: active
src: agent
touches:
  - src/MainForm.cs
  - README.md
  - manual.ko.md
  - src/DriverPack.cs
  - src/MyPacks.cs
  - src/MyPacksForm.cs
  - src/PackForm.cs
  - build.cmd
  - src/DriverService.cs
---

## Decided
driverpack_creator.exe의 메인 창이 설치 창에서 드라이버팩 창으로 바뀐 뒤, ini의 LastSource가 쓰이지 않았다. 설정 파일은 읽혔지만 LastSource를 쓰는 곳이 설치 창 생성자뿐이었다. 시작할 때 명령줄 소스가 없으면 LastSource를 드라이버팩 창에 넘긴다.

In the code: src/MainForm.cs GuiProgram.Start, `new PackForm(args.Length > 0 ? args[0] : DriverService.LastSource)`.

## Watch out
메인 창을 바꿀 때는 예전 메인 창이 시작 때 읽던 설정(LastSource 등)을 새 창으로 옮겼는지 확인한다.
GUI 테스트를 PowerShell 리플렉션으로 하면 SettingsFile이 powershell.exe 옆으로 잡혀 이런 문제가 드러나지 않는다. exe를 임시 폴더에 복사하고 그 옆에 ini를 두어 실제로 실행하고, UIAutomation으로 "소스: ..." 단추 이름을 읽어 확인했다.
