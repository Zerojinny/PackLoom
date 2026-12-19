---
title: "Windows 기본 드라이버는 카탈로그 이름이 없어도 서명된 것으로 계산하고, 설치할 장치는 새 드라이버의 제품 이름으로 보인다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 1, tokens: 2566 }
id: l-b40261ab
scope: repo
status: active
src: agent
touches:
  - lang/en.txt
  - manual.ko.md
  - native/src/app.cpp
  - native/src/engine.cpp
  - native/src/engine.h
  - src/DriverService.cs
  - src/MainForm.cs
---

## Decided
- Windows에 들어 있는 INF는 순위를 계산할 때 항상 서명된 것으로 본다. 시스템 카탈로그로 서명돼 INF에 CatalogFile이 없는 경우가 많기 때문이다. 서명 없음 벌점을 주면 순위가 같은 팩 드라이버가 늘 더 맞아 보이고, 설치해도 Windows가 기본 드라이버를 계속 쓰면 같은 장치가 다시 추천된다.
- 설치 권장 장치가 드라이버 없이, 또는 Windows 기본 드라이버로 동작하면 목록에 새 드라이버의 제품 이름을 쓴다. 사용자가 RTX 3060 Ti가 "Microsoft 기본 디스플레이 어댑터"로 보인다고 알렸기 때문이다. 지금 이름은 툴팁에 남긴다.

## Tried and ruled out
- 모든 설치 권장 장치의 이름을 바꾸기: 제조사 드라이버가 있는 장치는 지금 이름이 이미 좋고, "(COM3)" 같은 번호가 사라지기 때문에 뺐다.

## Watch out
- 순위를 검증할 때 FeatureScore 바이트만 비교하면 서명 부분의 오류를 놓친다. 이전 확인이 그래서 이 문제를 잡지 못했다. 서명까지 함께 비교한다.
- 순위가 같고 날짜만 새로운 제조사 드라이버는 이제 Windows 기본 드라이버를 자동으로 대신하지 않는다.
- INF의 이름이 더 나쁠 때도 있다. "PCI Express 루트 복합"이 "Pci Bus"로 보인다.
- 사용자의 다른 PC에서 BattMonDRV 설치가 적용되지 않은 이유는 확인하지 못했다. 팩에 WdfCoInstaller01009.dll이 없는 것이 원인일 수 있고, 그 PC의 setupapi.dev.log로 알 수 있다.

In the code: HwidSet.IsInBox (oem<N>.inf가 아닌 설치된 INF), HwidSet.Match의 inBox, DriverService.NameFor, MainForm.NameOf/NameNow; native engine.cpp의 IsInBox, NameFor와 app.cpp의 NameNow. 비교 값은 DEVPKEY_Device_DriverRank >> 16.
