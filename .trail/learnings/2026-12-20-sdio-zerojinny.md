---
title: "풀어 둔 SDIO 팩 폴더도 팩 하나로 색인하고, 바뀌었는지는 폴더 바로 아래만 보고 판단한다"
author: Zerojinny
date: 2026-12-20
branch: master
cost: { minutes: 1, tokens: 3453 }
id: l-e1eee7ca
scope: repo
status: active
src: agent
touches:
  - src/DriverService.cs
  - native/src/engine.cpp
---

## Decided
증상(사용자): SDIO 팩을 풀어 둔 폴더를 여는 데 4분이 걸리고 색인을 만들어도 그대로였다. 색인은 팩 파일(zip/7z/wim)만 대상이라, 드라이버가 안에 갖고 있던 압축 파일 109개만 색인되고 INF 5만 개는 매번 하나씩 읽었다.
이름이 DP_..._26111인 폴더는 팩 하나로 보고 색인한다. 249초가 7.4초가 됐다(HDD).
그 안에 든 zip/7z는 팩으로 보지 않는다. 같은 팩의 7z나 SDIO base로 열 때와 목록이 같아진다(중첩된 INF 480개가 빠짐).
In the code: PackFolderName, SourceFiles, PackSize (src/DriverService.cs), IsPackFolder, PackSize (native/src/engine.cpp).
## Tried and ruled out
폴더 안 전체를 훑어 바뀌었는지 보기: 파일이 50만 개라 훑기만 4~18초가 걸리고, 팩 내용은 이름 끝의 버전으로 정해지므로 뺐다.
## Watch out
폴더 깊은 곳만 고치거나 풀다가 만 폴더를 색인하면 알아채지 못한다. 그 폴더의 색인 파일을 지워야 한다.
C#과 native의 PackSize는 같은 값을 내야 서로의 색인을 쓴다.
