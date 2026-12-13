---
title: "모든 창이 같은 인스펙터 배치(시안 F)를 쓰고, 메인 창은 '모든 장치 보기' 체크와 메뉴 막대 대신 왼쪽 목록과 도구 메뉴를 쓴다"
author: Zerojinny
date: 2026-12-13
branch: master
cost: { minutes: 9, tokens: 197081 }
id: l-44fc5e62
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverPack.cs
  - src/PackForm.cs
  - src/Theme.cs
  - src/MainForm.cs
  - src/ListsForm.cs
---

## Decided
- 메인 창, 드라이버팩 창, 목록 관리 창이 같은 틀: 위 막대(제목, 소스/폴더, 메뉴 단추, 찾기), 왼쪽 목록, 가운데 내용, 오른쪽 인스펙터와 로그, 아래 실행 막대(주 동작은 주황). 대화상자는 단추를 아래 막대(Panel 색)에 둔다.
- 메인 창: 메뉴 막대(색인/도구/설정)를 "도구 ▾" 한 메뉴로 합쳤다. "모든 장치 보기" 체크는 왼쪽 목록(설치할 장치 / 문제 장치 / 모든 장치 / 장치 종류별)으로 바꿨다.
  "설치할 장치"는 문제 장치 + 설치 권장 + 체크한 장치라서, 체크한 장치가 보이지 않게 설치되는 일이 없다는 예전 규칙을 지킨다. 다른 보기(종류별, 찾기)에서는 체크가 숨을 수 있지만 상태 줄과 설치 단추에 개수가 나온다.
- 소스는 메인 창에서 텍스트 상자로 남겼다(WIM 이미지 번호 "경로:2"를 직접 쓰고, 끌어다 놓기도 받기 위해). 드라이버팩 창처럼 메뉴 단추로 바꾸지 않았다.
- 목록 관리 창: 파일 목록 열은 파일·장치 수·PC만, Windows·사양 키·수정 시각은 오른쪽 인스펙터로 옮겼다.

## Watch out
- 메뉴 막대가 없어져 Alt+I/T/S 단축키가 사라졌다.
- 공용 부품(Row, Caption, Heading, AddMenu, MenuButton, ButtonBar, NavList/DrawNav, NavItem)은 Theme.cs의 Dark에 있다. 왼쪽 목록을 새로 만들 때는 Dark.NavList를 쓴다.

In the code: src/MainForm.cs (RefreshNav, FillDevices, ShowInspector), src/ListsForm.cs (ShowDevices), src/Theme.cs (Dark.ButtonBar, Dark.NavList).
