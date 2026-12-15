---
title: "팩 INF 색인은 PC와 무관한 레코드로 저장하고, 크기가 바뀐 팩만 SDIO 색인을 바탕으로 다시 만든다(수정 시각은 보지 않음)"
author: Zerojinny
date: 2026-12-15
branch: master
cost: { minutes: 1, tokens: 2003 }
id: l-452deea9
scope: repo
status: active
replaces: l-35e9dd5a
src: agent
touches:
  - src/DriverService.cs
  - src/Program.cs
  - src/MainForm.cs
---

## Decided
- 사용자 요청: 팩마다 자체 색인(<팩이름>.drvidx)을 만들어 지정 폴더에 저장한다(CLI `index`, GUI 색인 → 색인 만들기). SDIO처럼 이미 있는 최신 색인은 건너뛰고, 없거나 낡거나 깨진 팩만 다시 만든다. 다시 만들 때 SDIO 색인(.bin)이 있으면 그것을 바탕으로 하고 SDIO가 해석 못 한 INF만 팩에서 읽는다.
- 색인 내용은 PC와 무관한 InfRecord(모든 [Manufacturer] 장식별 모델 섹션, VersionKeys 값, 카탈로그→OSAttr)이다. 매칭·점수는 읽을 때 HwidSet.Match(InfRecord)가 한다. 그래서 같은 색인을 다른 OS/PC에서도 쓸 수 있다.
- 낡음 판단: 헤더의 팩 크기만 본다(2026-12-15 사용자 요청으로 바꿈: 팩을 다른 PC·USB로 복사하면 수정 시각이 바뀌어 색인이 버려졌다. 헤더의 LastWriteTimeUtc ticks는 기록만 하고 비교하지 않는다. 크기까지 같은 다른 팩이면 옛 색인을 쓰는 위험은 받아들임). 끝에 "end" 줄이 없으면(잘린 파일) 색인이 아니다. 형식이 틀리면 예외를 삼키고 null → 팩 직접 읽기.
- 색인 찾는 곳: IndexDirs(/index:, GUI가 만든 폴더) → 팩 폴더부터 위로 모든 상위 폴더의 indexes\. SDIO 구조(drivers\..\indexes)와 기본 저장 위치(<소스>\indexes, 깊은 하위 폴더 팩 포함)를 둘 다 덮는다.
- SDIO .bin 형식은 이전과 같다("SDW"+0x205/0x204+LZMA-alone 또는 비압축; inffile 132B, manufacturer 16B, model 24B, HWID 12B, 문자열 풀). 이제 장치 매칭 없이 전체를 InfRecord로 바꾼다.

## Watch out
- SDIO 색인은 불완전하다: 해석 못 한 INF는 fields 전부 0, manufacturer 없음(DP_Sound_Intel 289개 중 237개, 대부분 UTF-16). 그런 INF는 결과에서 빼고 7z @목록으로 골라 풀어 직접 읽는다. 빠뜨리면 Intel SST·Logitech·Realtek LAN 후보가 사라진다.
- 7-Zip은 LZMA-alone을 만들지 못한다: selftest는 비압축 본문 SDIO 색인을 쓴다.
- 색인 이름은 팩 이름만 쓴다. 하위 폴더에 같은 이름의 팩이 있으면 같은 .drvidx를 덮어쓴다(낡음 검사로 잘못 쓰지는 않지만 매번 다시 만든다).
- 실측(SDIO 109팩): 색인 만들기 71초, 재실행 7초(전부 최신), 전체 미리보기 534초(직접) → 102초(SDIO 색인) → 63초(자체 색인), 결과 동일(AMDInterface 동점 순서만 다름).

In the code: src/DriverService.cs InfRecord/InfManufacturer/InfModel, HwidSet.Match(InfRecord), PackRecords, RecordsFromFolder, FindIndex, IndexDirs, BuildIndexes, SaveIndex, LoadIndex, ReadSdioIndex, ParseSdioIndex, PickedRecords; src/Program.cs CmdIndex, /index:; src/MainForm.cs BuildIndex, AskIndexPaths.
