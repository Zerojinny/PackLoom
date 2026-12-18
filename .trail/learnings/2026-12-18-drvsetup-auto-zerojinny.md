---
title: drvsetup /auto는 클릭을 기다리는 창을 띄우지 않고 결과를 상태 줄 맨 앞에 남긴다
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 1, tokens: 5717 }
id: l-af63c07c
scope: repo
status: active
src: agent
touches:
  - src/MainForm.cs
  - native/src/app.cpp
---

## Decided
- 사용자 요청: drvsetup을 /auto(또는 ini AutoInstall=1)로 돌릴 때는 실패 경고 창도, 설치 결과 창도 띄우지 않는다. 무인 설치가 창 하나 때문에 멈추면 안 되기 때문이다. 실패는 로그와 상태 줄에, 결과는 설치 뒤 다시 검색한 상태 줄 맨 앞에 "설치 결과: … ·"로 붙인다.
- 무인 여부는 Unattended = _autoInstall(자동 미리보기~설치 시작 전) || _autoRun(자동 설치 중)으로 본다.
- 결과는 _installResult에 두고, 다시 검색을 시작할 때 한 번 꺼내 지운다. 검색이 실패해도 예전 결과가 다음 검색에 남지 않게 하려는 것이다.
- 재부팅 예약 실패는 따로 창을 띄우지 않고 설치 결과에 넣는다(수동이면 결과 창 하나, /auto면 상태 줄).
- 재부팅 안내 창("n초 뒤 재부팅합니다")은 /auto에서도 남긴다. Windows 카운트다운이 이 창과 상관없이 진행되기 때문이다. 이 창까지 없애려면 ini RebootSilent=1.
- drvsetupxp도 같은 규칙이다(g.autoPending, g.installResult).

## Watch out
- 설치가 끝나면 장치를 다시 검색하면서 상태 줄을 덮어쓴다. 그래서 결과를 상태 줄에 바로 쓰면 사라진다.

In the code: src/MainForm.cs Unattended, _autoRun, _installResult, Fail, Rescan, Install; native/src/app.cpp Installed, WM_APP_PREVIEWED.
