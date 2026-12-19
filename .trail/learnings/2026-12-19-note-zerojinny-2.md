---
title: "설치가 끝나면 알림창 없이 상태 줄에 결과를 보이고, 더 설치할 것이 없으면 설치 버튼이 마침이 된다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 22, tokens: 166536 }
id: l-a730bf5a
scope: repo
status: active
src: agent
touches:
  - lang/en.txt
  - manual.ko.md
  - native/src/app.cpp
  - src/MainForm.cs
  - src/Workbench.cs
---

## Decided
사용자 요청: 설치가 끝났을 때 뜨던 결과 알림창을 없앴다. 결과는 설치 뒤 다시 검색한 상태 줄 맨 앞에 "설치 결과: ..."로 나온다. 경고 창이 사라진 만큼 실패가 묻히지 않도록 drvsetup의 상태 점을 빨간색으로 바꾼다.
더 설치할 드라이버가 없으면 설치 버튼이 "마침"이 되고 누르면 창이 닫힌다. 장치를 다시 체크하거나 전체 추출을 켜면 "설치"로 돌아온다.
재부팅 예약 창은 남겼다. 그 창에서 재부팅을 취소할 수 있어야 하기 때문이다.

## Tried and ruled out
상태 줄에 실패 안내까지 모두 넣는 것: 두 줄(drvsetupxp는 한 줄)을 넘어 뒤가 잘렸다. 그래서 drvsetupxp의 실패 안내는 로그로 옮기고 마지막 문장을 줄였다.

## Watch out
"마침"은 모두 성공했다는 뜻이 아니다. 이 창에서 이미 시도한 장치는 다시 자동 체크하지 않으므로, 실패한 장치가 남아 있어도 마침이 된다.
drvsetup에는 로그가 없어, 풀어둔 드라이버의 폴더 경로는 설치 뒤에 더는 보이지 않는다.
창 시험을 동시에 돌릴 때 가짜 pnputil이 같은 기록 파일에 쓰면 충돌해 엉뚱한 실패 코드가 나온다. 시험마다 폴더를 나눈다.

In the code: src/MainForm.cs (NothingLeft, UpdateInstallButton, _installResult, _installFailed, SetBusy), src/Workbench.cs (Dot.Failed), native/src/app.cpp (NothingLeft, Installed, g.installResult)
