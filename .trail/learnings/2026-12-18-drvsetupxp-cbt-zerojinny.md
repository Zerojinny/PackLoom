---
title: "drvsetupxp의 종류 줄은 목록의 한 행으로 넣고, 메시지 상자 단추 이름은 CBT 훅으로 바꾼다"
author: Zerojinny
date: 2026-12-18
branch: master
cost: { minutes: 11, tokens: 115296 }
id: l-744ed6b5
scope: repo
status: active
src: agent
touches:
  - manual.ko.md
  - native/src/app.cpp
  - native/src/engine.cpp
  - native/src/engine.h
  - README.md
  - src/MainForm.cs
  - src/Theme.cs
  - src/Workbench.cs
---

## Decided
- drvsetup(C#)의 장치 종류별 목록을 drvsetupxp(Win32 ListView)로 옮길 때, 종류 줄은 ListView 그룹이 아니라 목록의 한 행(lParam = -1)으로 넣는다. 그룹 머리에는 체크박스를 달 수 없어서 "종류 줄 체크 = 그 종류 모두"를 만들 수 없다. 굵은 글씨는 NM_CUSTOMDRAW(CDDS_ITEMPREPAINT에서 lItemlParam < 0이면 굵은 글꼴, CDRF_NEWFONT)로 그린다.
- 체크 연동은 LVN_ITEMCHANGED에서 상태 이미지가 바뀐 것만 보고, 코드가 체크를 바꾸는 동안은 g.filling으로 막는다. 설치할 때는 lParam < 0인 행을 건너뛴다.
- 메시지 상자 단추 이름("설치/취소", "재부팅/재부팅 취소")은 WH_CBT 훅의 HCBT_ACTIVATE에서 SetDlgItemText로 바꾼다. TaskDialog는 Vista 이후에만 있어 XP용 판에는 못 쓴다.
- drvsetup은 고급 단추로 고른 드라이버 열을 보여 주지만 drvsetupxp에는 고급이 없다. 그래서 고른 드라이버 열은 늘 보이게 두고(키보드로도 읽히게), 긴 영어 이유 열만 빼서 마우스 오버(LVS_EX_INFOTIP, LVN_GETINFOTIPW)로 옮겼다.

## Tried and ruled out
- UI Automation으로 이 목록의 항목을 읽거나 체크하기: 목록이 Pane으로만 보이고 항목이 나오지 않았다.

## Watch out
- 실제 창을 시험할 때는 상대 프로세스에 VirtualAllocEx로 LVITEMW를 만들고 LVM_GETITEMTEXTW(0x1073), LVM_SETITEMSTATE(0x102B)를 보낸다. 체크 상태는 LVM_GETITEMSTATE(0x102C, 마스크 0xF000)만으로 읽힌다. PowerShell Add-Type의 FindWindowExW는 CharSet.Unicode를 주지 않으면 컨트롤을 못 찾는다(0 반환).
- 종류 이름은 SP_DEVINFO_DATA.ClassGuid로 SetupDiGetClassDescription을 부른다. 클래스가 없는 장치(GUID_NULL)는 기타 장치({4d36e97e-…})로 묶는다. C#의 실시간 검색도 같다.

In the code: native/src/app.cpp FillList, SyncClassTicks, RowParam, WM_NOTIFY(LVN_ITEMCHANGED, LVN_GETINFOTIPW, NM_CUSTOMDRAW), Ask/RenameButtons, ShortReason, InfLine; native/src/engine.cpp ClassDescription, Scan(driverVersion, className).
