---
title: "드라이버팩 만들기는 INF 폴더 단위로 담고, 큰 목록은 가상 ListView로 체크를 관리한다"
author: Zerojinny
date: 2026-12-10
branch: master
cost: { minutes: 19, tokens: 290052 }
id: l-63c44cbb
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverService.cs
  - src/MainForm.cs
  - src/Program.cs
  - src/DriverPack.cs
  - src/PackForm.cs
  - build.cmd
---

## Decided
- 사용자 요청: 드라이버팩 만들기(GUI 도구 메뉴). 폴더/팩의 INF를 모두 나열하고, OS·아키텍처·장치 종류·제공자 값으로 한꺼번에 선택/해제, zip/7z/wim 한 파일 또는 장치 종류별·원본 팩별 여러 파일로 만든다.
- 담는 단위는 설치와 같은 "INF의 폴더(하위 폴더 포함)". 같은 폴더의 다른 INF도 같이 들어간다. 폴더 소스의 팩은 팩 이름 폴더 아래로.
- OS는 .cat OSAttr(서명된 Windows)로 정한다. 없으면 모델 섹션 장식 최소 버전("10/11+"), 그것도 없으면 "미지정". OSAttr 6.4(Win10 프리뷰)는 10/11로 본다. 아키텍처는 실제로 있는 모델 섹션 장식에서(장식 없음/NT = x86).
- 장치 종류·제공자를 위해 InfRecord에 Class/ClassGuid/Provider를 넣고(%토큰%은 [Strings]로 풂) 자체 색인 형식을 2로 올렸다: 예전 .drvidx는 낡은 것으로 보고 다시 만든다.

## Watch out
- 체크박스 ListView에 5만 개(SDIO 전체 51,523 INF)를 넣고 Checked를 바꾸면 창이 응답 없음이 된다. 가상 ListView + StateImageList 체크 이미지 + bool[]로 바꿔 즉시 반응한다.
- .NET Framework의 ZipFile.CreateFromDirectory는 항목 이름에 '\'를 쓴다. ZipArchive.CreateEntryFromFile로 '/' 이름을 직접 쓴다.
- 장치 종류는 대소문자가 섞여 있다(Media/MEDIA): 그룹은 대소문자 무시. SDIO 색인의 제공자에는 풀리지 않은 %토큰%이 일부 남아 있다.
- CheckedListBox 항목은 UI Automation에 ListItem으로 안 잡혀서 GUI 자동 점검은 좌표 클릭으로 했다.

In the code: src/DriverPack.cs Summarize, OsName, BuildDriverPack, CopyDirs, TestDriverPack; src/PackForm.cs; DriverService.ListRecords, InfRecord.Resolve, VersionKeys; MainForm 도구 메뉴; build.cmd.
