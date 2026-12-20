---
title: "라이선스는 GPL 3 또는 이후 버전으로 한다"
author: Zerojinny
date: 2026-12-20
branch: master
cost: { minutes: 16, tokens: 36561 }
id: l-5dfe8872
scope: repo
status: active
src: agent
touches:
  - README.md
  - lang/en.txt
  - manual.ko.md
  - src/DriverPack.cs
  - src/PackForm.cs
---

## Decided
- 프로그램은 GPL 3 또는 이후 버전으로 공개한다. 고친 사람이 배포할 때 소스도 공개하게 해서 개선이 사용자들에게 돌아오게 하고, 드라이버 점수와 색인 처리를 같은 라이선스인 SDIO의 소스를 보고 만들었기 때문에.

## Tried and ruled out
- MIT, Apache-2.0: 고친 것을 숨길 수 있고 SDIO의 GPL과 걸릴 수 있기 때문에 뺐다.
- AGPL: 서버 프로그램용이라 지금은 과하기 때문에 뺐다. 공유 웹 서비스를 만들면 다시 본다.

## Watch out
- 다른 프로젝트의 코드를 가져올 때는 GPL 3과 함께 쓸 수 있는지 보고, 원저작자 표시를 소스와 README의 라이선스 절에 남긴다.
- 드라이버 파일의 저작권은 제조사에 있기 때문에 이 라이선스로 허락할 수 없다.

In the code: LICENSE, README.md "라이선스", native/src/engine.cpp의 puff 표시.
