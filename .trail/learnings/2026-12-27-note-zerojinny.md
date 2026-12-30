---
title: "드라이버팩 창 메뉴는 하는 일에 따라 소스, 팩, 드라이버 추가, 선택 관리, 목록 관리로 나눈다"
author: Zerojinny
date: 2026-12-27
branch: master
cost: { minutes: 176, tokens: 2314497 }
id: l-8fab50e8
scope: repo
status: active
replaces: l-52d50fce
src: agent
touches:
  - src/PackForm.cs
  - src/PackWorkspace.cs
  - src/Theme.cs
  - src/DriverService.cs
  - native/src/app.cpp
  - native/src/version.h
  - src/Version.cs
  - README.en.md
  - README.md
  - lang/en.txt
---

## Decided
12월 24일의 "PC로 고르기 / INF 목록" 나눔을 대신한다. 사용자가 새 화면을 보고 그대로 두기로 했다. 이제 다루는 대상이 아니라 하는 일로 나눈다: 체크를 더하는 것은 드라이버 추가, 줄이거나 방식을 바꾸는 것은 선택 관리, 저장하거나 체크를 통째로 바꾸는 것은 목록 관리. 방식을 바꾸면 자동으로 고른 체크만 다시 고르는 것은 그대로다. 팩 만들기가 끝날 때의 알림창은 사용자가 원해서 둔다.
PC 사양 두 줄은 줄마다 글자 칸을 따로 둔다. SS_ENDELLIPSIS가 있는 STATIC은 줄바꿈을 버리고 한 줄로 그리기 때문에, GPU 이름과 "C:"가 붙고 Windows 버전이 잘렸다.
일부 PC가 `/auto` 설치 중 멈췄다. 로그에서 표준 SATA AHCI 컨트롤러에 Enmotus 가상화 드라이버가 골라져 있었다. 모든 Intel AHCI에 맞는 INF라 부팅 디스크의 컨트롤러가 바뀐다. 그래서 디스크처럼 사람만 고르게 했고, 드라이버가 없는 컨트롤러에는 설치한다. 가장 의심되는 원인이지만 확정하지는 못했다.
자동 설치 멈춤 수정은 멈췄던 PC의 시험 결과를 듣지 못한 채 v0.9.8로 냈다. 그래서 릴리스 노트에도 원인을 단정하지 않고 "멈출 수 있는 문제"라고 적었다. 저장장치 컨트롤러 규칙은 설치할 때만 적용한다. PC 목록으로 팩을 만들 때는 그대로 골라 담는다. 드라이버가 없는 PC에는 필요하기 때문이다.
drvsetup `/auto`는 15분 초과가 두 번이면 남은 드라이버를 두고 끝낸다. 위에 적은 "드라이버마다 15분씩 기다릴 수 있다"는 이것으로 고쳤다(v0.9.8 다음 버전부터).
사용자 요청: `/auto`에서 Microsoft 서명이 없는 드라이버가 설치되지 않아, SDIO처럼 확인 창을 자동으로 누른다. `/auto`가 아니면 누르지 않는다. 창은 크기가 아니라 띄운 프로그램과 Windows 자체 문구로 알아본다. "항상 신뢰"는 풀고 누른다. 체크된 채로 누르면 그 제조사가 신뢰 게시자로 남기 때문이다.
사용자 요청: 서명 없는 드라이버가 팩에 들어가 설치할 때에야 거부되는 것을 미리 알 수 있게 한다. 이미 읽어 둔 카탈로그의 Windows 버전 표시만 쓰므로 느려지지 않고 색인도 그대로다. 표시와 개수만 알리고, 뺄지는 사용자가 정한다.
사용자 요청으로 `/auto` 자동 클릭, 시간 초과 두 번이면 끝내기, 서명 없는 드라이버 표시를 묶어 v0.9.9로 릴리스했다. `/auto` 전체 설치는 시험하지 못했다. 자동 클릭은 묻지 않고 설치하는 것이므로, 원하지 않으면 `/auto`를 쓰지 말라고 릴리스 노트에 적었다.
서명 파일이 없으면 설치, SDIO가 NVIDIA 설치 파일 대신 넣은 알려진 실행 파일이 있으면 설치, 그 밖에 서명 파일이 있으면 설치 안 함. 사용자가 SDIO 팩을 믿고 쓰며 무인 설치가 끝나야 하기 때문이다. GT 630(391.35)에서 시험용 빌드로 설치를 확인했다.
드라이버를 설치한 뒤 팩에 풀린 NvContainerSetup과 NvCplSetupInt 폴더의 setup.exe를 실행한다. Windows는 INF에 적힌 파일만 드라이버 저장소로 복사해, SDIO의 실행 파일이 찾는 폴더가 저장소에는 없다. GT 630에서 같은 명령을 손으로 돌려 서비스와 제어판이 깔리는 것을 확인했다.
v0.9.9가 서명한 뒤 바뀐 드라이버에도 "설치"를 누르는 문제가 있어, 다른 수정을 더 모으지 않고 바로 릴리스했다. v0.9.9는 지우지 않고 노트에 "알려진 문제"를 적었다.
사용자 요청: 드라이버팩 창과 설치 창에서 처리되지 않은 오류가 나면 상태 줄에 빨간 점과 함께 알리고 전체 내용은 로그에 남긴다. 작은 창에서 난 오류는 그 아래 창에 표시한다. /auto는 로그 파일에 남기고 바로 끝낸다.
사용자 요청: 검사는 설정으로 켜고 끈다. 시간이 거의 늘지 않아(55.1초→55.9초) 기본은 켬이다. 알리기만 하고 팩에서 빼지 않는다. INF가 CopyFiles로 복사하는 파일만 아키텍처별로 보고, PC 목록이 있으면 그 PC들의 아키텍처만 센다.
Windows 자동 디스크 정리는 %TEMP%에서 날짜가 오래된 파일을 지우고, 풀어 둔 드라이버는 원래 날짜가 오래되었다. 정리 대상 목록에 없는 %LOCALAPPDATA%에 작업 폴더를 둔다. 같은 드라이브라 속도와 필요한 공간이 그대로다. 팩 만들기와 합치기는 파일 수도 세어, 모자라면 실패로 알린다.
v0.9.10 뒤에 바뀐 네 항목이 설명서의 2026-12-28 아래에 섞여 있어, 릴리스할 때 2026-12-30으로 나눴다. 이미 릴리스한 날짜 아래에 더하면 어느 버전부터 바뀐 것인지 알 수 없다.
- 업데이트는 메뉴를 누를 때만 확인한다. 오프라인과 무인 배포에 쓰는 도구라 시작할 때 저절로 인터넷에 접속하지 않게 한다. 결과는 상태 줄에 보이고, 새 버전이면 브라우저로 릴리스 페이지를 연다.
- SDIO 드라이버팩 링크는 개발자 페이지로 연다. SDIO 본체와 드라이버팩 토렌트가 한곳에 있다. 토렌트 파일 주소는 바뀔 수 있어 직접 걸지 않는다.
사용자 요청: 업데이트 확인 결과(최신, 새 버전, 실패)를 알림창으로 알리고, 새 버전이면 알림창의 단추로 바로 사이트에 간다. 완료 안내는 상태 줄에 둔다는 기준의 예외이며, 상태 줄 표시도 함께 남긴다. 앞에 적은 "결과는 상태 줄, 새 버전이면 바로 브라우저"를 대신한다.
사용자가 "창만 응답 없음"이라고 알려 준 2305HO 로그로 원인을 찾았다. 설치한 장치가 목록에서 빠져 세로 스크롤 막대가 사라질 때, Resize에 붙은 열 맞추기 두 개가 서로 다른 너비를 넣으며 끝없이 다시 불렀다. 열 맞추기를 한 곳으로 합치고, 맞추는 중에 온 Resize는 무시한다.
열 너비 맞추기를 고친 drvsetup을 사용자가 실제로 돌려 잘 된다고 확인했다. 그래서 v0.9.12로 냈다. 자동 설치 멈춤의 원인은 이것으로 본다.
v0.9.12를 냈다. 올린 drvsetup.exe를 창 높이 660, 672, 700, 712에서 가짜 진행으로 재현해 멈추지 않는 것을 확인했다.

## Tried and ruled out
열린 메뉴의 단추를 다시 누를 때 마우스 위치로 닫힘을 판단하기: 다시 열렸다. 같은 클릭의 MouseDown으로 판단한다.
말줄임을 빼고 칸 하나로 두기: 좁은 창이나 GPU가 둘인 PC에서 첫 줄이 넘어가 둘째 줄이 밀려나므로 쓰지 않았다.
drvsetupxp처럼 한 번에 끝내기: 서명 확인 창에서 멈춘 것이면 pnputil을 끝내는 것으로 풀리므로, 나머지를 설치할 기회를 버리게 된다.

In the code: DriverService.MaxTimeouts, InstallSelected, InstallInfs. 시험: 저장소 밖 사본에서 pnputil을 ping으로 바꾸고 제한을 1초로 줄인다.
서명이 아예 없거나 서명 뒤에 바뀐 드라이버: Windows 11은 창 없이 거부하므로 클릭으로 해결되지 않는다.
실제 서명과 파일 변경까지 검사하기: 압축을 푼 파일을 모두 대조해야 해서 팩 만들기가 느려지므로 이번에는 넣지 않았다.
- 창의 "변경됨" 문구로 구분하기: 서명 없음과 변경됨이 같은 문구를 쓴다.
- 단추에 클릭 보내기: 이 창에서는 열 번 넘게 보내도 먹지 않았다(이유 모름). 대화 상자의 단추 누르기 메시지는 한 번에 됐다.
- 버전마다 원본 EXE를 두거나 차분으로 되살리기: 7-Zip으로 다시 압축해도 원본과 달라 이득이 없다.
- 드라이버만 설치하고 끝내기: 설치는 성공으로 나오지만 제어판과 서비스가 빠진다.
- 오류 뒤에 꺼진 단추를 다시 켜기: 뒤에서 설치가 계속될 수 있어 두 번 설치될 위험이 있다. 대신 다시 시작하라고 안내한다.
- WIM 팩을 마운트해 설치하기: 다시 제안받았지만 12월 9일 결정대로 하지 않는다(느리고, 비정상 종료 때 마운트가 남음).
SourceDisksFiles에 적힌 파일을 모두 검사하기: 복사하지 않는 파일과 다른 아키텍처의 파일까지 걸려 칩셋 팩에서 90개가 나왔다(지금 방식은 33개).
- 풀어 둔 파일의 날짜를 지금으로 바꾸기: 팩에 담기는 드라이버 날짜까지 바뀐다.
- 저장할 팩 옆에 풀기: USB나 네트워크 드라이브면 크게 느려진다.
- GitHub API로 확인: JSON 해석이 필요하고 시간당 횟수 제한이 있다. releases/latest가 넘겨주는 주소의 태그만 읽는다.
- 새 버전이면 묻지 않고 브라우저 열기: 사용자가 알림창에서 고르기를 원했다.

In the code: CheckUpdate (src/PackForm.cs), Dark.Message (src/Theme.cs).
- 저장장치, 랜, 키보드 드라이버를 멈춤의 원인으로 의심하기: 드라이버 설치 없이 가짜 진행 알림만으로 로그와 같은 자리에서 멈췄다. 1408HO도 같은 증상이지만 같은 원인인지는 확인하지 못했다.

## Watch out
메뉴를 바꾸면 문서 6개와 가이드 그림이 어긋난다. 메뉴 이름만 대조하면 화면 설명(열, 단추, 순서)의 옛 내용을 놓친다.

In the code: src/PackForm.cs, src/PackWorkspace.cs, src/Theme.cs MenuButton.
자체 시험은 화면을 보지 않아 이 문제를 잡지 못했고, v0.9.7에 그대로 나갔다. drvsetupxp 화면을 바꾸면 창을 띄워 보통 크기와 가장 작은 크기로 찍어 본다. __COMPAT_LAYER=RunAsInvoker로 실행하면 UAC 없이 뜬다.

In the code: native/src/app.cpp ShowSpecs, Layout.
- pnputil이 끝나도 드라이버가 띄운 프로그램이 출력 파이프를 잡고 있으면 끝없이 기다렸다. 파이프가 아니라 프로세스 종료를 기준으로 삼는다.
- 결과를 모아서 쓰면 멈춘 드라이버를 알 수 없다. 시작할 때 바로 디스크까지 쓴다.
- 또 멈추면 다음 후보는 Synaptics SynPD.inf와 Cypress cykbfltr.inf다.

In the code: DriverService.OnlyByHand, Run, MainForm.LogStep, Log; engine.cpp OnlyByHand. 시험: 자식이 파이프를 잡는 `cmd /c start /b ping` 자체 검사.
- 멈췄던 PC의 새 로그나 setupapi.dev.log가 오면 원인을 확인하고 이 기록을 고친다.
- 시간 제한을 넘기면 drvsetup은 다음 드라이버로 넘어간다. 앞 설치가 Windows 설치 관리자를 계속 잡고 있으면 드라이버마다 15분씩 기다릴 수 있다.

In the code: DriverService.ShouldInstall, PickForPcs, InstallInfs.
시험 프로그램으로 실제 창을 누르는 것만 확인했다. `/auto` 전체 설치, drvsetupxp의 클릭, 변경 경고 창은 확인하지 못했다. XP에서는 누르지 않는다.

In the code: src/SignaturePrompt.cs, native/src/engine.cpp `SignaturePrompt`. 거부 코드 -2146762496(서명 없음), -536870325(변경됨).
가짜 서명, 제조사 서명만 있는 것, 서명 뒤에 바뀐 파일은 정상으로 보인다. SDIO 53,829개 중 3,904개가 표시됐고, 그중 27개는 카탈로그는 있지만 Windows 버전이 적혀 있지 않은 것이다.

In the code: `InfSummary.Signed`, `PickedUnsigned`(src/DriverPack.cs), `DeviceBadge`(src/PackForm.cs).
멈춤의 원인으로 의심한 Enmotus 저장장치 드라이버가 개발 PC의 AMD SATA 컨트롤러에서는 정상으로 동작한다. 멈춘 PC는 컨트롤러가 달라 원인이 아니라고 할 수는 없지만, 원인으로 단정하지 않는다. 다시 멈추면 로그 마지막의 설치 시작 줄부터 본다.

In the code: `envirtahci.inf` 16.14.37.861, 개발 PC 장치 PCI\VEN_1022&DEV_43C8. 규칙은 `DriverService.OnlyByHand`.
SDIO가 그 실행 파일을 바꾸면 해시를 추가한다. 다른 파일이 함께 바뀐 것은 알아채지 못한다.

In the code: SignaturePrompt.Judge, JudgeRed, TDM_CLICK_BUTTON, pnpui.dll 문자열 204/240/241.
- 옵션 없이 실행하면 "바로 실행할 수 없습니다"로 거부된다. 옵션은 NVIDIA의 nvdispco64.dll에서 확인했다.
- 서비스는 재부팅해야 켜진다. 서명 확인이 실패하면 실행하지 않는다.

In the code: SdioLauncher, RunNvidiaSetups, "-s -n -ignoreConstraints:PNP,INSTALL".
실제 PC에서 확인하지 못한 것:
- 391.35가 아닌 다른 버전의 NVIDIA 설치 파일이 같은 옵션을 받는지
- drvsetupxp로 이 드라이버를 설치하는 것
- 제조사 서명만 있는 드라이버의 일반 확인 창을 새 방식으로 누르는 것
- 인터넷이 없는 PC에서 NVIDIA 서명 확인이 되는지. 안 되면 제어판과 서비스가 빠지고 로그에만 남는다.

문제가 보고되면 로그의 "NVIDIA control panel"과 "Windows warned" 줄부터 본다.

In the code: SdioLauncher.IsNvidias, RunNvidiaSetups, SignaturePrompt.Note.
- 이 로그는 창을 닫으면 사라진다.
- 새 문구는 ko.txt에도 넣는다. 번역 검사는 기본으로 en.txt만 보므로 서명 문구 9개가 빠진 채 릴리스됐다.

In the code: src/MainForm.cs GuiProgram.Unexpected, MainForm/PackForm.ShowError; `tools\lang-check.ps1 lang\ko.txt`
- SDIO에는 정말 바뀐 드라이버가 팩마다 1~4%쯤 있다. WinVerifyTrust와 약 1,840개 파일을 대조해 모두 같았다. 실제 설치로 거부되는지는 시험하지 않았다.
- Windows 자동 디스크 정리는 %TEMP%에서 수정 날짜가 오래된 파일을 지운다. 풀어 둔 드라이버는 원래 날짜가 오래되어 시험 중에 사라졌다.

In the code: src/CatalogCheck.cs, DriverPack.cs CheckFiles, ini `CheckFiles`
- %TEMP%가 %LOCALAPPDATA% 밖이면(옮긴 PC, SYSTEM 계정) %TEMP%를 그대로 쓴다. SYSTEM의 %LOCALAPPDATA%는 System32 안이라 32비트 7-Zip이 다른 폴더를 본다.
- 남은 폴더는 두 곳에서 모두 지운다. 옛 버전이 %TEMP%에 남긴다.

In the code: TempRoot, DeleteStaleTempDirs (src/DriverService.cs, native/src/engine.cpp), CheckStage (src/DriverPack.cs).
- 새 임시 폴더(%LOCALAPPDATA%)로 큰 팩을 만들 때 걸리는 시간. 같은 드라이브라 같을 것으로 보지만 재지 않았다.
- 1408HO PC의 /auto 멈춤이 해결됐는지. v0.9.11로 설치한 로그를 기다린다.
- 바뀐 파일 검사가 알린 드라이버를 Windows가 실제 설치에서 거부하는지. 검증 함수의 결과와만 비교했다.

In the code: manual.ko.md와 manual.en.md 12장, src/Version.cs, native/src/version.h.
- .NET 4로 빌드한 exe는 TLS 1.2를 직접 켜야 GitHub에 접속된다.
- 태그는 v1.2.3 꼴이어야 한다. 초안이나 시험판은 최신으로 잡히지 않는다.

In the code: LatestRelease, SdioUrl (src/DriverPack.cs), CheckUpdate (src/PackForm.cs).
- 창 높이에 따라서만 멈춘다. 640~718픽셀을 2픽셀 간격으로 재면 39곳 중 17곳이었다. 목록을 바꾸면 여러 높이로 시험한다. 세로 768 화면이 672다.
- 로그는 창 스레드가 쓴다. 창이 멈추면 설치가 계속돼도 기록이 끊긴다.

In the code: Wb.Table의 fill (src/Workbench.cs), SetupWidths (src/SetupView.cs), ShowProgress (src/MainForm.cs).
어느 PC에서 확인했는지는 듣지 못했다. 1408HO에서 다시 멈추면 다른 원인이므로 로그 끝부터 다시 본다.

In the code: Wb.Table의 fill (src/Workbench.cs), src/Version.cs, native/src/version.h.
아직 확인하지 못한 것:
- Windows 7에서 업데이트 확인이 GitHub에 접속되는지. TLS 1.2가 없는 PC에서는 실패할 수 있다.
- 메뉴와 알림창의 단추가 브라우저를 실제로 여는지.

v0.9.7~v0.9.11의 로그가 중간에 끊겨 있으면 마지막 드라이버를 의심하기 전에 창만 멈춘 것인지 먼저 묻는다.

In the code: CheckUpdate (src/PackForm.cs), LatestRelease (src/DriverPack.cs), Wb.Table (src/Workbench.cs).
