---
title: "SDIO base는 팩을 모두 푼 WIM 하나로 두고, 마운트 대신 wimlib로 바뀐 팩만 바로 갈아 넣는다"
author: Zerojinny
date: 2026-12-20
branch: master
cost: { minutes: 55, tokens: 407553 }
id: l-b6c76e02
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverPack.cs
  - src/DriverService.cs
---

## Decided
SDIO 팩을 모두 풀어 WIM 하나에 팩마다 폴더 하나로 담고, SDIO 업데이트 뒤에는 이름 끝 버전이 바뀐 팩만 다시 넣는다(사용자 생각). 갱신은 마운트와 커밋 대신 wimlib로 바로 한다: 같은 교체가 48초에서 4.5초로 줄고 관리자 권한이 필요 없다. 압축은 XPRESS다. 속도만 맡으면 되고, 작은 보관본(7z)은 SDIO 업데이트 때문에 어차피 남는다.
SDIO에서 사라진 팩은 기본으로 남기고, 체크했을 때만 뺀다. 일부 팩만 있는 폴더를 고르는 실수로 많이 지우는 일을 막는다.
## Tried and ruled out
wimlib solid: 2.8GB 팩이 382MB까지 줄지만 꺼내기가 6.1초로 7z(6.7초)와 같아져 base의 의미가 없다. 4MB 묶음은 762MB에 1.7초로 절충안이다.
팩마다 WIM 하나: 갱신은 똑같이 쉽지만, 사용자는 통째로 마운트해 볼 수 있는 하나를 원했다. 중복 제거 차이는 4%뿐이다.
색인을 파일 하나로만 두기: 5만여 INF를 여는 데 6초. 팩 폴더별로 나눠 동시에 읽으면 1.1초다. XP판을 위해 하나짜리도 함께 쓴다.
## Watch out
쓰는 도중 강제 종료해도 WIM은 전 상태로 남지만, 다음 업데이트까지 7-Zip이 경고(종료 코드 1)를 내서 이 WIM에서 꺼내기가 실패할 수 있다. 업데이트를 한 번 더 하면 풀린다.
SDIO 안의 파일 경로가 181자까지 길어서, 푸는 임시 폴더 이름은 짧아야 한다(260자 제한).
팩 폴더별 색인은 WIM에 쓴 뒤에 저장한다. 먼저 저장하면 중단됐을 때 WIM에 없는 드라이버가 목록에 나온다.
In the code: src/WimBase.cs, src/BaseForm.cs, LoadIndexParts in src/DriverService.cs. wimlib 사용법은 F:\Sync\wimsmith를 참고했다.
