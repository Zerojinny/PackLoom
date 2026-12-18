---
title: "드라이버 순위의 FeatureScore는 아키텍처별 설치 섹션에서 먼저 읽고, 맞는지는 Windows가 기록한 순위로 확인한다"
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 12, tokens: 218092 }
id: l-4cfcac3e
scope: repo
status: active
src: agent
touches:
  - native/src/engine.cpp
  - native/src/engine.h
  - src/DriverService.cs
  - README.md
  - manual.ko.md
  - native/src/app.cpp
  - src/DriverPack.cs
  - src/MainForm.cs
  - src/PackForm.cs
  - src/Program.cs
---

## Decided
- 설치 섹션은 .NT<아키텍처> → .NT → 접미사 없는 이름 순서로 찾는다. 로지텍 수신기 INF는 FeatureScore=0x00을 .NTAMD64 섹션에만 두는데, .NT만 확인하던 코드는 이를 놓쳐 순위를 00FF0001로 계산했기 때문이다(Windows 기록은 1).
- 장식 없는 모델 섹션과 NT, NT.6.1은 x86으로 본다. 첫 수정에서 NT.6.1이 .NTx86을 건너뛴 것을 예전 기록을 보고 찾았다.
- 자체 색인 버전을 3에서 4로 올렸다. 순위 값이 색인에 저장되어, 그대로 두면 틀린 값이 계속 쓰이기 때문이다.

## Tried and ruled out
- SDIO의 결과를 정답으로 삼기: SDIO는 이 장치의 지금 드라이버를 00FF0001, 같은 종류의 새 드라이버를 00000001로 계산해 "더 최적화된"으로 잘못 표시하기 때문에 기준이 될 수 없다.

## Watch out
- 양쪽 INF를 똑같이 틀리게 계산하면 결론은 맞아 보여 오류가 숨는다. 장치의 DEVPKEY_Device_DriverRank에서 (순위 >> 16) & 0xFF를 비교하면 드러난다. 수정 후 이 PC의 장치 215개가 모두 같았다.
- 서명 부분은 Windows 값과 비교하면 안 된다. 우리는 SDIO처럼 계산해 기본 제공 INF를 서명 없음으로 보기 때문이다.

In the code: DriverService.cs InfRecord.PickInstall/FeatureScore, 색인 "drvidx" "4"; native/src/engine.cpp PickInstall. 비교: Get-PnpDeviceProperty -KeyName DEVPKEY_Device_DriverRank 와 DeviceInfo.CurrentRank.
