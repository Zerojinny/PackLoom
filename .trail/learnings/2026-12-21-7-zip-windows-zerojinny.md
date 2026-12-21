---
title: 7-Zip에 고를 폴더는 명령줄이 아니라 목록 파일로 넘긴다. 폴더가 많으면 Windows 명령줄 한계를 넘는다
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 1, tokens: 1834 }
id: l-5f86116b
scope: repo
status: active
src: agent
touches:
  - src/DriverService.cs
  - src/WimBase.cs
  - native/src/engine.cpp
---

## Decided
- 증상(사용자): SDIO base에서 드라이버 목록 전체를 7z 한 파일로 만들기가 실패했다. 원본 팩별로 나눠 만들기는 됐다.
- 원인: 고른 폴더 524개를 -ir!"폴더\*"로 명령줄에 넣어 약 35,900자가 되어 Windows 한계 32,767자를 넘었다. 나눠 만들면 가장 긴 것도 8,200자였다.
- 그래서 폴더 목록은 -scsUTF-8 -ir@목록파일(BOM 없는 UTF-8, 한 줄에 "폴더\*")로 넘긴다. 팩 만들기, drvsetup 설치, SDIO base 색인 채우기, drvsetupxp 설치 네 곳 모두.

## Watch out
- 목록 파일을 풀 폴더 안에 두면 함께 팩에 들어간다. C#은 실행 임시 폴더(RunTempDir)에, drvsetupxp는 풀 폴더 옆(<폴더>.list)에 두고 끝나면 지운다.
- 7z 한 파일은 7-Zip 하나라 코어를 약 6.5개만 쓴다. 54개 팩 기준 37분으로 나눠 만들기(33분)보다 느리지만 10.3 GB로 0.7 GB 작다.
- Git Bash에서 7z.exe에 /c/... 경로를 넘기면 목록 파일을 못 찾는다(경로가 바뀜). Windows 경로로 시험한다.

In the code: src/DriverService.cs Run7zIncluding, Extract7zDirs; src/WimBase.cs FillBaseIndex; native/src/engine.cpp Unpack.
