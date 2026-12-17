---
title: "설치 창과 drvsetup도 드라이버팩 창의 시안 B 부품으로 그리고, 표를 채운 뒤 열 너비를 다시 맞춘다"
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 1, tokens: 3331 }
id: l-8600ae3e
scope: repo
status: active
src: agent
touches:
  - src/MainForm.cs
  - src/Workbench.cs
  - manual.ko.md
---

## Decided
- 사용자 요청으로 설치 창(driverpack_creator의 설치 창)과 drvsetup도 드라이버팩 창과 같은 시안 B 부품(WbButton, SearchBox, Wb.NavList, Wb.Table, Dot, 로그 ▸ 줄)을 쓴다. 두 창은 MainForm을 함께 쓴다.
- 소스와 풀 폴더는 화면에 없는 TextBox에 그대로 두고(설치·관리자 다시 실행·설정 창이 그 값을 읽음), 위 막대의 "소스 ▾", "풀 폴더 ▾" 메뉴 단추가 그 값을 보여 주고 바꾼다. 설치 후 삭제도 화면에 없는 CheckBox에 두고 풀 폴더 메뉴의 체크 항목으로 바꾼다.
- 설치 창의 로그는 오른쪽 패널에서 빼고 드라이버팩 창처럼 아래 0 px 줄로 두어 "로그 ▸"로 연다. 상태 줄은 두 줄까지 보이고 넘치면 말줄임과 툴팁으로 보인다(drvsetup은 로그가 없다).

## Watch out
- 행이 늘어 세로 스크롤 막대가 생겨도 ListView는 Resize를 보내지 않는다. 그래서 FillDevices 뒤에 Wb.Fit을 BeginInvoke로 부른다.
- 열을 줄여도 ListView는 예전 너비로 만든 가로 스크롤 막대를 그대로 둔다(GetScrollInfo로 보면 max가 예전 합계 그대로). BeginUpdate/EndUpdate로 다시 그려야 범위를 다시 계산한다. 그래서 Wb.Fit은 그 사이에서 너비를 맞추고, 폭은 1 px 남긴다.
- Wb.Table은 셀 글자에 '\n'이 있으면 둘째 줄을 작은 mono 회색으로 그린다. 행 높이는 Table 다음에 붙인 SmallImageList(1 px 폭, 54 px 높이)가 정한다.

In the code: src/MainForm.cs (생성자, ShowSource/ShowExtract/LastName, FillDevices의 Wb.Fit), src/Workbench.cs (Table 둘째 줄, TableLook.Fill, Wb.Fit), manual.ko.md 4장.
