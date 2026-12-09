---
title: "INF 매칭: 섹션 장식 해석 (Windows 규칙)"
author: Zerojinny
date: 2026-12-09
branch: master
cost: { minutes: 4, tokens: 49806 }
id: l-84294521
scope: repo
status: active
replaces: l-eb943bad
src: agent
touches:
  - "src/DriverService.cs#HwidSet"
  - "src/DriverService.cs#TargetOs"
  - "src/DriverService.cs#Inf"
---

## Decided
- 매처(HwidSet.InfMatches)는 INF 전체를 정규식으로 긁지 않고 [Manufacturer] -> 모델 섹션을 따라간다. 줄마다 이 OS에 맞는 장식 하나만(TargetOs.BestDecoration): 아키텍처 일치, 주.부 버전과 빌드가 현재 이하, 제품 유형 일치, 그중 OS 버전 최고 -> 빌드 -> 더 구체적인 것.
- 아키텍처 없는 장식(NT, NT.6.1)과 장식 없는 기본 섹션은 x86 전용(Windows Server 2003 SP1 이후 MS 문서 규칙). SDIO는 아키텍처 없는 nt를 모든 아키텍처에 허용하지만 Windows 문서를 따랐다.
- ID는 모델 줄 값의 2번째 필드부터(설치 섹션 다음). 그래서 *PNP0C0A 같은 역슬래시 없는 ID도 잡힌다(이전 정규식 방식의 shortcut 해소). C:\Windows\INF 매칭이 76 -> 107로 늘어난 이유.
- 매처는 여전히 "무엇을 풀지"만 거르고 최종 설치 매칭은 pnputil. 과잉은 무해, 과소만 위험 -> /all 탈출구 유지.
- 폴더 이름(NTx86, 10x64 등 SDIO 표식)은 보지 않는다.

## Watch out
- OS 버전은 RtlGetVersion으로. .NET Framework의 Environment.OSVersion은 매니페스트 없는 앱에 Windows 10/11을 6.2로 알려 준다. 아키텍처는 HKLM\...\Session Manager\Environment\PROCESSOR_ARCHITECTURE(네이티브 값; x64 빌드가 ARM64에서 에뮬레이션으로 돌 때도 arm64).
- SDIO 팩의 x86 폴더 INF가 남는 경우가 있는데 매처 오류가 아니다: 예) AMD/FORCED/SMBus/NTx86/SMBUSamd.inf는 `%AMD% = InstallSection, NTX86, NTamd64`로 x64 섹션을 직접 선언한 파일 없는 INF라 Windows도 x64에 설치를 허용한다. 이런 중복은 "장치당 최적 INF 하나 선택" 단계에서 정리할 것.
- .NET Framework 4.8의 ZipFile.CreateFromDirectory는 엔트리 경로에 역슬래시를 쓴다 -> 읽는 쪽에서 \ -> / 정규화 필수(ListMatchingInfs, ExtractAllEntries).

## Verify
- drvinst selftest의 매처 케이스 10개(고정 TargetOs amd64 10.0.19045 workstation): NTx86 전용, 장식 없음, 더 새 빌드, 서버 전용 섹션은 불일치, 최고 장식만 사용, 새 빌드가 안 맞으면 NTamd64로 되돌아감, 주석과 줄 이음.
