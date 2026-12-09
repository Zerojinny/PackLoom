---
title: "장치당 드라이버 선택은 SDIO 기본 규칙을 따른다: 서명 점수와 이 Windows용 카탈로그가 날짜보다 먼저"
author: Zerojinny
date: 2026-12-09
branch: master
cost: { minutes: 1, tokens: 1826 }
id: l-4dd6a736
scope: repo
status: active
replaces: l-59883579
src: agent
touches:
  - src/DriverService.cs
---

## Decided
- 사용자 결정: 장치당 드라이버 선택과 설치 여부는 SDIO 기본 동작을 그대로 따른다 (SDIO trunk matcher.cpp/enum.cpp/manager.cpp/settings.cpp 확인).
- 점수 = (서명 + FeatureScore) << 16 + ID 점수. 서명 0(이 아키텍처용 CatalogFile 있음) / 0x8000(.nt 설치섹션) / 0xC000. FeatureScore 기본 0xFF. ID 점수에 INF 호환 ID 위치 0x100*p 포함.
- 정렬: .cat OSAttr에 "2:10.0"(이 Windows, 11→10) 있음 → 점수 → 날짜 → 버전.
- 설치: 드라이버 없음/문제 장치(22 제외)/PCI\CC_0300 → 설치. 정상 장치는 점수가 지금보다 낮고 .cat이 이 Windows용일 때만. 날짜만 새로운 건 안 함(SDIO 기본 필터에서 NEWER가 꺼져 있음).
- 지금 드라이버 점수는 %windir%\INF\<InfPath>를 같은 방식으로 MatchingDeviceId로 채점.

## Tried and ruled out
- 범용 ID 목록(*PNP, HID_DEVICE, \CC_, \CLASS_)으로 날짜 교체 막기, "장치 호환 ID로만 맞으면 안 함", "날짜/버전이 새로우면 설치": SDIO 방식으로 대체. 오탐(iusb3hcs, RadioHIDMini, CSR, Barrot, Samsung 모니터)은 전부 .cat이 Win7/8용이라 서명 규칙만으로 걸러진다.

## Watch out
- .cat의 "OSAttr" 이름은 big-endian UTF-16(BMPString)이라 리틀엔디언 문자열 검색으로는 안 잡힌다. SDIO처럼 "OSAtt" 10바이트를 찾고, 값은 그 뒤 양쪽 바이트 정렬에서 찾아야 한다. 처음엔 전부 "OSAttr none"이 나왔다.
- inbox INF(pci.inf, bth 계열 등)는 CatalogFile이 없어 무서명(0xC000)으로 채점된다(SDIO도 "TODO: check signature"). 그래서 같은 ID라도 Win10용 서명 .cat이 있는 타사 INF가 "더 좋음"이 된다. 예: luculent AltA2DP가 inbox A2DP를 대체 후보로 잡힘. SDIO 결과와 같음.
- SDIO 팩 전용 폴더 규칙(intel_2nd, _nb, matchver, matchmarker)과 블랙리스트는 따르지 않음.

In the code: src/DriverService.cs HwidSet.Match/ModelRank/SetCatalog, DriverService.Score/ChooseDrivers/Better/ShouldInstall/RankCurrentDriver; 7z 미리보기에서 *.cat도 추출. SDIO 전체 109팩: 설치 2(AMD amdkmpfd, luculent AltA2DP), 유지 68.
