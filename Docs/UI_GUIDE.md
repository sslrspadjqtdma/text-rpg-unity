# 텍스트 RPG Unity 화면 명세
완성 모습: Docs/preview.png. 게임 계산은 서버가 한다. Unity는 표시와 입력만 한다.

## 1. 이미지 (Assets/Resources)
모두 Sprite(2D and UI), Single, Full Rect 메시, PPU 100, Mipmap 끔. Canvas의 Reference Pixels Per Unit도 100.
| 파일 | border(L,B,R,T) | 용도 |
|---|---|---|
| UI/panel | 56,56,56,56 | 상태창, 로그창, 팝업 |
| UI/quest | 40,40,40,40 | 퀘스트 (글자색 #3A2A14) |
| UI/btn_green, gold, blue, red, gray | 40,40,40,40 | 버튼 |
| UI/card_player, card_enemy | 0 | 카드 테두리 470x676. Simple, 크기 그대로. 가운데 투명, 배경 위에 겹침 |
| UI/badge | 20,20,20,20 | 작은 표시·작은 버튼 |
| UI/bar_frame | 30,0,30,0 | 바 바탕+테두리(안쪽 불투명), 높이 48 |
| UI/bar_fill | 0 | 바 채움. bar_frame 위에 그리고 안쪽 여백 좌우 24, 위아래 10. Image Filled Horizontal, 색은 tint |
| UI/title | 0 | 가운데 제목판 520x104 |
| UI/fx_slash, fx_hit | 0 | 필살기 / 일반 타격 효과 |
| UI/icon_coin, potion, scroll, sword, shield, clock, up, spark, moon | 0 | 아이콘 |
| Art/bg_player, bg_wolf, bg_imp | 0 | 카드 배경 600x840. 비율 유지, 카드 테두리에서 36 안쪽 영역에 맞추고 넘치면 자름(RectMask2D) |
| Art/{player,wolf,imp}_{포즈} | 0 | 투명 배경 캐릭터. 모두 640x480, 발 위치 동일. 원본 크기 그대로 표시 |

캐릭터 포즈 (서버 art 값 + "_" + 포즈 이름으로 불러온다. 없는 포즈는 idle)
- player: idle, walk, attack, hit, win, armor(나중용, 지금은 쓰지 않음)
- wolf: idle, growl, attack, ko
- imp: idle, taunt, attack, hit, ko
- 방향은 이미 맞춰져 있다(주인공 오른쪽, 몬스터 왼쪽). 뒤집지 않는다

## 2. 배치 (기준 1080x1920, 좌우 여백 40, y는 위에서부터)
Canvas Scaler: Scale With Screen Size, Match 0.5. 배경 #0B1420.
- 상태창 y40 h425: 닉네임+Lv / 시계+날짜·장소 / 골드 / 물약 / HP(#D8402C) 기력(#2F8FE0) 경험치(#2FB59A) 바, 숫자는 바 안 가운데 / statPoints>0이면 "능력치 +n"
- 퀘스트 y488 h100 (없으면 숨김)
- 제목판 y620: 마을 / 모험 / 몬스터 발견 / 전투 · n턴
- 카드 y732 h676, 각 폭 470: 배경 → 테두리 → 캐릭터(가로 가운데, 640x480 상자의 아래쪽이 카드 바닥에서 192 위, 자르지 않음) → 이름+Lv, HP 바. 내 카드만 공격·방어 표시. 적이 없으면 내 카드만 가운데
- 로그 y1434 h280: 스크롤, 최근 50줄
- 버튼 y1752 h134: nextActions 개수(1~4)만큼 같은 폭. label 크게, hint 작게. 비활성은 btn_gray + reason
- 버튼 색: adventure, explore=green / sleep, rest=blue / battle, potion=red / flee=gold / town=gray(활성 글자는 밝게)
- 재생 중 "스킵"과 전투 뒤 "AI 전투 리포트"는 제목판 오른쪽 badge 버튼
글자색: 기본 #F0E6D0, 이름 #F0CF8E, 골드 #FFD76A. 로그: 내 공격 #7FC8FF, 적 공격 #FF8A78, 필살기 #D9A8FF, 보상 #FFD76A, 경고 #FFB83D, 회복 #7FE0A0, AI #7FD8E8

## 3. 연출
- 포즈: 평소 idle(위아래 4px 숨쉬기) / 탐색 요청 중 walk / 몬스터 발견 때 growl·taunt를 0.8초
- 공격하는 쪽: attack 0.35초 + 상대 쪽으로 40px 갔다가 복귀. 맞는 쪽: hit 0.3초(없으면 idle) + 흔들림 + 붉은색 깜빡임
- 승리: player_win, 몬스터 ko. 패배: player_hit, 몬스터 idle
- events를 0.6초 간격으로 재생. ATTACK=fx_hit, SKILL=fx_slash+큰 보라색 숫자. 맞은 카드 흔들림, HP 바는 targetHp까지 0.3초
- HP 0인 적은 ko 포즈 + "처치" 표시. 스킵은 즉시 끝 상태로
- 재생이 끝난 뒤 summary·퀘스트·레벨업을 로그에 쓰고 nextState와 nextActions 반영
- 턴 번호 = 그때까지 나온 target=enemy 이벤트 수

## 4. 통신 (JSON 문자열)
React→Unity: 오브젝트 "WebBridge"의 OnServerResponse(json), OnError(message)
Unity→React: jslib에서 window.dispatchReactUnityEvent("OnAction", UTF8ToString(json))
보낼 값: {"action":"explore"} / {"action":"stat_up","stats":{"atk":1,"def":0,"maxHp":0}} / {"action":"ai_report","type":"battle","id":logId}
받는 값 (없는 값은 null이거나 빠짐. JsonUtility는 null을 빈 객체로 만드니 name·title·level로 유무 판단):
- scene(town|adventure|encounter), logId
- encounter{name,level,maxHp,art,elite}
- summary{result(WIN|LOSE|MONSTER|GOLD|POTION|FLED|FLEE_FAILED),goldDelta,expDelta,potionDelta}
- player{startHp,maxHp}, enemy{name,level,startHp,maxHp,art,elite}
- events[{type(TEXT|WARN|HEAL|ATTACK|SKILL),target(player|enemy),value,targetHp,text}]
- levelUp{level,statPoints,maxHp,atk}, completedQuests[{title,rewardGold}], currentQuest{title,progress,goal,rewardGold}
- nextState{nickname,day,location,level,exp,expToNext,atk,def,statPoints,potions,weapon,armor,hp,maxHp,stamina,maxStamina,gold}
- nextActions[{id,label,hint,reason,enabled}]
- ai_report 응답은 {action:"ai_report",text}만 온다: 로그에 추가하고 나머지 화면은 유지
요청 중에는 버튼 전체 잠금. OnError면 문구를 보이고 잠금 해제.
