# drvinst — 범용 드라이버 설치 도구 (기초 코어)

투명한(소스 공개·AV 친화) 드라이버 설치 도구. 여러 드라이버팩 형식을 지원하는 것을 목표로 하되,
지금은 **기본 설치 코어**(폴더 안의 .inf → 현재 하드웨어에 맞는 것만 설치)부터 시작한다.

## 스택
- **C# / .NET Framework 4.8** — Windows 내장 `csc.exe`로 빌드(SDK·NuGet·인터넷 불필요).
  모든 Win10/11에 런타임이 이미 있어 **단일 exe, 런타임 동봉 불필요**.
- 핵심 로직은 `DriverService`에 분리 → 추후 WinForms GUI가 그대로 재사용.

## 빌드
cmd 창에서 이 폴더로 이동 후:
```
build.cmd
```
→ `bin\drvinst.exe` 생성. (PowerShell에서 돌릴 땐 `.\build.cmd` 또는 아래 직접 호출)
```
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /target:exe /platform:x64 ^
  /out:bin\drvinst.exe /reference:System.dll /reference:System.Core.dll /reference:System.Management.dll ^
  src\DriverService.cs src\Program.cs
```

## 사용법
```
drvinst scan [/problem]                 현재 PnP 장치와 하드웨어 ID 열거 (/problem = 드라이버 없음/오류만). 읽기 전용.
drvinst install [/all] <folder|.zip|.7z|.wim>  폴더/압축에서 현재 하드웨어에 맞는 드라이버만 설치. 관리자 권한 필요.
drvinst selftest                               HWID 매처 + zip 선별 추출 자체 점검(관리자·하드웨어 불필요). 0=통과.
```
`install`은 폴더면 그대로, 압축이면 임시 폴더에 풀어
`pnputil /add-driver "<folder>\*.inf" /subdirs /install`을 호출한 뒤 임시 폴더를 지운다.
Windows가 매칭을 수행하므로 맞지 않는 드라이버는 설치되지 않는다.

**선별 추출**: 압축을 통째로 풀지 않고, 먼저 INF만 읽어 이 PC의 하드웨어 ID(HardwareID+CompatibleID)와
대조한 뒤 매칭된 드라이버 폴더만 추출한다(대형 팩에서 시간·용량 절약). 실제 설치 매칭은 그대로 pnputil이 하므로,
선별은 "무엇을 풀지"만 거른다(과잉 추출은 무해, 과소 추출만 위험). 설계는 자매 프로젝트 `pedrv`를 참고했다.
- .zip: .NET 엔트리 단위로 선별(외부 도구 불필요)
- .7z: `7z.exe`가 있으면 INF만 먼저 추출→매칭→매칭 폴더만 추출. 없으면 `tar.exe`로 전체 추출
- .wim: 선별 미지원(마운트 필요) → `dism /apply-image`(index 1)로 전체 추출
- `/all`: 선별 없이 전체를 추출(매처가 놓치는 드라이버가 의심될 때의 탈출구)

## 구조
```
src\DriverService.cs   핵심 엔진: Scan(), InstallFrom(path,all), Extract(), HwidSet 매처  (UI 없음, GUI 재사용용)
src\Program.cs         CLI 진입점 (scan / install / selftest)
build.cmd              csc 빌드 스크립트
bin\drvinst.exe        산출물
```

## 상태 / 로드맵
- [x] 기본 코어: 하드웨어 스캔 + 폴더 기반 매칭 설치 (pnputil)
- [x] 압축 입력: .zip/.7z/.wim을 임시 폴더에 풀어 설치 (최종목표 #1의 "설치" 부분)
- [x] 선택적 설치 고도화: INF만 먼저 읽어 HWID 매칭 → 매칭된 것만 추출 (.zip/.7z). pnputil이 최종 설치 매칭 (pedrv 참고)
- [ ] wim 선별 추출: 읽기 전용 마운트 후 매칭 폴더만 (현재 .wim은 전체 추출)
- [ ] WinForms GUI (장치 목록·진행률·결과)
- [ ] 드라이버팩 형식 플러그인: 일반 폴더 / .wim / (가장 나중) **ezdrv(.wim+.db+.key)**
      - ezdrv .db=SQLite HWID 색인, .key=32B 난독화 키(동봉, 보안 아님). 색인 없이도 설치 가능하므로 선택 기능.

## 주의
- `install`은 시스템을 변경하며 관리자 권한이 필요하다. 비관리자로 실행하면 거부하고 안내한다.
- 드라이버팩(데이터)은 본 도구에 포함하지 않는다 — 사용자가 지참. (팩 배포는 별도 라이선스 사안)
