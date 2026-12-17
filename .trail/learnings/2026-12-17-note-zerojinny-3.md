---
title: "단추의 최소 너비는 선호 너비에도 반영해야 자동 크기 표에서 잘리지 않는다"
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 15, tokens: 24712 }
id: l-62ffddda
scope: repo
status: active
src: agent
touches:
  - src/MainForm.cs
  - src/PackForm.cs
  - src/Workbench.cs
  - README.md
  - manual.ko.md
  - src/Program.cs
  - src/ListsForm.cs
  - src/Theme.cs
---

## Decided
- 단추 부품(WbButton)이 알려 주는 선호 너비는 MinimumSize.Width보다 작지 않게 한다. 자동 크기(AutoSize) 열을 가진 TableLayoutPanel은 칸 너비를 컨트롤의 선호 너비로 정하고 MinimumSize는 보지 않는다. 그래서 칸이 단추보다 좁아지고, 단추가 칸 밖으로 넘친 부분이 잘린다.
- 부품 한 곳에서 고쳐서 최소 너비를 쓰는 모든 단추(설치, 팩 만들기, 다시 만들기)에 함께 적용했다.

## Tried and ruled out
- 단추마다 MinimumSize를 지우거나 크기를 직접 정하는 방법: "설치 (n)"처럼 글자가 바뀌면 너비가 흔들리고, 같은 문제가 다른 단추에서 다시 생긴다.

## Watch out
- 글자가 짧은 단추일수록 잘 드러난다("설치"). 단추 글자를 줄이거나 막대에 단추를 더할 때는 화면 밖에서 아래 막대를 찍어 오른쪽 끝을 확인한다.
- 한 PowerShell 프로세스에서 설치 창(설치 전용 모드)을 연 뒤 다른 창을 이어서 열면 스크립트가 멈출 수 있다. 창마다 따로 실행해 찍는다.

In the code: src/Workbench.cs WbButton.GetPreferredSize (Math.Max(..., MinimumSize.Width)); MinimumSize users: MainForm _install, PackForm _make, MyPacksForm _rebuild; bars built with Dark.Row (src/Theme.cs).
