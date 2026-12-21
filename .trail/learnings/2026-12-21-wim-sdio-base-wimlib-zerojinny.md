---
title: "내가 만드는 WIM 드라이버팩(SDIO base 아님)은 wimlib로 압축하고, 출력 파일은 상속되지 않는 우리 핸들로 넘겨 쓴다"
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 1, tokens: 2863 }
id: l-b5fe0071
scope: repo
status: active
src: agent
touches:
  - src/WimBase.cs
  - src/DriverPack.cs
  - src/MyPacks.cs
  - src/PackForm.cs
  - build.cmd
---

## Decided
- 사용자 요청: 7z와 wim 모두 압축 수준을 고른다. 7z 기본은 SDIO와 같게(-mx=7, 128 MB 사전, BCJ2), wim 기본은 LZX. 형식 메뉴에서 고르고 형식 단추에 보인다.
- .wim은 7-Zip이 아니라 wimlib로 만든다. 7-Zip은 WIM을 압축하지 못하고 담기만 한다(-mx=9여도 Method = Copy).
- 기본이 아닌 수준은 기록에 level=로 남긴다. 수준만 바꿔 다시 만들 때 "바뀌지 않아 건너뜀"이 되지 않게 하기 위해서다.
- .wim에도 drvpack.txt와 PC 목록을 넣는다. 압축 전에 폴더에 함께 두어 한 번에 쓴다. WIM은 솔리드가 아니라 기록만 빨리 읽힌다.

## Tried and ruled out
- wimlib_write로 파일 이름을 넘겨 쓰기: 원본 팩별로 4개씩 동시에 만들 때 54개 중 31개가 끝에 .building.wim 이름 바꾸기에서 "다른 프로세스가 사용 중"으로 실패했다. wimlib가 출력 파일을 상속되는 핸들로 열어서, 그동안 다른 팩을 풀려고 실행된 7-Zip이 그 핸들을 물려받아 끝날 때까지 쥐고 있었다. 팩 하나만 만들면 재현되지 않는다.
- 그래서 출력은 FileStream(상속 안 됨)으로 열고 UCRT의 _open_osfhandle로 fd를 만들어 wimlib_write_to_fd로 쓴다. libwim-15.dll이 UCRT(api-ms-win-crt-*)를 써서 ucrtbase.dll의 fd 표를 함께 쓴다.

## Watch out
- _close(fd)가 OS 핸들까지 닫으므로 FileStream의 SafeFileHandle은 SetHandleAsInvalid로 버려야 한다. 두 번 닫으면 안 된다.
- wimlib_overwrite(SDIO base 갱신)는 아직 wimlib가 직접 파일을 연다. 그 사이 7-Zip을 실행하면 같은 문제가 생길 수 있다.
- 이미 있는 WIM에 나중에 기록을 넣는 "+ 기록 만들기"는 지원하지 않는다(.7z/.zip만).
- drvcollect도 DriverPack.cs를 컴파일하므로 WimBase.cs가 빌드에 필요하다(wimlib DLL은 넣지 않음).

In the code: src/WimBase.cs Wimlib.Create; src/DriverPack.cs PackFolder, BuildDriverPack(level, levelLine); src/MyPacks.cs WriteManifestFiles, ManifestTextOf, ListMyPacks; src/PackForm.cs SevenZipMx, WimLevels, PackLevel; build.cmd drvcollect.
