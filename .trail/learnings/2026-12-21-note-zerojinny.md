---
title: "드라이버팩 만들기가 끝나면 알림창으로 알리고, 그 창에서 로그를 열 수 있게 한다"
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 15, tokens: 29927 }
id: l-3ea5d986
scope: repo
status: active
src: agent
touches:
  - lang/en.txt
  - src/PackForm.cs
  - src/DriverPack.cs
  - src/MyPacks.cs
  - src/Theme.cs
---

## Decided
- 사용자 요청: 팩 만들기가 끝나면 알림창을 띄운다. 완료 안내는 원래 상태 줄에 두는 것이 이 프로젝트의 기준이지만, 이 작업은 수십 분 걸려 자리를 비우기 쉬워서 예외로 했다.
- 창에는 만든 팩, 건너뛴 팩, 실패한 팩의 수와 걸린 시간을 보인다. 실패가 있으면 경고 아이콘, 없으면 안내 아이콘을 쓴다.
- 단추는 "로그 보기"와 "닫기"다. 처음 선택된 단추는 "닫기"라서 Enter와 Esc로는 로그를 열지 않는다. 로그 보기는 접힌 로그를 펼치고 맨 끝으로 간다(기존 로그 단추를 누르는 것과 같다).

## Tried and ruled out
- 걸린 시간을 번역 문구 안의 서식으로 넣기(T("걸린 시간 {0:h\\:mm\\:ss}")): tools/lang-check.ps1이 C# 문자열의 \\를 풀지 않아 "빠짐"과 "안 쓰임"으로 잘못 보고했다. 그래서 시간은 문구 밖에서 h\:mm\:ss로 만들어 {0}에 넣는다.

## Watch out
- 다시 만들기로 지울 예전 팩이 남으면, 이 알림창을 닫은 다음에 지울지 묻는 창이 이어서 나온다.
- trail check가 ShowLog 주석을 후보 단추 위치에 관한 러닝과 낱말이 겹친다고 충돌로 보고한다. 실제 충돌은 아니다.

In the code: the end of the make job loop and ShowLog in src/PackForm.cs; Dark.Message (yes/no labels) in src/Theme.cs.
