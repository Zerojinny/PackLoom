---
title: "필요한 것만 남길 때는 서명이 그 PC의 Windows에 맞지 않는 드라이버를 빼고, 뺀 것을 알린다"
author: Zerojinny
date: 2026-12-20
branch: master
cost: { minutes: 12, tokens: 89692 }
id: l-1d5d4171
scope: repo
status: active
src: agent
touches:
  - README.md
  - lang/en.txt
  - manual.ko.md
  - src/DriverPack.cs
  - src/PackForm.cs
  - src/DriverService.cs
---

## Decided
- 필요한 것만 남기기에서는 카탈로그 서명이 PC의 Windows에 맞지 않는 드라이버를 남기지 않는다. 사용자가 그렇게 정했고, 공유받은 목록에는 예전 Windows용 드라이버가 섞여 있기 때문에.
- 뺀 개수는 상태 줄에, 이름은 로그에 적고 장치의 후보에는 남겨 둔다. 사용자가 보고 직접 다시 고를 수 있어야 하기 때문에.
- 기존 PC 장치로 고르기는 그대로 둔다. 요청이 남기기에 관한 것이었기 때문에.

## Watch out
- 설치 프로그램이 서명이 안 맞는 드라이버를 건너뛰는 것은 장치에 이미 드라이버가 있을 때뿐이다. 드라이버가 없거나 문제가 있는 장치에는 설치를 시도하기 때문에, 새로 깐 PC용 팩에서는 뺀 것이 아쉬울 수 있다.
- 뺀 개수는 서명을 안 보고 한 번 더 고른 결과와의 차이로 센다. 서명이 안 맞는 후보를 모두 세면 어차피 안 골랐을 것까지 들어가기 때문에.

In the code: src/DriverPack.cs PickForPcs(signedOnly), src/PackForm.cs PickForPcs(files, keep), src/DriverService.cs ShouldInstall. 예: brlinkusb.inf (Windows 7 이하 서명).
