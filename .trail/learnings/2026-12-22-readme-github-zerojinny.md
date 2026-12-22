---
title: README와 사용 설명서는 한국어·영어 두 벌로 두고 GitHub 기본은 한국어
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 1, tokens: 1586 }
id: l-aabe8bc4
scope: repo
status: active
src: agent
touches:
  - README.md
  - README.en.md
  - manual.ko.md
  - manual.en.md
  - lang/en.txt
---

## Decided
- README와 사용 설명서를 한국어와 영어로 따로 두고, 각 문서 맨 위에서 서로 링크한다. 사용자가 영어권 사용자도 읽을 수 있게 해 달라고 했기 때문이다.
- GitHub 첫 화면에 나오는 README.md를 한국어판으로 둔다. 영어판은 README.en.md다. GitHub는 README.md만 기본으로 보여 주고, 사용자가 한국어를 기본으로 정했기 때문이다.
- 한쪽을 고치면 다른 쪽도 같은 내용으로 고친다. 그렇지 않으면 두 판의 내용이 금방 어긋난다.
- 영어판의 메뉴와 단추 이름은 lang/en.txt의 번역을 그대로 쓴다. 그래야 실제 영어 화면과 맞는다.

## Watch out
- 문서는 코드나 빌드가 참조하지 않는다. 그래서 기능을 바꿔도 문서는 저절로 따라오지 않는다.
- 영어판을 만들 때 한국어 README가 이미 코드와 어긋나 있었다(.wim 압축과 팩 기록, 7z 512 MB 블록, 다시 만들 때 소스 경로를 비교하지 않음). 기능을 바꾸면 두 언어의 문서를 함께 확인한다.

In the code: README.md, README.en.md, manual.ko.md, manual.en.md, lang/en.txt; 규칙은 CLAUDE.md의 "## 문서"에 있다.
