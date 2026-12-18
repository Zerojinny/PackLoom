---
title: "drvsetup /auto는 무인 배포용이라 로그와 종료 코드를 남기고 항상 닫히고, ini AutoInstall=1만 창을 남긴다"
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 60, tokens: 685082 }
id: l-18960c83
scope: repo
status: active
replaces: l-af63c07c
src: agent
touches:
  - README.md
  - manual.ko.md
  - native/src/app.cpp
  - native/src/engine.cpp
  - native/src/engine.h
  - src/DriverPack.cs
  - src/DriverService.cs
  - src/MainForm.cs
  - src/PackForm.cs
  - src/Program.cs
---

## Decided
- 사용자 요청: 무인 배포에서 창이 닫히지 않아 뒤에 예약된 작업이 실행되지 않았다. /auto는 성공, 실패, 취소 어느 쪽이든 로그 파일과 종료 코드를 남기고 닫힌다. 재부팅도 안내 창 없이 예약만 한다.
- ini의 AutoInstall=1은 자동으로 설치하되 창에 결과를 남긴다. 사람이 더블클릭하는 경우에도 적용되므로, 여기서도 닫히면 결과를 못 보고 설정 창을 열어 끄기도 어렵다. 결과 창이나 경고 창은 띄우지 않고 상태 줄 맨 앞에 남긴다(설치 뒤 다시 검색하면서 상태 줄을 덮어쓰기 때문).
- 드라이버 하나를 15분까지만 기다린다. 서명 안 된 드라이버의 Windows 확인 창은 무인 환경에서 끝없이 기다린다.
- 소스가 없으면 exe 옆 drivers 폴더를 쓰되 ini에 저장하지 않는다. USB의 드라이브 문자가 바뀌면 저장한 경로가 틀려진다. 지정한 소스가 없어진 경우에는 drivers로 바꾸지 않고 오류로 끝낸다.

## Tried and ruled out
- /auto는 그대로 두고 /autoexit를 따로 두기: 사용자가 "/auto는 원래 그 기능을 하려고 만든 것"이라고 해서 합쳤다. 비슷한 스위치가 둘이면 잘못 고르기 쉽다.

## Watch out
- 개발 PC의 세션은 관리자 권한이라 /auto를 실제 팩으로 시험하면 드라이버가 정말 설치된다. exe를 임시 폴더에 복사하고 옆에 가짜 pnputil.exe와 shutdown.exe를 두면 그쪽이 먼저 실행된다(CreateProcess는 exe 폴더를 먼저 찾는다). 소스에는 .sys 없는 INF만 둔다.
- 가짜 pnputil은 drvsetupxp에는 통하지 않는다(DiInstallDriver를 직접 부른다). 실제 설치와 15분 제한은 drvsetupxp에서 시험하지 못했다.
- 오류 코드가 음수일 수 있어 배치의 "if errorlevel 1"로는 놓친다.

In the code: DriverService.AutoExit/TakeAutoArgs/DefaultSource, MainForm.Finish/Fail/StartLogFile, native/src/app.cpp Finish, engine.cpp InstallInfFor. 종료 코드 표는 manual.ko.md 5장.
