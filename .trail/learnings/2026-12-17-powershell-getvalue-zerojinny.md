---
title: PowerShell 시험 스크립트에서 창의 목록 필드는 함수로 돌려받지 말고 GetValue로 바로 읽는다
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 13, tokens: 96919 }
id: l-9140bde7
scope: repo
status: active
src: agent
touches:
  - README.md
  - manual.ko.md
  - src/MainForm.cs
  - src/Workbench.cs
  - native/src/app.cpp
  - src/ListsForm.cs
  - src/PackForm.cs
  - src/Theme.cs
  - src/MyPacksForm.cs
---

## Decided
- 화면 밖 GUI 시험 스크립트(PowerShell + 리플렉션)에서 HashSet, List 같은 목록 필드는 `$t.GetField(name, flags).GetValue($form)`를 변수에 바로 받아 쓴다. 이렇게 받은 것은 창이 쓰는 진짜 목록이라, 나중에 개수를 다시 읽으면 바뀐 값이 나온다.
- 설치 창의 종류 줄 체크(장치 관리자식 묶음)는 이 방식으로 확인했다. 디스크 드라이브 줄을 풀면 체크한 장치가 10개에서 3개로 줄고, 다시 체크하면 10개로 돌아온다.

## Tried and ruled out
- `function Get-F($o,$n){ $t.GetField($n,$bf).GetValue($o) }`처럼 함수로 돌려받는 방식: PowerShell이 함수 출력의 컬렉션을 풀어 그 순간의 배열 복사본을 돌려준다. 그래서 `_ticked.Count`가 늘 같은 값으로 보였고, 종류 줄 체크가 동작하지 않는다고 잘못 판단했다. 체크 표시는 바뀌는데 개수가 그대로면 이 문제를 먼저 의심한다.

## Watch out
- Dictionary(IDictionary)는 풀리지 않아서 함수로 받아도 ContainsKey가 맞게 동작한다. 그래서 같은 스크립트 안에서 어떤 필드는 맞고 어떤 필드는 틀려 헷갈린다.
- 함수로 꼭 받아야 하면 `return ,$value`처럼 쉼표를 붙여 풀리지 않게 한다.
- 설치 창 시험에서 설치 전용 모드(installOnly=true)에 소스를 주면 자동 미리보기 뒤 자동 설치로 이어질 수 있다. 시험은 일반 모드에서 Preview만 리플렉션으로 부른다.

In the code: 시험 스크립트 예(scratchpad shot9.ps1 방식): MainForm(source, false) → Preview → _devices의 종류 줄(Tag가 DeviceInfo가 아닌 줄) Checked 토글 → _ticked 개수 확인. 관련 코드: src/MainForm.cs FillDevices, ClassRows, SyncClassTicks.
