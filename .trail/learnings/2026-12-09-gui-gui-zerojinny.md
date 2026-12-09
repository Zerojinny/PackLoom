---
title: GUI 추가와 무인 GUI 점검 방법
author: Zerojinny
date: 2026-12-09
branch: master
cost: { minutes: 10, tokens: 108547 }
id: l-c2631a6a
scope: repo
status: active
src: agent
touches:
  - src/MainForm.cs
  - "src/DriverService.cs#Run"
  - tools/gui-smoke.ps1
  - build.cmd
---

## Decided
- GUI는 별도 exe(drvinst-gui.exe, /target:winexe)로 DriverService.cs를 CLI와 같이 컴파일. Main이 둘이라 Program.cs와 MainForm.cs는 한 exe에 같이 넣지 않는다. 한글 리터럴 때문에 csc에 /codepage:65001.
- 모든 동작은 Task.Run으로 UI 스레드 밖에서. 미리보기는 화면에 이미 있는 scan 결과로 HwidSet을 만든다(WMI 재조회 생략).
- 미리보기용 ListMatchingInfs(folder/zip/7z)를 만들고, zip·7z 선별 추출도 이걸 쓰도록 합쳤다. wim은 마운트 없이는 목록을 못 만들어 NotSupported.
- 선별 결과에 .inf가 하나도 없으면 pnputil을 부르지 않고 안내 메시지 + 0 반환.

## Watch out
- GUI 호스트에는 콘솔이 없어 pnputil 출력이 깨진다 -> Run()에서 StandardOutput/ErrorEncoding을 OEM 코드페이지로 지정. stderr는 ReadToEndAsync로 동시에 읽어 파이프 데드락 방지.
- 무인 GUI 점검(tools/gui-smoke.ps1): PowerShell 5.1의 관리형 UIA는 WinForms 버튼을 Invoke 패턴 없는 Pane으로 본다 -> 이름으로 찾아 BoundingRectangle 중앙을 마우스 클릭. 한글 버튼명이 있으니 .ps1은 BOM 있는 UTF-8이어야 한다(없으면 ANSI로 읽혀 이름 불일치). param 기본값 안의 $PSScriptRoot는 5.1에서 비어 있다.
- 관리자 세션에서 비관리자 화면 확인: runas /trustlevel:0x20000 "<exe>".
- 무인 테스트에서 실제 설치 금지: 매칭 안 되는 팩(예: 1394.inf만 넣은 zip)으로 설치 흐름을 돌리면 pnputil이 호출되지 않는다(pnputil /enum-drivers의 oem 개수로 확인).
