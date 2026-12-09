---
title: "선별 추출: INF 먼저 읽어 HWID 매칭 (pedrv 설계 차용)"
author: Zerojinny
date: 2026-12-09
branch: master
cost: { minutes: 1, tokens: 5644 }
id: l-eb943bad
scope: repo
status: active
replaces: l-0191682f
src: agent
touches:
  - "src/DriverService.cs#HwidSet"
  - "src/DriverService.cs#ExtractZipMatching"
  - "src/DriverService.cs#Extract7zMatching"
---

## Decided
- 자매 프로젝트 F:\Sync\pedrv(C++, WinPE/오프라인 전용)의 두 패턴을 mydriver(C#, 실행중 OS 대상)에 차용: (1) INF 직접 매칭, (2) inf-우선 선별 추출.
- 매처는 "무엇을 추출할지"만 거르고 최종 설치 매칭은 그대로 pnputil이 한다. 과잉 추출은 무해, 과소 추출만 위험 -> 보수적으로 두고 /all 탈출구 제공.
- 매칭 규칙: 장치의 HardwareID+CompatibleID 집합(HwidSet)에 INF의 ID가 정확히(대소문자 무시) 있으면 관련. 장치가 덜 구체적인 ID까지 열거하므로 정확 일치로 Windows 규칙을 대체로 재현.
- INF에서 ID 토큰 추출은 정규식 `[A-Za-z0-9]{2,8}\[A-Za-z0-9&_.\-]{3,}` (PCI\VEN_...). 백슬래시 없는 ID(*PNP0C0A 등)는 놓침 -> shortcut, /all로 우회.
- .zip=.NET 엔트리 단위 선별. .7z와 .wim=7z.exe로 inf 먼저 추출 후 매칭 폴더만(7-Zip 없으면 전체 추출). wim의 이미지 처리는 "WIM 선별 추출을 7-Zip으로" 학습 참고.

## Watch out
- .NET Framework 4.8의 ZipFile.CreateFromDirectory는 엔트리 경로에 역슬래시(\)를 쓴다(표준 zip은 /). 선별에서 디렉터리를 못 찾아 루트로 오인하면 전체 추출로 샌다. 읽는 쪽에서 \ -> / 정규화 필수.
- zip 수동 추출에는 zip-slip 가드 넣음(target이 dest 밖이면 throw). 7z/wim은 7z.exe(없으면 tar.exe/dism) 동작에 의존.
- 실제 매칭/설치는 하드웨어·관리자 필요라 미검증.

## Verify
- drvinst selftest: HwidSet 매칭/비매칭 + zip 선별 추출(+ 7-Zip 있으면 wim 선별 추출) 점검 (0=통과).
