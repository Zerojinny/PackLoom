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
- **미리보기**: 설치하지 않고 이 PC에 맞는 INF 목록만 보여 준다(폴더/.zip/.7z/.wim, .7z·.wim은 7-Zip 필요).
- **설치**: 확인 후 설치하고, 끝나면 장치를 다시 검색해 문제 장치가 해결됐는지 바로 보여 준다. "전체 추출"은 CLI의 `/all`.
- 관리자가 아니면 검색·미리보기만 되고 설치 버튼은 꺼진다. "관리자로 다시 실행"이 소스 경로를 넘겨 다시 띄운다.
- 화면 자동 점검: `powershell -ExecutionPolicy Bypass -File tools\gui-smoke.ps1 -Source <팩> -Shot out.png`
  (버튼 하나를 눌러 화면을 캡처한다. 파일은 BOM 있는 UTF-8로 유지할 것)

## 사용법 (CLI)
```
drvinst scan [/problem]                        현재 PnP 장치와 하드웨어 ID 열거 (/problem = 드라이버 없음/오류만). 읽기 전용.
drvinst list <folder|.zip|.7z|.wim[:N]>                 이 PC에 맞는 INF만 표시(설치 안 함). 관리자 불필요.
drvinst install [/all] <folder|.zip|.7z|.wim[:N]>       폴더/압축에서 현재 하드웨어에 맞는 드라이버만 설치. 관리자 권한 필요.
drvinst selftest                               HWID 매처 + 미리보기 + zip 선별 추출 자체 점검(관리자·하드웨어 불필요). 0=통과.
```
종료 코드: 0 성공(맞는 드라이버가 없어 할 일이 없을 때 포함), 2 오류, 그 외는 pnputil 종료 코드(3010 = 재부팅 필요).
`install`은 폴더면 그대로, 압축이면 임시 폴더에 풀어
`pnputil /add-driver "<folder>\*.inf" /subdirs /install`을 호출한 뒤 임시 폴더를 지운다.
Windows가 매칭을 수행하므로 맞지 않는 드라이버는 설치되지 않는다.

**선별 추출**: 압축을 통째로 풀지 않고, 먼저 INF만 읽어 이 PC의 하드웨어 ID(HardwareID+CompatibleID)와
대조한 뒤 매칭된 드라이버 폴더만 추출한다(대형 팩에서 시간·용량 절약). 실제 설치 매칭은 그대로 pnputil이 하므로,
선별은 "무엇을 풀지"만 거른다(과잉 추출은 무해, 과소 추출만 위험). 설계는 자매 프로젝트 `pedrv`를 참고했다.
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
- [x] WinForms GUI: 장치 목록, 소스 선택/드래그&드롭, 미리보기, 설치(진행 표시·결과·재검색), 관리자 재실행
- [ ] GUI 다듬기: 장치별로 어떤 INF가 매칭됐는지 표시, 엔진 메시지 한글화, 설치 진행 단계(추출/설치) 구분
- [ ] 드라이버팩 형식 플러그인: 일반 폴더 / .wim / (가장 나중) **ezdrv(.wim+.db+.key)**
      - ezdrv .db=SQLite HWID 색인, .key=32B 난독화 키(동봉, 보안 아님). 색인 없이도 설치 가능하므로 선택 기능.

## 주의
- `install`은 시스템을 변경하며 관리자 권한이 필요하다. 비관리자로 실행하면 거부하고 안내한다.
- 드라이버팩(데이터)은 본 도구에 포함하지 않는다 — 사용자가 지참. (팩 배포는 별도 라이선스 사안)
