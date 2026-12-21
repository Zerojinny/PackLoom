---
title: "여러 팩을 동시에 만들 때는 스레드를 나누고 원본 크기가 큰 팩부터 만든다. 남은 시간은 CPU 압축이라 디스크를 바꿔도 거의 줄지 않는다"
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 41, tokens: 202732 }
id: l-1b608c7e
scope: repo
status: active
src: agent
touches:
  - src/DriverPack.cs
  - src/PackForm.cs
---

## Decided
- 사용자 요청: SDIO base(54개 팩, 원본 48.4 GB) 전체 재생성 시간을 줄인다. 54분 → 4개 동시 39분 → 스레드 나누기 36분 → 원본 크기 큰 팩부터 36분(하드디스크) / 33분(SSD).
- 여러 팩을 동시에 만들 때 각 7-Zip은 -mmt=코어 수/4(이 PC 4개)를 쓴다. 모든 스레드(-mmt=on)면 큰 팩 하나가 약 11 GB(사전 128 MB)를 써서 4개가 32 GB를 넘었다. 마지막에 시작하는 팩과 팩 하나만 만들 때는 모든 스레드.
- 시작 순서는 팩마다 고른 INF 폴더의 원본 크기(풀린 크기) 큰 순서. 7-Zip `l -ba` 목록 한 번으로 계산하며 SDIO base(파일 54만 개)에서 4초.
- 측정(10초마다 173번): 7-Zip 4개가 평균 코어 10.2개(대부분 10~12)를 쓰고 전체 CPU 70%, 디스크 0~5%, 남은 메모리 최저 5.8 GB. 8코어 16스레드에서 사실상 꽉 찬 상태라, 남은 33분은 실제 압축 작업이다.

## Tried and ruled out
- INF 개수로 큰 팩 추정: 비디오 팩은 INF가 적고 가장 커서 거꾸로 맨 뒤에 시작했다(35분, 끝 10분은 비디오만).
- 지난번 만든 팩 파일 크기로 순서 정하기: 처음 만들 때나 팩을 옮긴 뒤에는 쓸 수 없다.
- 소스를 SSD로 옮기기: 36분 → 33분. 디스크는 병목이 아니다.
- 7z `l -slt`로 크기 읽기: 같은 WIM에서 68초(출력 980만 줄). `-ba`는 3.4초.

## Watch out
- 비디오 팩은 압축이 잘 안 되어 MB당 CPU 시간이 예전 표본(0.21 CPU-s/MB)의 약 2배다. 표본으로 전체 시간을 예상하면 절반쯤으로 틀린다.
- 더 줄이려면 압축 설정을 낮춰야 한다(-mx=5는 표본에서 CPU 8% 감소, 크기는 거의 같음). 바뀌지 않은 팩은 건너뛰므로 전체 재생성은 드물다.
- 스레드를 더 주면 메모리가 모자랄 수 있다(지금도 최저 5.8 GB 남음).

In the code: src/DriverPack.cs UnpackedSizes, ArchiveFileSizes, BuildDriverPack(threads), PackFolder(-mmt); src/PackForm.cs Make (share, started, bytes 순서).
