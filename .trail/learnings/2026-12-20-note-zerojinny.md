---
title: "필요한 것만 남기기는 체크한 것 중에서만 고르고, 남은 것은 직접 고른 것으로 기록한다"
author: Zerojinny
date: 2026-12-20
branch: master
cost: { minutes: 11, tokens: 85988 }
id: l-ddb80834
scope: repo
status: active
src: agent
touches:
  - README.md
  - lang/en.txt
  - manual.ko.md
  - src/DriverPack.cs
  - src/DriverService.cs
  - src/ListsForm.cs
  - src/MyPacks.cs
  - src/PackForm.cs
  - src/Theme.cs
---

## Decided
- 공유받은 목록을 내 PC에 맞게 줄일 때는 체크한 INF만 후보로 쓴다. 소스 전체에서 고르면 기존 PC 장치 고르기와 같아지고, 목록을 만든 사람의 선택이 사라지기 때문에.
- 남은 INF는 PC가 고른 것이 아니라 직접 고른 것으로 팩 기록에 남긴다. PC가 고른 것으로 적으면 다음 업데이트 때 목록 밖의 드라이버로 바뀔 수 있기 때문에.
- 맞는 것이 하나도 없으면 체크를 그대로 둔다. 풀린 체크를 되돌리는 기능이 없기 때문에.

## Tried and ruled out
- 화면 밖 창을 DoEvents와 Sleep 반복으로 돌려 시간을 재면 16~20초가 나왔다. 실제 메시지 루프(Application.Run)에서는 0.8초였기 때문에 프로그램이 느린 것이 아니라 시험 코드 탓이었다.

## Watch out
- 체크하지 않은 줄은 빼지 말고 빈 기록으로 넘겨야 한다. 줄 번호로 결과를 되돌려 받기 때문에.
- 남긴 뒤 다른 PC를 추가하면 남길 때 쓴 PC 정보도 팩 기록에 들어간다.

In the code: src/PackForm.cs PickForPcs(files, keep), Make()의 _pcPaths 검사.
