---
title: "나눠 만드는 드라이버팩은 4개씩 동시에 압축하고, 같은 버전의 SDIO 팩에서 같은 INF로 만든 팩은 다시 압축하지 않는다"
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 30, tokens: 91033 }
id: l-7a8fd0b9
scope: repo
status: active
src: agent
touches:
  - src/PackForm.cs
  - src/MyPacks.cs
---

## Decided
- 사용자 요청: SDIO base에서 원본 팩별로 54개 팩(압축 전 48 GB)을 만드는 데 54분이 걸려서 줄이기로 했다. 그중 약 47분이 7z 압축이었다. 꺼내기는 초당 145 MB, WIM 열기는 팩마다 1.2초였다.
- 팩을 4개씩 동시에 만든다. 7-Zip LZMA2는 사전의 4배(512 MB)마다 스레드를 하나씩 주기 때문에, 작은 팩은 코어 16개 중 1~2개만 쓴다. 같은 684 MB로 재 보니 4개를 동시에 돌리면 2.3배 빨랐고, 크기는 같았다.
- 바뀌지 않은 팩은 건너뛴다. 이미 있는 팩의 기록(drvpack.txt)이 만든 시각만 빼고 같고, 모든 INF가 버전이 붙은 SDIO 팩(DP_..._26111)에서 왔을 때다. 같은 버전의 SDIO 팩은 내용이 바뀌지 않기 때문이다.

## Tried and ruled out
- LZMA2 블록을 32 MB로 잘게 나누기(-m0=LZMA2:c=32m): 3.5배 빨랐지만 결과가 157 MB에서 275 MB로 75% 커졌다. 드라이버는 버전마다 같은 파일이 반복되어 큰 사전 안에서 찾아야 잘 줄어들기 때문이다.
- 압축 레벨을 7에서 5로 낮추기: 10% 정도만 빨라졌다.

## Watch out
- 일반 폴더의 INF나 PC 목록으로 고른 팩은 건너뛰지 않는다. 경로가 같아도 내용이 바뀔 수 있고, PC 목록의 내용은 기록에 없기 때문이다.
- 기록의 종류 이름은 이 PC의 장치 관리자 이름이라, 화면 언어가 바뀌면 모든 팩을 다시 만든다.
- 동시에 만들면 꺼낸 파일이 임시 폴더에 팩 4개 분량까지 쌓인다. 큰 비디오 팩은 하나가 10 GB를 넘는다.

In the code: the job loop with SemaphoreSlim(4) in PackForm.cs; SameAsMade and ManifestTextOf in MyPacks.cs; BuildDriverPack returns false when it skips (DriverPack.cs).
