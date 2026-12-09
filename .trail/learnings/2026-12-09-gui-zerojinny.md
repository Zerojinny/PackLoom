---
title: GUI는 설치가 필요한 장치만 보여 주고 체크한 장치만 설치한다
author: Zerojinny
date: 2026-12-09
branch: master
cost: { minutes: 3, tokens: 37287 }
id: l-b68e0d95
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverService.cs
  - src/MainForm.cs
  - tools/gui-smoke.ps1
---

## Decided
- 사용자 요청: GUI 장치 목록은 기본으로 드라이버 설치가 필요한 장치만(미리보기의 설치 권장 + 문제 장치) 보이고, 체크박스로 넣고 뺀다. 전체 장치는 "모든 장치 보기" 옵션을 켰을 때만.
- GUI 설치는 엔진이 다시 고르지 않고, 체크한 장치의 INF만 설치한다(DriverService.InstallSelected). 체크는 마지막 미리보기의 결과라서, 소스가 바뀌었으면 설치 대신 미리보기부터 다시 한다.
- 유지 권장 장치도 "모든 장치 보기"에서 체크하면 설치 가능(사용자 판단 우선). 고른 INF가 없는 장치는 체크 불가.

## Watch out
- 체크한 장치는 "모든 장치 보기"를 꺼도 목록에 남긴다. 숨겨진 채 설치되는 것을 막기 위함.
- FillDevices가 Checked를 직접 넣을 때 ItemCheck가 발생하므로 _filling 플래그로 사용자 클릭과 구분한다.

In the code: src/MainForm.cs FillDevices/UpdateInstallStatus/Install, _ticked/_previewedSource; src/DriverService.cs InstallSelected; tools/gui-smoke.ps1 -Wait.
