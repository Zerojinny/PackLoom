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
- 장치 목록은 기본으로 **드라이버 설치가 필요한 장치만** 보여 준다(미리보기에서 설치 권장된 장치 + 문제 장치).
  "모든 장치 보기"를 체크하면 전체 장치가 나온다. 문제 장치는 빨간색, 설치 권장은 파란색, 소스에 맞는 드라이버가 없는 장치는 회색.
  장치를 고르고 Ctrl+C를 누르면 이름과 모든 하드웨어/호환 ID가 복사된다(INF 대조용). 행에 마우스를 올리면 판단 이유가 보인다.
- 드라이버 소스: "폴더..."/"파일..." 버튼으로 고르거나, 폴더나 팩 파일을 창에 끌어다 놓는다. 실행 인수로 줘도 된다.
  폴더를 고르면 그 안의 INF와 **모든 .zip/.7z/.wim 팩**(하위 폴더 포함)을 함께 쓴다(예: SDIO의 `drivers` 폴더).
- **미리보기**: 설치하지 않고 장치마다 고른 INF와 판단(설치 권장/유지 권장)을 보여 주고, 설치 권장 장치를 체크해 둔다(폴더/.zip/.7z/.wim, .7z·.wim은 7-Zip 필요).
- **체크박스**: 체크한 장치의 드라이버만 설치한다. 체크를 풀면 제외되고, "모든 장치 보기"에서 유지 권장 장치를 체크하면 그 드라이버도 설치한다.
  드라이버를 고르지 못한 장치는 체크할 수 없다. 체크한 장치는 "모든 장치 보기"를 꺼도 목록에 남는다(보이지 않는 설치 방지).
- **설치**: 마지막으로 미리보기한 소스의 체크한 장치만 설치한다(소스를 바꿨으면 먼저 미리보기를 다시 한다). 끝나면 장치를 다시 검색한다.
  "전체 추출"을 체크하면 체크와 상관없이 CLI의 `/all`처럼 전체를 넣는다.
- 관리자가 아니면 검색·미리보기만 되고 설치 버튼은 꺼진다. "관리자로 다시 실행"이 소스 경로를 넘겨 다시 띄운다.
- 화면 자동 점검: `powershell -ExecutionPolicy Bypass -File tools\gui-smoke.ps1 -Source <팩> -Shot out.png`
  (버튼 하나를 눌러 화면을 캡처한다. `-Button "모든 장치 보기"`, .7z 미리보기는 `-Wait 15`. 파일은 BOM 있는 UTF-8로 유지할 것)

## 사용법 (CLI)
```
drvinst scan [/problem]                        현재 PnP 장치와 하드웨어 ID 열거 (/problem = 드라이버 없음/오류만). 읽기 전용.
drvinst list <folder|.zip|.7z|.wim[:N]>                 장치별로 고른 INF와 설치(+)/유지(-) 이유 표시(설치 안 함). 관리자 불필요.
drvinst install [/all] <folder|.zip|.7z|.wim[:N]>       장치마다 최적 INF 하나를, 지금보다 나을 때만 설치. 관리자 권한 필요.
drvinst index <folder|.zip|.7z|.wim> [<outdir>]         팩마다 INF 색인(.drvidx) 저장, 낡은 것만 다시 만듦. 기본 <소스>\indexes.
drvinst selftest                               INF 매처(섹션 장식 포함) + 장치당 선택 + 미리보기 + zip/wim 선별 추출 자체 점검(관리자·하드웨어 불필요). 0=통과.
```
종료 코드: 0 성공(맞는 드라이버가 없어 할 일이 없을 때 포함), 2 오류, 그 외는 pnputil 종료 코드(3010 = 재부팅 필요).
`install`(기본)은 **장치마다 최적 INF 하나**를 골라, 지금 드라이버보다 나은 것만
`pnputil /add-driver "<x.inf>" /install`로 하나씩 설치한다. 압축이면 고른 INF의 폴더만 임시 폴더에 풀고 끝나면 지운다.
`/all`은 고르지 않고 전체를 풀어 `pnputil /add-driver "<folder>\*.inf" /subdirs /install`(Windows가 매칭)을 호출한다.

**장치당 최적 INF** (SDIO 기본 동작을 그대로 따름, `matcher.cpp`/`enum.cpp`/`manager.cpp` 기준):
- 점수(낮을수록 좋음) = (서명 + FeatureScore) << 16 + ID 점수.
  - 서명: `[Version]`에 이 아키텍처용 `CatalogFile`(`CatalogFile`, `.NT`, `.NTamd64`)이 있으면 0, 없으면 0x8000(`.nt` 설치 섹션) / 0xC000.
  - FeatureScore: 설치 섹션(`<섹션>.nt`가 있으면 그것)의 값, 없으면 0xFF.
  - ID 점수: 장치 HWID↔INF HWID 0x0000+i, ↔INF 호환 ID 0x1000+i+0x100·p, 장치 호환 ID↔INF HWID 0x2000+j, ↔INF 호환 ID 0x3000+j+0x100·p.
- 고르는 순서: **`.cat`이 이 Windows용으로 서명됨**(OSAttr에 `2:10.0`) → 점수 → 날짜 → 버전.
  `.cat`은 INF의 `CatalogFile`이 가리키는 파일(amd64: `.NTamd64` → `.NTx86` → `.NT` → 기본 순)이며, 미리보기 때 INF와 함께 읽는다.
- 설치 여부:
  - 드라이버 없음, 문제 장치(코드 22 "사용 안 함" 제외), 기본 디스플레이(`PCI\CC_0300`) → 설치.
  - 정상 장치 → 지금 드라이버보다 **점수가 낮고** `.cat`이 이 Windows용일 때만 설치. **날짜만 새로운 것은 설치하지 않는다**(SDIO 기본값에서 "Newer"는 꺼져 있다).
- 지금 드라이버의 점수는 레지스트리(`Enum\<장치>` → `Control\Class\<Driver>`의 MatchingDeviceId·InfPath)로
  `%windir%\INF\<InfPath>`를 같은 방식으로 채점한다. INF를 못 읽으면 ID 위치만으로 추정(서명 있음, FeatureScore 0xFF 가정).
- 이유 끝에 `[matched <맞은 장치 ID>; current <지금 드라이버의 MatchingDeviceId>]`와 점수(16진)를 보여 준다.
- SDIO 팩 전용 폴더 규칙(`intel_2nd\`, `_nb\`, `matchver\`, `matchmarker\` 등)과 하드웨어 블랙리스트는 따르지 않는다.
- `list`가 장치별 선택(+ 설치 / - 유지)과 이유를 보여 준다. 레지스트리 읽기는 관리자 권한이 필요 없다.

**폴더 소스**: 폴더 안의 INF와 함께 폴더(하위 폴더 포함) 안의 모든 `.zip`/`.7z`/`.wim` 팩을 후보로 쓴다(WIM은 이미지 1).
팩 안의 INF는 `DP_Chipset.7z|AMD/x.inf`처럼 표시된다(`|`는 Windows 파일 이름에 못 쓰는 문자라 구분자로 씀).
설치할 때는 팩마다 고른 INF의 폴더만 풀고, `/all`이면 팩마다 통째로 풀어 넣는다. 읽을 수 없는 팩은 건너뛰고 알린다.
**SDIO 색인 사용**: `.7z` 팩 옆의 `indexes\<팩 이름>.bin`(또는 상위 폴더의 `indexes\`, SDIO 기본 구조)이 있으면
팩을 열지 않고 SDIO가 만들어 둔 색인에서 INF 정보(모델·HWID·섹션 장식·FeatureScore·CatalogFile·`.cat` OSAttr·DriverVer)를 읽는다.
- 형식: `"SDW"` + 버전(0x205/0x204) + LZMA(7-Zip으로 풂) 또는 비압축 본문. 구조체 배열(inffile 132B, 제조사 16B, 모델 24B, HWID 12B, 문자열 풀).
  버전이 다르거나 구조가 맞지 않으면 색인을 버리고 팩을 직접 읽는다.
- SDIO 색인에는 SDIO가 해석하지 못한 INF가 빈 항목으로 남아 있다(예: DP_Sound_Intel 289개 중 237개, 대부분 UTF-16 INF).
  그런 INF만 팩에서 골라 풀어(`7z x @목록`) 직접 읽으므로, 결과는 팩을 직접 읽을 때와 같다.
- SDIO 109개 팩 전체 미리보기: 534초 → 102초.
- 색인과 팩은 이름으로만 맞춘다(SDIO와 같음). 팩을 같은 이름으로 바꿔 넣으면 색인을 지우거나 갱신해야 한다.
- 찾는 위치는 GUI **설정 → SDIO 색인 위치...**에서 바꾼다: 자동(팩 폴더의 `indexes\` → 상위 폴더의 `indexes\`, 기본) /
  팩과 같은 폴더의 `indexes\`만 / 지정한 폴더 / 사용 안 함. exe 옆 `drvinst.ini`(`SdioIndex=Auto|Same|Folder|Off`, `SdioIndexFolder=`)에 저장되고 CLI도 읽는다.

**자체 색인(`.drvidx`)**: `drvinst index <폴더|팩> [<저장 폴더>]` 또는 GUI의 **색인 → 색인 만들기...**.
팩마다 `<저장 폴더>\<팩 이름>.drvidx`(gzip, 탭 구분 텍스트)를 만든다. 기본 저장 폴더는 `<소스>\indexes`.
- 이미 있는 색인은 팩의 크기·수정 시각이 같으면 그대로 두고, 없거나 낡았거나 깨진 것만 다시 만든다.
- 다시 만들 때 SDIO 색인(`.bin`)이 있으면 그것을 바탕으로 하고, SDIO가 해석하지 못한 INF만 팩에서 읽는다. 없으면 팩의 INF를 모두 읽는다.
- 미리보기·설치는 자체 색인 → SDIO 색인 → 팩 순으로 쓴다. 색인은 `팩 폴더\indexes`와 그 위 폴더들의 `indexes\`에서 찾고,
  다른 곳에 두었으면 CLI `/index:<폴더>`로 알려 준다(GUI는 색인을 만든 폴더를 기억한다). 팩 밖의 INF는 색인하지 않는다(직접 읽어도 빠름).
- 색인 이름은 팩 이름만 쓴다: 하위 폴더에 같은 이름의 팩이 둘 있으면 서로 덮어쓴다.

**드라이버팩 만들기** (GUI **도구 → 드라이버팩 만들기...**): 폴더나 팩 파일의 INF를 모두 나열하고, 체크한 드라이버만 새 팩으로 만든다.
- 목록: INF, 장치 종류(`Class`), 제공자(`Provider`, `[Strings]` 풀이), 날짜·버전, OS, 아키텍처.
  - OS: `.cat`의 OSAttr(서명된 Windows: XP, 7, 10/11 …). `.cat`이 없으면 모델 섹션 장식의 최소 버전(`10/11+`), 그것도 없으면 "미지정".
  - 아키텍처: 있는 모델 섹션의 장식(`NTamd64` → amd64, 장식 없음·`NT` → x86).
- 왼쪽 OS / 아키텍처 / 장치 종류 / 제공자 목록에서 값을 체크하면 그 값의 드라이버가 한꺼번에 선택되고, 풀면 해제된다.
  일부만 선택된 값은 회색 체크로 보인다.
- 형식: `.zip`(내장), `.7z`·`.wim`(7-Zip 필요). 한 파일로, 또는 장치 종류별·원본 팩별로 나눠 `<이름>_<장치 종류|팩>.<형식>` 여러 개로 만든다.
- INF마다 그 폴더(하위 폴더 포함)를 통째로 담는다(설치 때와 같은 단위). 같은 폴더의 다른 INF도 함께 들어간다.
  폴더 소스의 팩은 팩 이름 폴더 아래에 담긴다(`DP_LAN.7z|x/a.inf` → `DP_LAN/x/a.inf`).
- 목록은 색인(자체·SDIO)을 쓰므로 색인을 먼저 만들어 두면 빠르다. 자체 색인 형식이 2가 되어(장치 종류·제공자 추가) 예전 색인은 다시 만들어진다.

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
src\DriverPack.cs      INF 요약(장치 종류·제공자·OS·아키텍처)과 드라이버팩 만들기 (DriverService의 partial)
src\Program.cs         CLI 진입점 (scan / list / install / index / selftest)
src\MainForm.cs        WinForms GUI (DriverService를 백그라운드 스레드에서 호출)
src\PackForm.cs        GUI 드라이버팩 만들기 창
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
- [x] 폴더 안의 팩 파일들을 소스로 받기 (SDIO처럼 팩 여러 개로 나뉜 구조)
- [x] SDIO 팩 색인(`indexes\*.bin`) 읽기 + 색인이 놓친 INF만 팩에서 보충
- [x] 자체 INF 색인(`.drvidx`) 만들기·저장 (CLI `index`, GUI 색인 메뉴), 바뀐 팩만 다시 색인
- [ ] ezdrv(EDv9) 지원: `.infx`와 `.db`의 BLOB이 암호화돼 있음(팩마다 32바이트 `.key`, 단순 AES-256 ECB/CBC는 아님) → 복호화 방식 분석 필요
- [x] WinForms GUI: 장치 목록, 소스 선택/드래그&드롭, 미리보기, 설치(진행 표시·결과·재검색), 관리자 재실행
- [x] 드라이버팩 만들기: INF 목록에서 OS·아키텍처·장치 종류·제공자로 골라 zip/7z/wim 한 파일 또는 여러 파일로
- [ ] GUI 다듬기: 엔진 메시지 한글화, 설치 진행 단계(추출/설치) 구분

## 주의
- `install`은 시스템을 변경하며 관리자 권한이 필요하다. 비관리자로 실행하면 거부하고 안내한다.
- 드라이버팩(데이터)은 본 도구에 포함하지 않는다 — 사용자가 지참. (팩 배포는 별도 라이선스 사안)
