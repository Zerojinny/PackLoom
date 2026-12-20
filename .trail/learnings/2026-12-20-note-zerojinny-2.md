---
title: "명령줄 도구는 지우지 않고 개발용으로만 두며, 배포는 네 프로그램만 한다"
author: Zerojinny
date: 2026-12-20
branch: master
cost: { minutes: 11, tokens: 150590 }
id: l-ccb3d5bd
scope: repo
status: active
src: agent
touches:
  - README.md
  - build.cmd
  - lang/en.txt
  - manual.ko.md
  - native/build.cmd
  - native/src/app.cpp
  - native/src/engine.cpp
  - native/src/engine.h
  - src/Collect.cs
  - src/MainForm.cs
---

## Decided
- 사용자가 CLI의 필요성이 적다고 보아 drvinst.exe를 배포물과 사용자 설명서에서 뺐다. 설치, 색인, 합치기, 목록 수집을 다른 프로그램이 모두 할 수 있기 때문에.
- 코드는 지우지 않고 개발용으로 빌드한다. 자체 검사와, 설치 없이 고른 드라이버를 글자로 비교하는 일은 이것으로만 할 수 있기 때문에.
- drvcollect는 그대로 배포한다. 여러 PC에서 창 없이 도는 수집은 GUI로 대신할 수 없기 때문에.
- 새 설정 파일은 drvsetup.ini로 만들고 예전 drvinst.ini도 계속 읽는다. 쓰던 설정을 잃지 않아야 하기 때문에.

## Watch out
- 예전 기록에 나오는 bin\drvinst.exe selftest는 이제 bin\dev\drvinst.exe selftest다.
- 설정 파일은 exe 옆에서 찾기 때문에, bin\dev의 drvinst는 bin\drvinst.ini를 읽지 않는다.

In the code: build.cmd, src/DriverService.cs FindSettingsFile, README.md "사용법 (CLI, 개발용)".
