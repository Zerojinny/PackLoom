---
title: "다른 PC에서 drvsetup이 설치할 것 없다며 바로 닫히던 원인은 팩 수정 시각이 바뀌어 색인이 버려지고 7-Zip이 없어 팩을 못 읽은 것이라 7-Zip을 exe에 내장했다"
author: Zerojinny
date: 2026-12-15
branch: master
cost: { minutes: 34, tokens: 142535 }
id: l-9038a494
scope: repo
status: active
src: agent
touches:
  - README.md
  - build.cmd
  - manual.ko.md
  - src/DriverService.cs
  - src/Program.cs
  - third_party/7zip/7z.dll
  - third_party/7zip/7z.exe
  - third_party/7zip/License.txt
  - src/DriverPack.cs
  - src/MainForm.cs
---

증상: drvsetup(AutoInstall=1)을 다른 PC에서 돌리면 "설치할 드라이버 없음"으로 창이 바로 닫히는데, 같은 팩을 풀어 장치 관리자로 업데이트하면 설치됨.

## Decided
- 원인은 설치 규칙이 아니라 팩을 못 읽은 것. `drvinst list .\drivers`의 skipped 줄("reading a .7z needs 7-Zip")로 확인했다. 진단은 먼저 그 PC에서 drvinst list를 돌려 볼 것.
- .drvidx 색인은 헤더의 팩 크기와 LastWriteTimeUtc(100ns 단위)가 정확히 같아야 쓰인다. 팩을 다른 PC로 옮기며 수정 시각이 바뀌면 색인은 stale로 버려지고 팩에서 INF를 직접 읽는다. 이 단계만 7-Zip이 꼭 필요했다(설치 때 풀기는 원래 tar.exe 대체가 있었음).
- 해결: 7-Zip(7z.exe, 7z.dll, License.txt)을 exe에 리소스로 내장. 설치된 7-Zip이 먼저, 없으면 실행마다 새 %TEMP% 폴더에 풀어 쓰고 종료 때 지움. 그것도 실패하면 .7z의 INF/CAT은 tar.exe로 읽음.

## Tried and ruled out
- 처음엔 "순위가 같으면 더 새 드라이버도 설치 안 함"(SDIO 기본, selftest "newer alone is not enough") 규칙을 의심했지만, 사용자가 원인부터 확인하기로 했고 실제 원인은 7-Zip 부재였다. 그 규칙은 바꾸지 않았다.

## Watch out
- 내장 7-Zip을 임시 폴더에 고정 이름으로 두고 재사용하지 말 것: drvsetup은 관리자로 돌아서 바꿔치기된 파일을 관리자 권한으로 실행하게 된다.
- tar.exe 패턴은 대소문자를 구분한다: "*.[iI][nN][fF]".
- 7-Zip은 LGPL: 배포 시 License.txt를 함께 줘야 해서 같이 내장했다.

In the code: Find7z / Embedded7z / ReadPack / LoadIndex (src/DriverService.cs), build.cmd SEVENZIP, third_party\7zip\.
