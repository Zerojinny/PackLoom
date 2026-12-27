---
title: "Set the version, rebuild everything, then zip the programs with the manuals and walkthrough for a release"
author: Zerojinny
date: 2026-12-23
branch: master
cost: { minutes: 172, tokens: 1704265 }
id: l-530e2e6c
scope: repo
status: active
replaces: l-45c27fc2
src: agent
touches:
  - build.cmd
  - guide.ko.md
  - guide.en.md
  - native/build.cmd
  - src/Version.cs
  - native/src/version.h
  - src/DriverPack.cs
  - src/Workbench.cs
  - src/PackForm.cs
  - src/MyPacksForm.cs
---

## Decided
Before tagging, set the version in src\Version.cs and native\src\version.h. Then run build.cmd and native\build.cmd. The zip holds driverpack_creator and drvsetup (with their .exe.config), drvcollect, xp\x86 and xp\x64 drvsetupxp, LICENSE, both manuals, and the walkthrough (guide.ko.md, guide.en.md with docs\guide\*.png at the same relative path, so the pictures show). The user asked for the walkthrough in every release from now on (2026-12-23).
사용자 요청으로 팩 만들기와 내 팩 다시 만들기에 작은 진행 창을 띄운다. 진행률은 팩 수가 아니라 원본 크기로 잰다. 비디오 팩 하나가 시간의 큰 몫을 차지하기 때문이다. 남은 시간은 팩이 하나 만들어질 때 정하고 다음 팩까지 1초씩 줄여 나간다. 매초 다시 계산하면 큰 팩이 도는 동안 오히려 늘어난다. 건너뛴 팩은 속도 계산에서 뺀다.
병합 진행 창은 두 단계로 나눈다. 압축 단계는 7-Zip이 진행을 알려 주지 않고 푸는 속도와 비율도 일정하지 않아 막대만 움직이고 남은 시간은 보이지 않는다. 소스에 풀어 둔 팩 폴더가 섞이면 진행을 크기 대신 팩 개수로 잰다. SDIO 팩 폴더는 파일이 50만 개라 크기를 더하는 데만 몇 초씩 걸리기 때문이다.
진행 창은 작업을 시작하고 1초 뒤에 스스로 뜬다. 저장한 목록 열기처럼 금방 끝나는 작업에서 창이 번쩍이지 않게 하려는 것이다. 설치 창(drvsetup 포함)에는 넣지 않는다. 장치마다 단계가 이미 보이고, 바꾸면 drvsetupxp도 함께 고쳐야 하기 때문이다. SDIO base 창도 창 안에 막대가 있어서 뺐다.
사용자 요청(2026-12-23): v0.9.1 다음 릴리스부터 lang\ko.txt를 zip의 lang\ko.txt(driverpack_creator, drvsetup 옆)에 넣는다. 그 자리에 두면 바로 쓰이고, 고치지 않은 줄은 원래 문구 그대로 나와서 그대로 넣어도 화면은 바뀌지 않는다. 사용자는 받은 그대로 고쳐 쓰면 된다.
사용자 요청(2026-12-23): ko.txt를 zip 맨 위 lang\ko.txt와 함께 xp\x86\lang\ko.txt, xp\x64\lang\ko.txt에도 넣는다. drvsetupxp는 자기 exe 옆 lang 폴더만 읽기 때문이다. 세 파일은 같은 lang\ko.txt를 복사한다.

In the code: lang/ko.txt.
사용자 PC에서 필터를 바꿀 때 ListView.set_TopItem에서 NullReferenceException이 나며 프로그램이 죽었다. 원인: 목록이 스크롤된 상태에서 VirtualListSize를 바꾸면 .NET이 맨 위 줄을 직접 지키려 한다. 그때 Windows 목록이 맨 위 줄이 없다(-1)고 답하면 죽는다. 설치 창에서 본 것과 같은 Windows 목록의 문제다. 그래서 줄 수를 바꾸기 전에 맨 위로 올려 .NET의 그 코드가 돌지 않게 하고, 바꾼 뒤 EnsureVisible로 원래 위치를 되돌린다.
증상(사용자): 1.75 GB 팩 하나(압축 전 10.3 GB, NVIDIA 드라이버 6개 버전)를 만드는 데 18분 47초가 걸렸다. 7-Zip은 512 MB 블록을 차례로 압축하고, 블록 하나는 덩어리 수만큼만 스레드를 쓴다. 블록 전체가 한 덩어리라 16스레드 중 약 2.7개만 썼다. 사용자가 고른 64 MB 덩어리: 1.95 GB 표본에서 215초 → 82초(2.6배), 크기 +5~8%. 7-Zip이 사전을 64 MB로 줄인다. 최대 메모리는 모든 스레드에서 5.6 GB, 팩당 4스레드에서 1.5 GB였다. 32비트와 64비트 SDIO R891의 -7z x로 풀어 1,470개 파일이 모두 원본과 같았다.
v0.9.2 릴리스 때 사용자가 driverpack_creator.exe를 열어 두어 bin에 빌드하지 못했다(CS0016). 프로그램을 닫게 하지 않고, build.cmd를 복사해 %~dp0를 저장소 경로로, bin\을 다른 폴더로 바꿔 빌드했다. 그 폴더의 exe와 .exe.config로 zip을 만들었다. 스크립트가 쓰는 .exe.config도 그 폴더에 함께 생긴다.
사용자 요청: 내 팩에 PC 목록이나 INF를 더해 같은 이름으로 다시 만든다. 새 버전 확인을 거치면 더하려던 것과 상관없이 버전이 바뀌기 때문에, 기록 경로가 지금 소스에 있으면 그 INF를 그대로 체크한다. 경로가 없는 INF(SDIO 새 판)만 CheckPack처럼 찾아 대신하고 로그에 남긴다. 드라이버 목록을 지금 체크에 더하는 가져오기도 둔다. 더하기는 체크를 잃지 않으므로 묻지 않는다.
사용자가 메뉴에서 기능을 찾기 어렵다고 했다. 예전에는 프로그램 안 목록과 바깥 파일로 나눠서 바꾸기와 더하기가 섞였기 때문이다. 그래서 저장 / 바꾸기(지금 체크를 지움) / 더하기(지금 체크는 그대로) / 줄이기로 나누고, 묶음마다 회색 머리글(ToolStripLabel, Tag=CaptionTag, 렌더러가 Muted로 칠함)을 단다. 합치기는 체크를 건드리지 않으므로 맨 아래에 따로 둔다. 저장한 목록은 열기와 더하기 하위 메뉴 두 곳에 나온다.
사용자가 메뉴가 난잡하다고 했다. 같은 일(체크 바꾸기, 합치기)이 PC, 고른 INF, 보기 메뉴에 흩어져 있었고, 이름이 동작을 말하지 않았기 때문이다. 그래서 PC ▾와 고른 INF ▾를 없앴다. 체크 ▾에는 지금 체크를 바꾸는 것을 모두 더하기 / 바꾸기 / 줄이기로 둔다. 목록 ▾에는 PC 목록과 INF 목록 파일 저장·관리·합치기를 두며, 이 메뉴는 체크를 바꾸지 않는다. 보기 ▾에는 펼치기와 접기만 남긴다. 사용자는 써 본 뒤 다시 의견을 주기로 했다.
사용자 요청: 내 팩 관리에서 .drvlist와 .drvsel을 불러와 팩에 더한다. 드라이버 추가 단추를 메뉴로 바꿨다. 파일을 먼저 고르고, 팩의 체크를 버전 그대로 둔 위에 더한 뒤 드라이버팩 창을 연다. 곧바로 만들지 않는 것은 무엇이 더해졌는지 보고 고칠 수 있게 하려는 것이다. 더한 PC 목록은 팩의 PC 목록에 이어 붙여 기록에 들어간다.
pnputil, shutdown, dism, tar는 이름만으로 부르지 않고 System32 경로를 붙여 실행한다. Windows는 exe가 있는 폴더를 먼저 찾으므로, 관리자 권한 drvsetup 옆에 놓인 가짜 pnputil.exe가 실행될 수 있었다(리뷰에서 재현).
- 색인은 팩 이름으로만 찾으므로, 이름이 같은 두 번째 팩부터 <팩이 든 폴더>_<팩>.drvidx로 만든다. C#과 drvsetupxp가 두 이름을 모두 찾는다. 이름 규칙을 통째로 바꾸지 않은 것은 기존 색인을 그대로 쓰기 위해서다.
- 새 버전 모두 다시 만들기는 소스 읽기 오류가 하나라도 있으면 그 소스의 팩을 실패로 세고 기존 팩을 둔다. 빠진 드라이버로 덮어쓰는 것보다 낫다.
사용자 요청: SDIO base(WIM)로 만든 팩을 SDIO drivers 폴더로 열어도 건너뛴다. 같은 INF라도 소스 쪽 경로가 WIM은 DP_X_26111/..., 폴더는 DP_X_26111.7z|...로 달라서 58개를 모두 다시 만들려고 했다. 팩 안 경로는 두 소스에서 같고 SDIO 팩의 버전 번호도 들어 있으므로, 이것과 DriverVer만 비교한다. INF 순서도 소스마다 다를 수 있어 보지 않는다.
v0.9.4를 올린 뒤에야 가이드 그림에 옛 메뉴가 있는 것을 알아 zip을 두 번 바꿨다. 메뉴가 바뀐 릴리스는 zip을 만들기 전에 docs/guide 그림을 연다. 그림은 모두 어두운 테마로 맞춘다(사용자 요청).
사용자 요청으로 v0.9.2~v0.9.4를 태그까지 지우고 v0.9.5 하나로 합쳤다. 새 릴리스를 올려 내려받아 확인한 뒤에 지워, 최신 릴리스가 비는 때가 없게 했다. 노트는 남은 이전 버전(v0.9.1) 기준으로 쓰고, 중간에 생겼다 없어진 기능은 뺀다.
- 드라이버 폴더 안의 .bin(펌웨어)과 압축 파일도 담는다. 확장자로 빼면 드라이버에 필요한 파일이 빠지기 때문에, SDIO 팩과 색인은 이름(DP_이름_번호)으로 가려 뺀다.
- 만든 팩에 든 PC 목록을 일부만 읽을 수 있으면 열지 않는다. 다시 만들면 나머지 PC의 드라이버가 빠지기 때문이다.
- 풀어 둔 폴더의 파일 변경과 크기가 같은 팩 교체를 알아채지 못하는 것은 속도를 위한 절충이기 때문에, 고치지 않고 설명서에 적었다.
- 옛 릴리스를 지우기 전에, 남는 릴리스 이후의 변경이 새 노트에 모두 있는지 본다. 노트는 릴리스와 함께 사라지기 때문이다. v0.9.5를 지운 뒤 v0.9.6 노트에는 새로 고친 것만 있어, v0.9.1에서 넘어오는 사용자는 바뀐 메뉴와 없어진 기능을 알 수 없었다(사용자가 알아챔).
- 합친 노트의 순서: 대신하는 릴리스, 사용자가 해야 할 일, 바뀐 점, 고친 점. 한국어와 영어를 똑같이 고친다. 할 일을 앞에 두는 것은 길어진 노트에서 묻히기 때문이다.

## Watch out
Never ship bin\*.ini (drvcollect.ini can hold an FTP password), bin\selections or bin\dev\drvinst.exe.

In the code: build.cmd, native/build.cmd, src/Version.cs, native/src/version.h, guide.ko.md, guide.en.md, docs/guide/.
팩이 하나뿐이면 셀 것이 없어서 막대만 움직이고 남은 시간은 "계산 중"으로 남는다. 진행 창을 닫아도 작업은 멈추지 않는다.

In the code: src/DriverPack.cs (PackProgress, BuildPacks), src/Workbench.cs (ProgressWindow), src/PackForm.cs, src/MyPacksForm.cs.
색인 만들기의 "이미 최신" 경로는 continue로 빠진다. 진행 갱신을 finally에 두지 않으면 진행 수가 0에 멈춘다.

In the code: src/DriverPack.cs (Weights, MergePacks), src/DriverService.cs (BuildIndexes).
내 팩 비교는 소스를 먼저 진행 창과 함께 읽고, 읽은 목록을 CheckPack에 넘긴다. CheckPack이 소스를 직접 읽으면 진행이 보이지 않는다.

In the code: src/Workbench.cs (ProgressWindow), src/MyPacksForm.cs (Reading, ReadSource), src/DriverService.cs (ListRecords).
xp\x86, xp\x64의 drvsetupxp는 자기 exe 옆 lang 폴더를 읽는다. 루트의 lang\ko.txt는 drvsetupxp에 쓰이지 않는다.

In the code: lang/ko.txt, src/Lang.cs.
이 수정이 실제로 막았는지는 사용자 PC에서만 확인할 수 있다. 같은 오류가 다시 나오면 그때의 스크롤 위치와 필터를 물어본다.

In the code: src/PackForm.cs (BuildDisplay, LVM_GETTOPINDEX 0x1027).
블록 배치처럼 덩어리 크기도 팩 기록에 남지 않는다. 예전 팩은 "바뀌지 않아 건너뜀"이 되므로, 새 설정으로 바꾸려면 지우고 다시 만든다.

In the code: src/DriverPack.cs (PackFolder, -m0=LZMA2:c=64m), README.md, README.en.md.
그러면 bin의 exe는 예전 버전으로 남는다. 사용자가 프로그램을 닫은 뒤 build.cmd를 다시 돌려야 한다.

In the code: build.cmd.
PC 목록으로 고른 INF는 다시 만들기처럼 PC 목록으로 다시 고른다. CheckPack 결과에 없는 사라진 INF도 빠진 수에 센다. 그러지 않으면 조용히 빠진다.

In the code: MyPacksForm.AddDrivers, PackForm.OpenSelection(add), DriverService.RebuildSelection(source, paths).
driverpack_creator.exe가 실행 중이면 bin에 빌드되지 않으므로 임시 폴더에 빌드해 메뉴를 화면 밖에서 찍어 확인했다.
PC 장치 지우기는 체크를 그대로 두고 PC 장치 보기만 비운다. 그래서 이름을 "PC 장치 보기 비우기 (체크는 그대로)"로 바꿨다. 보이는 것 모두 체크/해제는 INF 보기에서만 켠다. 장치 보기에서는 _visible이 화면에 없는 INF 줄이기 때문이다.
INF 목록을 더할 때 목록의 소스가 다르면 "원래 소스 읽기"를 고를 수 없게 했다. 그 소스를 읽으면 팩의 체크가 모두 사라지기 때문이다. 대신 지금 소스에서 비슷한 드라이버를 찾는다. 소스를 읽는 중이면 _pendingAdd로 미뤘다가 _pendingSel 다음에 더한다.
- 예전 러닝의 "exe 사본 옆에 가짜 pnputil.exe를 두고 설치 시험" 방법은 이제 통하지 않는다. 진짜 pnputil이 불려 드라이버가 실제로 설치된다. 설치 과정을 시험하려면 시험용 빌드에서 Run을 바꾸거나 .sys 없는 INF만 쓴다.
- Claude 세션은 관리자라 거부 폴더도 읽히는 경우가 있다. 읽기 실패 시험은 상속을 끊거나 Everyone 거부(icacls /deny *S-1-1-0:(RD))로 만든다.

In the code: src/DriverService.cs Run (bare name → Environment.SystemDirectory). drvsetupxp는 DiInstallDriver를 직접 불러 해당 없음.
- 이름과 크기가 모두 같은 두 팩은 첫 색인을 서로 쓸 수 있다(LoadIndex는 크기만 본다).
- 늘 읽을 수 없는 폴더(관리자가 아닐 때 드라이브 맨 위의 System Volume Information)가 있는 소스는 모두 다시 만들기가 매번 건너뛴다.

In the code: SameNameIndex, IndexCandidates (src/DriverService.cs, native/src/engine.cpp), RebuildAll (src/MyPacksForm.cs).
PC 목록으로 고른 팩과 버전 번호가 없는 소스의 팩은 전처럼 항상 다시 만든다.

In the code: src/MyPacks.cs SameAsMade, WouldSkip.
- 화면 밖 촬영 프로그램을 창 숨김(-WindowStyle Hidden)으로 실행하면 빈 그림이 나온다. -NoNewWindow로 실행한다.
- 05 그림은 소스를 SDIO.wim으로 열고 드라이버 몇 개를 더 체크해야 만들기와 건너뜀이 함께 보인다.

In the code: docs/guide/, guide.ko.md, guide.en.md.
- v0.9.5까지 풀어 둔 폴더로 만든 팩은 새 버전에서도 건너뛸 수 있다. 기록이 같기 때문이다. 지우고 다시 만들어야 한다.
- INF가 소스 맨 위에 있으면 옆의 압축 파일은 별개의 팩으로 보고 넣지 않는다.

In the code: CopyDirs, BuildingName, DeleteLeftovers (src/DriverPack.cs), OpenMadeAsync (src/MadePack.cs)
- 태그를 지워도 커밋은 master에 남지만 노트는 git에 없다. 지우기 전에 gh release view <태그> --json body로 저장한다.

In the code: gh release edit <태그> --notes-file <파일> (압축 파일과 태그는 그대로다)

## Tried and ruled out
재현: 보통 가상 목록, 소유자 그리기, 40px 행, 어두운 테마, 숨김, 높이 0, 최소화, 실제 드라이버팩 창(INF 53,829개, 검색어 10개 × 스크롤 위치 3개)에서 모두 재현되지 않았다. 그래서 조건을 찾는 대신 문제가 되는 코드 경로를 아예 피했다.
128 MB 덩어리: 1.6배 빠르고 +1.7%. 사용자가 64 MB를 골랐다. 블록을 따로 압축해 .7z 헤더를 직접 써서 잇기: 크기 손해가 없지만 큰 작업이고 SDIO 호환을 깰 위험이 있어 하지 않았다. -mmt만 늘리기: 덩어리가 하나면 스레드가 늘지 않는다.
- 임시 파일에 임의 이름만 쓰기: 강제 종료로 남은 큰 파일을 지울 수 없기 때문에 뺐다. 프로세스 번호도 넣어, 끝난 실행의 것만 지운다.
