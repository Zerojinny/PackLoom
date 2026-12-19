---
title: "설치하는 동안 장치마다 단계를 보여 주고, 방금 설치했는데 다시 권장되는 장치는 이유를 적고 체크하지 않는다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 15, tokens: 145726 }
id: l-089c06ee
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
  - src/Workbench.cs
  - README.md
---

## Decided
- 사용자 요청: 설치 중인 장치를 강조하고 설치가 끝나면 목록에서 뺀다. 실패한 장치는 빨간색으로 남기고, 상태 줄에 "설치 중 (3/15): 이름"을 쓴다.
- 설치 뒤 다시 검색했을 때 같은 드라이버가 또 권장되면 "설치 실패 (코드 N)", "적용 안 됨", "재부팅 후 적용"으로 표시하고 자동으로 체크하지 않는다. 표시가 없으면 사용자는 "설치해도 다시 나온다"고만 느끼기 때문이다.
- "적용 안 됨"을 실패와 나눈다. pnputil은 드라이버를 저장소에 넣기만 하고 Windows가 지금 드라이버를 계속 써도 0을 돌려주기 때문이다.
- 이 기록은 창을 닫으면 사라진다. 파일에 남기지 않는다.

## Tried and ruled out
- 설치 중인 행을 굵은 글씨로 강조하기: 설치 창의 표는 굵은 행을 종류 줄로 보고 첫 칸만 그려서 상태와 판단이 비었다. 그래서 바탕색과 왼쪽 막대를 쓴다.
- "지난 설치 실패", "설치했지만 적용 안 됨" 같은 긴 문구: driverpack_creator 설치 창의 판단 칸에서 잘려 짧게 줄였다.

## Watch out
- 압축을 푼 뒤에는 기다리는 장치를 "대기 중"으로 되돌려야 한다. 그러지 않으면 이미 푼 장치가 계속 "푸는 중"으로 보인다.
- 전체 추출(/all)은 장치를 고르지 않으므로 단계 표시가 없다.
- drvsetupxp는 Windows 설치 함수를 직접 부르기 때문에 가짜 pnputil로 시험할 수 없다. 저장소 밖에 native, lang, third_party, src/packloom.ico를 복사하고 InstallInf가 기다렸다가 코드만 돌려주게 바꿔 빌드하면 창을 안전하게 시험할 수 있다.
- C# 창은 PowerShell 리플렉션으로 설치를 시험하면 진짜 pnputil이 불린다. exe 사본 옆에 가짜 pnputil.exe를 두고 따로 실행한 뒤 PrintWindow로 찍는다.

In the code: InstallProgress/InstallStep, MainForm.ShowProgress, ShowStep, Verdict, Outcome, _tried; Workbench.Table의 marked; native InstallSettings.step, app.cpp의 ShowStep, Verdict, Outcome, g.tried.
