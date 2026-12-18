---
title: "화면 번역은 한국어 문구를 열쇠로 쓰고, 빠진 문구는 영어로 보여 주며, 자리 표시가 다른 번역은 쓰지 않는다"
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 39, tokens: 556028 }
id: l-a614312c
scope: repo
status: active
src: agent
touches:
  - README.md
  - lang/en.txt
  - manual.ko.md
  - src/DriverPack.cs
  - src/DriverService.cs
  - src/Lang.cs
  - src/ListsForm.cs
  - src/MyPacks.cs
  - src/MyPacksForm.cs
  - src/PackForm.cs
---

## Decided
- 사용자 선택: 언어는 한국어와 영어, 번역은 exe에 넣고 exe 옆 lang 폴더의 파일이 우선한다. 빌드 없이 언어를 더하거나 문구를 바꿀 수 있기 때문이다.
- 코드의 한국어 문구를 그대로 열쇠로 쓴다. 코드를 읽기 쉽고, C#과 C++ 판이 같은 번역 파일을 함께 쓸 수 있기 때문이다.
- 빠진 문구는 영어로, 영어에도 없으면 한국어로 보여 준다. 자리 표시({0}, %s)가 원문과 다른 번역은 버린다. 번역 파일의 실수로 설치가 멈추면 안 되기 때문이다.
- 이어 붙인 문장은 한 문장으로 쓴다. 언어마다 어순이 다르기 때문이다. 개수는 "Devices: 3"처럼 써서 영어 복수형을 피한다.
- 화면 문구로 상태를 판단하지 않는다. "같음 ("으로 시작하는지 보던 곳은 번역하면 깨지기 때문에 별도 값으로 바꿨다.

## Tried and ruled out
- 설정 창 언어 상자의 잘린 아래쪽을 MinimumSize나 핸들을 미리 만드는 방법으로 고치기: 효과가 없었다. ComboBox는 MinimumSize의 높이를 무시하고, 테마가 줄 높이를 잰 뒤에 상자를 키우기 때문이다. 아래 여백으로 자리를 남겼다.

## Watch out
- C++ 판은 %s, %d의 순서도 원문과 같아야 한다. printf가 인수를 순서대로 읽기 때문이다.
- 한국어 문구를 비교하는 자체 시험은 먼저 원문으로 고정해야 한다. 안 그러면 영어 Windows에서 실패한다.
- 드라이버팩 창의 위 막대는 한 줄이라 단추 이름이 길면 넘친다. 영어 이름은 짧게 쓴다.
- 장치 종류 이름은 Windows가 주므로 고른 언어와 상관없이 Windows 언어로 나온다.

In the code: src/Lang.cs (T, Korean, SameHoles), native/src/engine.cpp (T, LoadLanguage, PrintfSpecs), lang/en.txt, tools/lang-check.ps1(문구를 바꾼 뒤 실행), ini Language=auto|ko|en|<코드>, PackUpdate.Moved, PackForm의 fitSearch, MainForm.EditSetupSettings.
