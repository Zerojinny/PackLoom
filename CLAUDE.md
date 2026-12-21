# CLAUDE.md

## UI 선호

- 사용자는 Claude 데스크톱 앱(Code 탭)이 추천하는 UI 방향을 CLI가 추천하는 방향보다 더 선호한다.
  데스크톱 앱은 시안 B(UI 시안 아티팩트, `src/Workbench.cs`의 부품)처럼 현대적이고 정돈된 화면을 제안한다.
  UI를 제안하거나 바꿀 때는 이 방향을 따른다.

## 문서

- README와 사용 설명서는 한국어와 영어 두 벌로 둔다: `README.md`(한국어, GitHub 기본)·`README.en.md`, `manual.ko.md`·`manual.en.md`.
  맨 위에서 서로 링크한다. 한쪽을 고치면 다른 쪽도 같은 내용으로 고친다.
  영어판의 메뉴·단추 이름은 `lang/en.txt`의 번역과 같게 쓴다.
