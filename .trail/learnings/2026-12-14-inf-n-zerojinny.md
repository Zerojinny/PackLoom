---
title: "압축 드라이버팩 파일과 드라이버 폴더를 새 팩으로 합칠 때는 INF 폴더 단위로 담고, 경로가 겹치면 ~N으로 둘 다 남긴다"
author: Zerojinny
date: 2026-12-14
branch: master
cost: { minutes: 1, tokens: 2003 }
id: l-e3fd1650
scope: repo
status: active
src: agent
touches:
  - src/DriverPack.cs
  - src/Theme.cs
---

사용자 요청: 이 프로젝트로 만든 드라이버팩(.7z/.zip/.wim 압축 파일)끼리, 또는 여러 드라이버 폴더를 새 팩 파일 하나로 병합. .drvsel 목록 병합과는 별개.

## Decided
- 병합 단위는 파일이 아니라 "INF가 든 가장 바깥 폴더". 파일 단위로 합치면 같은 경로의 다른 버전 .sys/.cat이 섞여 서명이 깨진 드라이버가 된다.
- 같은 상대 경로에 내용까지 같은 폴더는 한 번만 담고, 내용이 다르면 둘 다 남기고 뒤에 온 것을 폴더~2, ~3...으로 이름 바꿈(어느 쪽이 맞는지 판단하지 않음).
- 단위 밖의 낱개 파일(readme 등)은 먼저 온 것 우선.
- 폴더 입력은 복사만 하고 원본을 옮기지 않음. 폴더 안의 팩과 색인 파일은 넣지 않음. 팩만 든 폴더(SDIO drivers)는 팩 병합으로 골라야 함.
- 결과 파일이 입력 중 하나와 같으면 거부.

## Watch out
- 폴더 다중 선택은 FolderBrowserDialog로 안 되어 IFileOpenDialog(FOS_PICKFOLDERS|FOS_ALLOWMULTISELECT)를 COM으로 직접 선언함. vtable 순서가 틀리면 엉뚱한 메서드가 불림.

In the code: DriverService.MergePacks / DriverFolders / SameTree (src/DriverPack.cs), Dark.PickFolders (src/Theme.cs), MainForm.Merge, `drvinst mergepacks <out> <pack|folder>...`, selftest TestDriverPack.
