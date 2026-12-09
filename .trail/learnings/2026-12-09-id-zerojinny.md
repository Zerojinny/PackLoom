---
title: "범용 ID로 맞은 드라이버는 날짜가 더 새로워도 바꾸지 않는다"
author: Zerojinny
date: 2026-12-09
branch: master
cost: { minutes: 20, tokens: 48475 }
id: l-59883579
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverService.cs
  - src/MainForm.cs
  - src/Program.cs
---

## Decided
- 범용 ID(제조사 정보 없음: `*` 로 시작, `HID_DEVICE`로 시작, `\CC_`, `\CLASS_` 포함)로 맞았으면 지금 드라이버를 날짜·버전만으로 바꾸지 않는다. 더 구체적인 ID로 맞을 때만 바꾼다.
- 선택 이유 끝에 `[matched <장치 ID>; current <MatchingDeviceId>]`를 붙인다. 오탐 원인은 이걸로 바로 보인다.

## Tried and ruled out
- "Windows inbox 드라이버(InfPath가 oem*.inf 아님)는 날짜로 안 바꿈" 규칙: Intel iusb3hcs(*PNP0A08)는 막았지만, Samsung RadioHIDMini가 ENE oem42.inf(둘 다 HID_DEVICE_UP:FF00_U:0001, 제조사 정의 HID usage)를 날짜로 이기는 건 못 막음. 또 Realtek 같은 제조사 inbox 드라이버를 같은 ID의 새 버전으로 올리는 정상 업데이트까지 막아서 버림. 문제는 "inbox냐"가 아니라 "맞은 ID가 범용이냐"였다.

## Watch out
- SDIO 전체에서 남은 설치 8건 중 CSR BTHENUM `..._LOCALMFG&000a` 3건(2009년 CSR 스택 프로파일 드라이버)은 Windows 규칙상 더 구체적이라 Windows도 고를 것이지만, 윈도우 11 기본 블루투스 스택에서 동작이 의심됨. 서명 순위는 아직 안 봄.

In the code: src/DriverService.cs IsGenericId, MatchedId, ShouldInstall; selftest "newer on the same generic ID" / "more specific than a generic ID".
