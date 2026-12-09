---
title: "드라이버 설치는 장치마다 INF 하나만 골라 그것만 설치한다"
author: Zerojinny
date: 2026-12-09
branch: master
cost: { minutes: 1, tokens: 5132 }
id: l-b795292c
scope: repo
status: active
replaces: l-c1030567
src: agent
touches:
  - src/DriverService.cs
---

## Decided
- 기본 설치는 장치마다 INF 하나만 골라 pnputil /add-driver x.inf /install 로 하나씩 설치한다. /subdirs 는 /all 에만 남김(같은 드라이버 여러 버전이 저장소에 쌓이던 문제).
- 고르는 규칙과 설치 여부는 SDIO 기본 규칙을 따른다(별도 learning 참고). 예전의 "Windows 순위 + 동점이면 날짜, 날짜가 새로우면 설치" 규칙은 대체됨.

## Watch out
- 지금 드라이버 정보는 WMI Win32_PnPSignedDriver가 아니라 레지스트리 Enum\<id>\Driver → Control\Class\<driver> 에서 읽는다. HardWareID 필드는 HardwareID[0]일 뿐 실제 매칭 ID가 아님(이 PC 220개 중 74개가 호환 ID로 매칭).
- Control\Class 의 DriverDate 는 "M-d-yyyy" 형식. inbox 드라이버 날짜는 2006-06-21.
- 비관리자(runas /trustlevel:0x20000)로도 Enum/Class 레지스트리와 %windir%\INF 읽기 가능, 결과 동일.

In the code: src/DriverService.cs InstallFrom/InstallInfs/ReadCurrentDriver.
