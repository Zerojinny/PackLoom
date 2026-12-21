---
title: "wimlib가 연 WIM 핸들을 7-Zip이 물려받지 않게 한다: 내가 만드는 WIM 팩은 우리 핸들로 쓰고, SDIO base는 WIM을 연 동안 7-Zip 시작을 막는다"
author: Zerojinny
date: 2026-12-21
branch: master
cost: { minutes: 1, tokens: 3953 }
id: l-ac0e5e85
scope: repo
status: active
replaces: l-b5fe0071
src: agent
touches:
  - src/WimBase.cs
  - src/DriverService.cs
  - src/DriverPack.cs
  - src/MyPacks.cs
  - src/PackForm.cs
  - build.cmd
---

## Decided
- 사용자 요청: 7z와 wim 모두 압축 수준을 고른다. 7z 기본은 SDIO와 같게(-mx=7, 128 MB 사전, BCJ2), wim 기본은 LZX. 형식 메뉴에서 고르고 형식 단추에 보인다.
- .wim 팩은 7-Zip이 아니라 wimlib로 만든다. 7-Zip은 WIM을 압축하지 못하고 담기만 한다(-mx=9여도 Method = Copy).
- 기본이 아닌 수준은 기록에 level=로 남긴다. 수준만 바꿔 다시 만들 때 "바뀌지 않아 건너뜀"이 되지 않게 하기 위해서다.
- .wim 팩에도 drvpack.txt와 PC 목록을 넣는다. 압축 전에 폴더에 함께 두어 한 번에 쓴다. WIM은 솔리드가 아니라 기록만 빨리 읽힌다.
- wimlib는 파일을 자식 프로세스에 상속되는 핸들로 연다. 그 사이 시작된 7-Zip이 핸들을 물려받아 끝날 때까지 쥔다. 두 가지로 막는다:
  - 팩 WIM(Wimlib.Create): 출력을 FileStream(상속 안 됨)으로 열고 UCRT의 _open_osfhandle로 fd를 만들어 wimlib_write_to_fd로 쓴다. 잠금이 없어 WIM 팩을 4개씩 만드는 속도는 그대로다.
  - SDIO base(Wimlib.With: wimlib_open_wim, wimlib_overwrite에는 핸들 넘기기가 없음): DriverService.ChildStart(ReaderWriterLockSlim). With는 읽기 잠금을 잡고 WIM을 열고, Run은 쓰기 잠금 안에서만 프로세스를 시작한다.

## Tried and ruled out
- wimlib_write에 파일 이름 넘기기: 원본 팩별로 4개씩 만들 때 54개 중 31개가 .building.wim 이름 바꾸기에서 "다른 프로세스가 사용 중"으로 실패했다. 팩 하나만 만들면 재현되지 않는다.
- 잠금 없는 SDIO base 쓰기: 시험용 WIM 갱신과 다시 쓰기 60번 동안 7-Zip을 계속 실행하면 33번째부터 "wimlib error 52: Could not rename a file"로 계속 실패했다. 잠금을 넣은 뒤에는 두 번 모두 60번 성공했다.
- 7-Zip을 CreateProcess + PROC_THREAD_ATTRIBUTE_HANDLE_LIST로 파이프만 물려주며 실행하기: 근본적이지만 Run을 다시 짜야 해서 잠금으로 대신했다.

## Watch out
- _close(fd)가 OS 핸들까지 닫으므로 FileStream의 SafeFileHandle은 SetHandleAsInvalid로 버린다. 두 번 닫으면 안 된다.
- With의 작업(work) 안에서 Run(7-Zip)을 부르면 안 된다. 같은 스레드가 읽기 잠금을 쥔 채 쓰기 잠금을 기다리다 예외가 난다.
- With 안의 진행 표시는 BeginInvoke로 넘긴다. Invoke로 바꾸면 화면 스레드가 Run에서 기다리는 동안 서로 멈출 수 있다.
- SDIO base를 쓰는 몇 분 동안 다른 창의 7-Zip 작업(소스 읽기 등)은 기다린다.
- 이미 있는 WIM에 나중에 기록을 넣는 "+ 기록 만들기"는 지원하지 않는다(.7z/.zip만).
- drvcollect도 DriverPack.cs를 컴파일하므로 WimBase.cs가 빌드에 필요하다(wimlib DLL은 넣지 않음).

In the code: src/WimBase.cs Wimlib.Create, Wimlib.With; src/DriverService.cs ChildStart, Run; src/DriverPack.cs PackFolder, BuildDriverPack(level); src/MyPacks.cs WriteManifestFiles, ManifestTextOf, ListMyPacks; src/PackForm.cs SevenZipMx, WimLevels, PackLevel; build.cmd drvcollect.
