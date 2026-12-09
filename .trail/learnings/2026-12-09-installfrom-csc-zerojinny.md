---
title: "압축 입력 설치(InstallFrom)와 csc 빌드 방법"
author: Zerojinny
date: 2026-12-09
cost: { minutes: 1, tokens: 2554 }
id: l-31b374bb
scope: repo
status: active
src: agent
---

## Decided
- install 진입점은 DriverService.InstallFrom(path): 폴더면 그대로, 압축이면 임시폴더에 풀고 설치 후 삭제. GUI도 이걸 재사용.
- 압축 해제 분기: .zip=.NET 내장 ZipFile, .wim=dism /apply-image index 1, .7z=7z.exe 있으면 그걸, 없으면 내장 tar.exe(libarchive).

## Watch out
- 빌드: Git Bash에서 `cmd //c build.cmd`는 실행 안 됨. csc.exe(C:\Windows\Microsoft.NET\Framework64\v4.0.30319)를 PowerShell에서 직접 호출. ZipFile 쓰려면 System.IO.Compression.dll + System.IO.Compression.FileSystem.dll 참조 필요.
- .wim은 index 1만 적용(shortcut) — 다중 인덱스 드라이버팩은 나머지 누락.
- .7z의 tar.exe 경로는 Windows 빌드의 libarchive 버전에 의존, 구버전은 실패 가능 -> 7-Zip 설치로 해결.

## Verify
- 관리자/하드웨어 없이 `drvinst selftest`로 zip 추출 경로 자체점검(0=통과).
