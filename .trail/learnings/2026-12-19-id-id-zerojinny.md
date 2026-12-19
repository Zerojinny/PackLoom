---
title: "남과 나누는 드라이버 목록에는 하드웨어 ID를 넣고, 소스에 없는 드라이버는 ID로 가장 비슷한 것을 고른다"
author: Zerojinny
date: 2026-12-19
branch: master
cost: { minutes: 15, tokens: 164146 }
id: l-b59ea183
scope: repo
status: active
src: agent
---

## Decided
최종 목표가 여러 사용자가 목록을 나눠 각자의 팩을 만드는 것이다. 받는 사람에게는 목록을 만든 소스가 없으므로, 경로만 든 목록으로는 비슷한 드라이버를 정확히 찾을 수 없다. 그래서 내보내는 파일에만 INF마다 버전과 하드웨어 ID를 넣고, 내 PC에 저장하는 목록은 예전 형식을 그대로 둔다.
없는 INF는 하드웨어 ID마다 같은 아키텍처와 Windows에서 도는 가장 새 INF로 바꾼다. 더 오래된 것뿐이면 그것을 고르고 개수를 알린다. 빠뜨리는 것보다 낫기 때문이다.
공유용 PC 목록의 이름은 임의로 만든다. "PC 1"처럼 정하면 여러 사람의 목록을 합칠 때 같은 PC로 세기 때문이다.
In the code: SaveSharedSelection(gzip, "drvsel 2" + 색인 본문), LoadSelectionRecords, FitList, InfFinder(CheckPack과 공용), ForSharing, PackForm.OpenSelection.

## Tried and ruled out
- 경로만으로 찾기(팩 이름의 날짜만 무시): 예전 SDIO 목록에서 없는 458개 중 352개만 찾았다. ID로는 457개를 찾았기 때문에, ID가 없을 때만 쓴다.
- 온라인 공유 서버, 팩 파일 자체의 공유: 운영 책임과 제조사 드라이버 재배포 문제 때문에 뺐다. 목록만 나누고 드라이버는 각자의 소스에서 가져온다.

## Watch out
- 블루투스 주소는 인스턴스 경로뿐 아니라 하드웨어 ID에도 들어 있다. GUID의 마지막 12자리도 같은 모양이라, 앞이 "-"이면 주소로 보지 않는다.
- 만든 팩 안의 기록(drvpack.txt, drvpack.pcs)에는 여전히 소스 경로와 PC 이름이 들어간다.
- 색인 본문 형식을 바꾸면 공유 파일의 번호(drvsel 2)도 올려야 한다. 같은 쓰기/읽기 코드를 쓰기 때문이다.
