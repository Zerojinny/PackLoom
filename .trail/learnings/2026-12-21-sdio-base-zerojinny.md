---
title: "SDIO base에 쓰지 못하면 먼저 쓰기 권한을 의심하고, 쓰기 전에 알아본 뒤 알기 쉬운 말로 알린다"
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 1, tokens: 2129 }
id: l-9fd01b36
scope: repo
status: active
src: agent
touches:
  - src/WimBase.cs
  - lang/en.txt
---

## Decided
- WIM에 쓰기 전에 파일을 쓰기로 한 번 열어 본다. 막혀 있으면 wimlib 오류 대신 이유를 알려 준다. wimlib은 권한이 없을 때와 다른 프로그램이 잡고 있을 때 모두 "error 47: Failed to open a file"만 알려서, 사용자가 무엇을 해야 할지 알 수 없기 때문이다.
  - UnauthorizedAccessException이면 "쓸 권한이 없으니 관리자 권한으로 실행하라"고 알린다.
  - IOException(공유 위반)이면 "다른 프로그램이 읽고 있으니 끝난 뒤 다시 하라"고 알린다.
- 사용자는 권한을 바꾸지 않고, WIM에 쓸 때만 PackLoom을 관리자 권한으로 실행하기로 했다. 읽기는 일반 권한으로도 되기 때문이다.

## Tried and ruled out
- 오류 47을 7-Zip 탓으로 본 것: PackLoom이 시작하며 마지막 소스인 WIM을 7-Zip으로 읽는 시각과 겹쳐서 그렇게 판단했지만, 틀렸다. 실제 원인은 드라이브에 붙은 높은 권한 수준(High Mandatory Level)의 쓰기 금지 표시였다. 관리자 권한인 Claude 세션에서는 쓰기 시험이 통과해서 처음에는 이 원인이 보이지 않았다.

## Watch out
- Claude 세션이 관리자 권한이면 쓰기 권한 문제가 재현되지 않는다. "액세스가 거부되었습니다"나 오류 47이 나오면 icacls로 파일과 드라이브에 붙은 Mandatory Label부터 확인한다.

In the code: Wimlib.With in src/WimBase.cs (the check before wimlib_open_wim with OpenWriteAccess); texts in lang/en.txt.
