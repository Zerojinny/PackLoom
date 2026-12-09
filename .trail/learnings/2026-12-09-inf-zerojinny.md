---
title: "드라이버 설치는 장치마다 최적 INF 하나를 고르고 지금 드라이버보다 나을 때만 설치한다"
author: Zerojinny
date: 2026-12-09
branch: master
cost: { minutes: 12, tokens: 158471 }
id: l-c1030567
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverService.cs
  - src/MainForm.cs
  - src/Program.cs
  - tools/gui-smoke.ps1
---

## Decided
- 기본 설치는 장치마다 INF 하나를 Windows 순위(장치HWID↔INF HWID 0x0000+i, ↔INF 호환 0x1000+i, 장치 호환ID 0x2000+j/0x3000+j)로 고르고, 동점이면 날짜→버전. 고른 INF만 pnputil /add-driver x.inf /install 로 하나씩 설치. /subdirs 는 /all 에만 남김(같은 드라이버 여러 버전이 저장소에 쌓이던 문제).
- 지금 드라이버와 비교해서 나을 때만 설치: 더 구체적 ID(장치 쪽 순위), 같으면 날짜, 그다음 버전. 문제 장치/드라이버 없는 장치는 항상 설치.
- 장치 호환 ID로만 맞는 범용 INF(PCI\CC_0604 등)는 정상 장치에 설치 안 함. SDIO 팩의 Wilocity wPci.inf, AMDPCIDev.inf 같은 오탐을 막기 위함.
- 서명 점수(WHQL)는 안 봄. 그래서 C:\Windows\INF 에서 oem24.inf(AMD Upstream Switch Port, 하드웨어 ID 매칭)가 inbox pci.inf(호환 ID 매칭)보다 "더 구체적"으로 설치 후보가 된다. Windows가 안 고른 이유는 서명 순위일 수 있음.

## Watch out
- 지금 드라이버 정보는 WMI Win32_PnPSignedDriver가 아니라 레지스트리에서 읽어야 한다. HardWareID 필드는 HardwareID[0]일 뿐 실제 매칭 ID가 아님(이 PC 220개 중 74개가 호환 ID로 매칭).
- Control\Class 의 DriverDate 는 "M-d-yyyy" 형식. inbox 드라이버 날짜는 2006-06-21 이라 날짜 비교에서 거의 항상 진다 → 구체성 비교를 날짜보다 먼저 해야 함.
- 비관리자(runas /trustlevel:0x20000)로도 Enum/Class 레지스트리 읽기 가능함을 확인. 결과 동일.

In the code: src/DriverService.cs ChooseDrivers/ShouldInstall/Score/ReadCurrentDriver/InstallInfs; selftest 의 choice 8케이스.
