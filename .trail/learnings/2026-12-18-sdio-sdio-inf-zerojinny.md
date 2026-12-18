---
title: "SDIO와 장치 목록이 다르게 보여도 대부분 오류가 아니다: 온라인 팩, 드라이버 없는 정상 장치, SDIO가 놓친 INF를 먼저 확인한다"
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 1, tokens: 3899 }
id: l-1fb8e6f3
scope: repo
status: active
src: agent
---

## Decided
- 드라이버는 없지만 Windows가 정상이라고 하는 장치는 설치 창에 보이지 않는다. 설치 창은 문제가 있거나 설치할 드라이버가 있는 장치만 보여 주기 때문이다. SDIO는 이런 장치(블루투스 이어폰의 JL_SPP)를 "드라이버팩에서 발견되지 않음"으로 보여 준다.
- SDIO의 "(인터넷)"은 받지 않은 온라인 팩에서 찾은 것이라 우리 목록과 다를 수 있다.

## Tried and ruled out
- 장치 이름으로 비교하기: 우리는 Windows의 장치 이름을, SDIO는 INF의 이름을 보여 주기 때문에 같은 장치가 달라 보인다(PCI Express 루트 복합 = Pci Bus). INF 경로와 버전으로 비교한다.

## Watch out
- SDIO는 업데이트하면서 팩을 지우기도 한다. 2026-12-18에 쓰기 차단 INF가 든 디스크 팩(DP_DiskDrive)을 지워, 같은 날 앞뒤의 시험 결과가 달라졌다. 로그의 "Deleting drivers\..."를 확인한다.
- 한국어 Windows의 SDIO는 로컬 팩에 있는 일부 INF를 놓친다. 색인 중 unicode2ansi 오류가 나는 것이 원인으로 보인다(추정). 우리는 그런 INF를 팩에서 직접 읽어 찾는다.

In the code: MainForm.cs Needed, DriverService.cs ReadSdioIndex(unparsed)/PickedRecords. SDIO 로그: <SDIO>\logs\*_log.txt, 후보 표의 packname/score 열.
