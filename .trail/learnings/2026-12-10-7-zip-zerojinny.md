---
title: "드라이버팩 만들기 속도: 압축은 7-Zip 멀티스레드, 팩은 병렬 추출, 목록은 자동 색인 캐시"
author: Zerojinny
date: 2026-12-10
branch: master
cost: { minutes: 11, tokens: 53269 }
id: l-fafe363c
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverService.cs
  - src/MainForm.cs
  - src/PackForm.cs
  - src/DriverPack.cs
---

## Decided
- 사용자 지적: SDIO 팩으로 드라이버팩 만들기가 너무 느림. 측정(10/11+x64+Net, 642 INF, 14팩, 2.4GB): 목록 59초, 추출 59초, **.NET ZipArchive 압축 208초(단일 코어)**. 압축이 주범.
- 압축: 7-Zip이 있으면 .zip도 `7z a -tzip -mmt=on`으로(208초 -> 30초). 7-Zip zip은 '/' 이름을 쓰고 폴더 항목도 넣는다. 없을 때만 .NET ZipArchive.
- 추출: 팩별로 병렬(코어 절반, 최대 8). SDIO 팩은 블록 2~3개 solid 7z라 폴더 몇 개만 풀어도 팩 대부분을 푼다 -> 한 팩 안은 못 나눈다(WLAN 22초가 하한). 59초 -> 22초.
- 목록: 팩 병렬 읽기(59초 -> 20초) + 자동 색인 캐시 %LOCALAPPDATA%\drvinst\indexes\<팩>_<전체경로 FNV 해시>.drvidx(다음부터 6초). 캐시는 PackRecords(useIndex)가 자체 색인 없이 읽은 뒤 저장, 크기·수정시각으로 낡음 판단. 미리보기(list)도 63초 -> 5.6초.
- 전체: 약 5분 30초 -> 약 1분.

## Watch out
- BuildDriverPack의 log는 이제 작업 스레드에서 불린다(lock으로 직렬화). GUI는 BeginInvoke라 괜찮지만, PowerShell 스크립트 블록을 log로 넘기면 "Runspace 없음"으로 실패한다(측정 스크립트는 C# 로거 사용).
- selftest는 IndexCacheDir를 임시 폴더로 바꿔 사용자 캐시를 더럽히지 않는다.

In the code: src/DriverPack.cs BuildDriverPack; src/DriverService.cs ListRecords, Workers, PackRecords/ReadPack, IndexCandidates, IndexCacheDir, CacheIndexFile.
