# 지역 고르기 명세
모습: Docs/preview_map.png (왼쪽 처음, 오른쪽 끝까지 내린 모습). 상점·아레나의 목록 패널을 쓰되, 지역은 줄이 커서 스크롤된다.

## 서버 응답 (이미 보냄)
- 마을에서 adventure → scene "map", `maps: [{ id, name, effect, enabled, reason }]` (지금 7개). 다른 장면은 []
- effect 예: "몬스터 Lv.12 · 승리 60G · 강적 30%"
- 고르면 `go_{id}` 행동을 보냄 → scene "adventure"
- nextActions에 go_* 버튼과 town(취소)이 함께 옴. maps가 있으면 go_*는 아래 버튼 줄에서 빼고 town만 보인다

## 화면
- scene "map"은 상점처럼 목록 패널을 켜고 무대를 숨긴다. 아레나 머리글·탭은 끔. 제목판 "어디로 떠날까"
- 보이는 영역 912x588 (패널 기준 x44 y44), 한 줄 160
- 왼쪽 그림 Art/stage_{id} 214x140 (x4), 테두리 2px #B0803E
- 글자 x242: 이름 44 / "몬스터 Lv.12 · 강적 30%" 30 / "승리 60G" 30 금색. effect를 " · "로 나눠 2번째 조각만 셋째 줄로
- 버튼 190x116, x696, 세로 가운데: enabled면 "출발" 40 btn_green, 아니면 reason 32 btn_gray
- 잠긴 지역은 그림 색을 (0.45, 0.47, 0.53)으로 어둡게, 글자는 DimTextColor

## 스크롤
- 로그의 ScrollRect(Viewport+RectMask2D+Content) 방식 재사용. 세로만, Clamped, scrollSensitivity 30
- 오른쪽 끝 x900에 폭 8 스크롤바(바탕 #283446, 손잡이 금색 #D6AA5C)
- 버튼과 그림 위에서 끌어도 스크롤되고, 끌다가 놓을 때 버튼이 눌리지 않아야 한다
- 들어올 때 갈 수 있는 지역 중 가장 높은 곳이 보이도록 위치를 맞춘다
- 상점과 아레나는 크기, 위치, 동작이 지금과 똑같아야 한다
