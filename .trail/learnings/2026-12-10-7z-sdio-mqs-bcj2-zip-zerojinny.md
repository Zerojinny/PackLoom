---
title: "드라이버팩은 7z를 SDIO 방식(-mqs 정렬, 큰 사전, BCJ2)으로 압축한다: zip은 버전 간 중복을 못 줄여 몇 배 커진다"
author: Zerojinny
date: 2026-12-10
branch: master
cost: { minutes: 25, tokens: 330030 }
id: l-6928d649
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverPack.cs
  - src/DriverService.cs
  - src/PackForm.cs
---

## Decided
- 사용자 지적: 10/11 + 10/11+ + x64를 zip·원본 팩별로 만들었더니 결과(138.6GB)가 원본 SDIO 팩 전체(67.7GB)의 2배. 파일이 중복된 게 아니다(만든 zip 안의 압축 전 크기는 원본 이하). zip은 파일마다 따로 압축해 여러 버전의 비슷한 드라이버를 못 줄이고, SDIO는 solid 7z로 버전 간 중복을 없앤다(Sound_Intel 12.1GB -> 0.76GB).
- .7z 출력은 SDIO처럼: `-mx=7 -md=128m -mqs=on -mf=BCJ2 -mmt=on`. 핵심은 -mqs(종류·이름순 정렬: 같은 파일의 버전들이 사전 안에 붙음). Synaptics 선택분 8.4GB: 7z 기본 3,420MB(177초), 사전 128MB 1,605MB(273초), +mqs 264MB(201초), +mqs+BCJ2 239MB(168초), 원본 393MB, zip 4,266MB.
- GUI 형식 기본값을 .7z로 바꾸고 각 형식에 설명을 붙였다(".zip (호환 좋음, 비슷한 드라이버가 많으면 몇 배 커짐)").

## Watch out
- 7z 압축은 zip보다 느리다(Net 642 INF: 7z 175초/562MB, zip 30초/2.38GB). 속도가 급하면 zip, 크기는 7z.
- 사전 128MB × 멀티스레드는 메모리를 많이 쓴다. 7-Zip이 RAM에 맞춰 스레드를 줄인다(16코어 PC에서 문제없음).

In the code: src/DriverPack.cs BuildDriverPack (options); src/PackForm.cs _format.
