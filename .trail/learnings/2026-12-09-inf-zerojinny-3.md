---
title: "폴더 소스는 안의 팩 파일까지 모두 쓰고, 팩 안 INF는 팩이름|경로로 표시한다"
author: Zerojinny
date: 2026-12-09
branch: master
cost: { minutes: 12, tokens: 41641 }
id: l-43705b43
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverService.cs
  - src/MainForm.cs
  - tools/gui-smoke.ps1
  - src/Program.cs
---

## Decided
- 사용자 요청: 폴더를 소스로 고르면 폴더 안의 INF와 함께 폴더(하위 포함) 안의 모든 .zip/.7z/.wim 팩을 후보로 쓴다. 장치마다 모든 팩을 통틀어 하나를 고른다.
- 팩 안 INF의 경로는 "DP_X.7z|AMD/x.inf"(팩 상대경로 + '|' + 팩 안 경로). '|'는 Windows 파일 이름에 못 쓰므로 구분자로 안전. 설치(InstallSelected)는 '|' 앞부분으로 묶어서 팩마다 고른 폴더만 푼다.
- /all 폴더는 느슨한 INF는 pnputil /subdirs, 팩은 하나씩 통째로 풀어 /subdirs.
- 읽을 수 없는 팩은 errors 목록으로 돌려 건너뛰고(CLI "skipped:", GUI 로그), 폴더 전체를 실패시키지 않는다.

## Watch out
- WIM 팩은 폴더 안에서는 이미지 1만 본다(:N 지정 불가).
- SDIO drivers 폴더(109팩) 미리보기 약 9분. 색인 캐시는 아직 없다.

In the code: src/DriverService.cs ListMatchingInfs(path, present, out anyInf, errors), PackFiles, PackSep, InstallSelected, InstallAll, Worse.
