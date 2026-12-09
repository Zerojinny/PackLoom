# drvinst — 범용 드라이버 설치 도구 (기초 코어)

투명한(소스 공개·AV 친화) 드라이버 설치 도구. 여러 드라이버팩 형식을 지원하는 것을 목표로 하되,
지금은 폴더나 드라이버 팩(.zip/.7z/.wim)에서 현재 하드웨어에 맞는 드라이버만 설치하는 CLI와 GUI가 있다.

## 스택
- **C# / .NET Framework 4.8** — Windows 내장 `csc.exe`로 빌드(SDK·NuGet·인터넷 불필요).
  모든 Win10/11에 런타임이 이미 있어 **단일 exe, 런타임 동봉 불필요**.
- 핵심 로직은 `DriverService`에 분리 → CLI(`Program.cs`)와 WinForms GUI(`MainForm.cs`)가 같은 엔진을 쓴다.

## 빌드
```
build.cmd
```
→ `bin\drvinst.exe`(CLI)와 `bin\drvinst-gui.exe`(GUI) 생성. PowerShell에서는 `cmd /c .\build.cmd`.
(Git Bash의 `cmd //c build.cmd`는 동작하지 않는다.)

## GUI (`drvinst-gui.exe`)
- 장치 목록: 이름·상태·하드웨어 ID. 문제 장치는 빨간색으로 맨 위에 표시하고, "문제 장치만"으로 걸러 볼 수 있다.
  장치를 고르고 Ctrl+C를 누르면 이름과 모든 하드웨어/호환 ID가 복사된다(INF 대조용).
- 드라이버 소스: "폴더..."/"파일..." 버튼으로 고르거나, 폴더나 팩 파일을 창에 끌어다 놓는다. 실행 인수로 줘도 된다.
- **미리보기**: 설치하지 않고 장치마다 고른 INF와 설치/유지 여부를 "선택한 드라이버" 열과 로그에 보여 준다(폴더/.zip/.7z/.wim, .7z·.wim은 7-Zip 필요).
- **설치**: 확인 후 설치하고, 끝나면 장치를 다시 검색해 문제 장치가 해결됐는지 바로 보여 준다. "전체 추출"은 CLI의 `/all`.
- 관리자가 아니면 검색·미리보기만 되고 설치 버튼은 꺼진다. "관리자로 다시 실행"이 소스 경로를 넘겨 다시 띄운다.
- 화면 자동 점검: `powershell -ExecutionPolicy Bypass -File tools\gui-smoke.ps1 -Source <팩> -Shot out.png`
  (버튼 하나를 눌러 화면을 캡처한다. 파일은 BOM 있는 UTF-8로 유지할 것)

## 사용법 (CLI)
```
drvinst scan [/problem]                        현재 PnP 장치와 하드웨어 ID 열거 (/problem = 드라이버 없음/오류만). 읽기 전용.
drvinst list <folder|.zip|.7z|.wim[:N]>                 장치별로 고른 INF와 설치(+)/유지(-) 이유 표시(설치 안 함). 관리자 불필요.
drvinst install [/all] <folder|.zip|.7z|.wim[:N]>       장치마다 최적 INF 하나를, 지금보다 나을 때만 설치. 관리자 권한 필요.
drvinst selftest                               INF 매처(섹션 장식 포함) + 장치당 선택 + 미리보기 + zip/wim 선별 추출 자체 점검(관리자·하드웨어 불필요). 0=통과.
```
종료 코드: 0 성공(맞는 드라이버가 없어 할 일이 없을 때 포함), 2 오류, 그 외는 pnputil 종료 코드(3010 = 재부팅 필요).
`install`(기본)은 **장치마다 최적 INF 하나**를 골라, 지금 드라이버보다 나은 것만
`pnputil /add-driver "<x.inf>" /install`로 하나씩 설치한다. 압축이면 고른 INF의 폴더만 임시 폴더에 풀고 끝나면 지운다.
`/all`은 고르지 않고 전체를 풀어 `pnputil /add-driver "<folder>\*.inf" /subdirs /install`(Windows가 매칭)을 호출한다.

**장치당 최적 INF** (Windows 순위 방식):
- 점수: 장치 하드웨어 ID↔INF 하드웨어 ID가 가장 좋고, 그다음 INF 호환 ID, 장치 호환 ID 순. 같은 단계 안에서는 목록 앞쪽 ID일수록 좋다.
  점수가 같으면 날짜가 새로운 것, 그다음 버전이 높은 것.
- 지금 드라이버(레지스트리 `Enum\<장치>` → `Control\Class\<Driver>`의 MatchingDeviceId·DriverDate·DriverVersion)와 비교해
  더 구체적인 ID로 맞거나, 같은 구체성에서 날짜·버전이 더 새로울 때만 설치한다. 문제 장치·드라이버 없는 장치는 항상 설치.
- 장치 호환 ID로만 맞는 범용 INF(`PCI\CC_0604` 등)는 정상 동작 중인 장치에는 설치하지 않는다.
- 제조사 정보가 없는 범용 ID(`*PNP0A08`, `HID_DEVICE_UP:FF00_U:0001`, `\CC_`, `\CLASS_`)로 맞으면 날짜·버전만으로는 바꾸지 않는다.
  상관없는 제조사 INF들이 같은 ID를 적어 두고, Windows 기본 드라이버 날짜가 2006-06-21이라 "더 새로움"이 의미가 없기 때문.
- 이유 끝에 `[matched <맞은 장치 ID>; current <지금 드라이버의 MatchingDeviceId>]`를 붙여 판단 근거를 보여 준다.
- 서명 순위(WHQL 여부)는 보지 않는다. Windows는 서명 점수도 따지므로 결과가 다를 수 있다.
- `list`가 장치별 선택(+ 설치 / - 유지)과 이유를 보여 준다. 레지스트리 읽기는 관리자 권한이 필요 없다.

**선별 추출**: 압축을 통째로 풀지 않고, 먼저 INF만 읽어 이 PC의 하드웨어 ID(HardwareID+CompatibleID)와
대조한 뒤 고른 INF의 폴더만 추출한다(대형 팩에서 시간·용량 절약). 설계는 자매 프로젝트 `pedrv`를 참고했다.

**INF 매칭 규칙** (Windows와 같은 방식, pedrv·SDIO도 같다):
- `[Manufacturer]`의 줄마다 이 OS에 맞는 장식(`NTamd64.10.0...19041` 형식: 아키텍처.주.부.제품유형.스위트.빌드) **하나만** 쓴다.
  아키텍처가 같고, OS 버전·빌드가 현재 이하이고, 제품 유형(1=클라이언트, 3=서버)이 맞는 것 중 OS 버전이 가장 높은 것.
- 아키텍처 없는 장식과 장식 없는 기본 섹션은 x86 전용으로 본다(Windows Server 2003 SP1 이후 규칙). 그래서 x64 PC에서는 x86 전용 INF가 걸리지 않는다.
- 고른 모델 섹션 줄의 2번째 필드부터를 하드웨어/호환 ID로 읽는다(`*PNP0C0A`처럼 역슬래시 없는 ID 포함).
- OS 정보는 `RtlGetVersion`, 아키텍처는 레지스트리의 네이티브 값(ARM64에서 x64 에뮬레이션으로 돌아도 arm64로 본다).
- 폴더 이름(`NTx86` 등)은 보지 않는다. x86 폴더의 INF라도 `NTamd64` 섹션이 있으면 Windows처럼 매칭한다.
- .zip: .NET 엔트리 단위로 선별(외부 도구 불필요)
- .7z: `7z.exe`가 있으면 INF만 먼저 추출→매칭→매칭 폴더만 추출. 없으면 `tar.exe`로 전체 추출
- .wim: .7z와 같은 방식(7-Zip이 WIM을 읽는다). `pack.wim:2`처럼 이미지 번호를 붙인다(기본 1).
  7-Zip은 이미지가 여러 개인 WIM을 `1\`, `2\` 폴더로 보여 주므로, 헤더의 `Images = N`을 보고 고른 이미지 폴더만 쓴다.
  7-Zip이 없으면 `dism /apply-image /index:N`으로 그 이미지 전체를 푼다(관리자 필요, 미리보기 불가).
- `/all`: 선별 없이 전체를 추출(매처가 놓치는 드라이버가 의심될 때의 탈출구)

## 구조
```
src\DriverService.cs   핵심 엔진: Scan(), ListMatchingInfs(), InstallFrom(path,all), Extract(), HwidSet 매처 (UI 없음)
src\Program.cs         CLI 진입점 (scan / list / install / selftest)
src\MainForm.cs        WinForms GUI (DriverService를 백그라운드 스레드에서 호출)
tools\gui-smoke.ps1    GUI 화면 자동 점검 스크립트
build.cmd              csc 빌드 스크립트 (CLI + GUI)
bin\                   산출물 (git 제외)
```

## 상태 / 로드맵
- [x] 기본 코어: 하드웨어 스캔 + 폴더 기반 매칭 설치 (pnputil)
- [x] 압축 입력: .zip/.7z/.wim을 임시 폴더에 풀어 설치 (최종목표 #1의 "설치" 부분)
- [x] 선택적 설치 고도화: INF만 먼저 읽어 HWID 매칭 → 매칭된 것만 추출 (.zip/.7z). pnputil이 최종 설치 매칭 (pedrv 참고)
- [x] wim 선별 추출: 7-Zip으로 INF 먼저 → 매칭 폴더만, `:N`으로 이미지 선택 (마운트·wimlib 불필요)
- [x] INF 섹션 장식 해석: 이 OS의 아키텍처·버전에 맞는 모델 섹션만 매칭 (SDIO 팩에서 x86·XP INF 제거)
- [x] 장치당 최적 INF 하나 선택 + 지금 드라이버보다 나은 것만 설치 (같은 드라이버 여러 버전이 저장소에 쌓이지 않는다)
- [ ] 폴더 안의 팩 파일들을 소스로 받기 (SDIO·EDv9처럼 팩 여러 개로 나뉜 구조) + 팩별 INF 색인 캐시
- [ ] ezdrv(EDv9) 지원: `.infx`와 `.db`의 BLOB이 암호화돼 있음(팩마다 32바이트 `.key`, 단순 AES-256 ECB/CBC는 아님) → 복호화 방식 분석 필요
- [x] WinForms GUI: 장치 목록, 소스 선택/드래그&드롭, 미리보기, 설치(진행 표시·결과·재검색), 관리자 재실행
- [ ] GUI 다듬기: 엔진 메시지 한글화, 설치 진행 단계(추출/설치) 구분

## 주의
- `install`은 시스템을 변경하며 관리자 권한이 필요하다. 비관리자로 실행하면 거부하고 안내한다.
- 드라이버팩(데이터)은 본 도구에 포함하지 않는다 — 사용자가 지참. (팩 배포는 별도 라이선스 사안)
