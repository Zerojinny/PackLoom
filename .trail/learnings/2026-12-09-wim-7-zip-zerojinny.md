---
title: WIM 선별 추출을 7-Zip으로 (이미지 번호 처리)
author: Zerojinny
date: 2026-12-09
branch: master
cost: { minutes: 5, tokens: 49297 }
id: l-18d7d199
scope: repo
status: active
src: agent
touches:
  - "src/DriverService.cs#ImagePrefix"
  - "src/DriverService.cs#SplitImageIndex"
  - "src/DriverService.cs#Extract7zMatching"
---

## Decided
- .wim도 .7z와 같은 7-Zip 경로(INF만 먼저 추출 -> 매칭 폴더만 -ir!)로 처리. wimlib(배포 파일 추가)과 DISM 읽기 전용 마운트(관리자 필요라 미리보기 불가, 느림, 비정상 종료 시 마운트 잔존)는 택하지 않음.
- 이미지 선택은 pedrv처럼 `pack.wim:N`(기본 1). SplitImageIndex는 .wim 뒤의 숫자만 떼어 낸다(드라이브 문자 C:와 .zip:2는 건드리지 않음).
- 7-Zip 없을 때만 dism /apply-image /index:N 전체 추출.

## Watch out
- 7-Zip은 이미지가 여러 개인 WIM을 최상위 폴더 1\, 2\ 와 [1].xml 로 보여 주고, 이미지가 1개면 접두어 없이 루트에 둔다. 그래서 헤더의 `Images = N`으로 접두어를 정한다. `7z l -slt pack.wim "-x!*"`는 항목을 전부 제외해 헤더만 출력하므로 큰 팩에서도 빠르다.
- 7-Zip으로 만든 WIM(Copy)과 DISM으로 만든 WIM(XPress) 모두 읽힘을 확인. 실제 대형 팩(ezdrv/SDI, LZX·LZMS 압축)은 아직 미검증.

## Verify
- selftest가 7-Zip이 있으면 단일 이미지 WIM 선별 추출까지 점검. 다중 이미지는 DISM /Capture-Image + /Append-Image로 만든 2-image WIM에 bin\drvinst.exe를 리플렉션으로 로드해 Extract7zMatching을 직접 호출해 확인(설치 없이).
