---
title: "화면의 한국어 이름은 코드를 고치지 않고 exe 옆 lang\\ko.txt로 바꾼다"
author: Zerojinny
date: 2026-12-23
branch: master
cost: { minutes: 1, tokens: 1360 }
id: l-327e4bbd
scope: repo
status: active
src: agent
---

## Decided
사용자가 메뉴 이름을 직접 바꾸고 싶어 했다. lang\ko.txt로 덮어쓰는 방법을 골랐다. 빌드가 필요 없고, C# 프로그램과 drvsetupxp가 이미 같은 파일을 읽기 때문이다.

## Tried and ruled out
소스의 한국어, en.txt의 키, 문서를 스크립트로 한꺼번에 바꾸기: 고칠 곳이 많아 작업이 크기 때문에 사용자가 고르지 않았다.

## Watch out
- ko.txt는 bin에 자동으로 복사되지 않는다. build.cmd가 en.txt만 넣기 때문이다. 사용자가 exe 옆 lang 폴더에 직접 둔다.
- 이름을 바꿔도 설명서의 메뉴 이름은 그대로다.
- 코드의 문구가 바뀌면 ko.txt의 그 줄은 키가 안 맞아서 원래 문구가 나온다.

In the code: lang/ko.txt는 en.txt에서 만든 틀이다(676개, '>' 줄을 고친다). 언어가 ko일 때 Lang.Load와 engine.cpp의 LoadLanguage가 읽는다.
