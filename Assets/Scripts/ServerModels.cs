using System;
using System.Collections.Generic;

// 서버(Apps Script) 응답 모양. 필드 이름은 Game.gs / Players.gs 와 똑같이 맞춥니다.
// JsonUtility는 null 객체를 빈 객체로 채우므로, "없음"은 IsEmpty/Has* 로 판단합니다.

[Serializable]
public class GameResponse
{
    public bool ok;
    public string action;
    public ServerError error;

    public string scene;               // town, adventure, encounter
    public EncounterInfo encounter;    // 마주친 몬스터 (없으면 name이 빈 값)
    public QuestInfo currentQuest;
    public PlayerState nextState;
    public List<ActionInfo> nextActions = new List<ActionInfo>();

    // 행동 결과 (login 응답에는 없음)
    public Summary summary;
    public BattlePlayer player;
    public EncounterInfo enemy;        // battle 응답의 전투 상대
    public List<BattleEvent> events = new List<BattleEvent>();
    public LevelUp levelUp;
    public List<CompletedQuest> completedQuests = new List<CompletedQuest>();
    public string logId;               // battle 응답: AI 전투 리포트 요청에 씀
    public string text;                // ai_report 응답: {action:"ai_report", text}
    public List<ShopItem> shop = new List<ShopItem>(); // 예전 화면용. market이 비었을 때만 씀
    public List<ShopItem> market = new List<ShopItem>(); // 장터 상점 탭. scene "shop"일 때만 항목이 옴 (다른 장면은 [])
    public List<SmithItem> smith = new List<SmithItem>(); // 장터 대장간 탭. 무기, 갑옷 한 줄씩
    public string smithTalk;           // 대장장이의 말 한 줄. 장터에서 대장간 탭을 처음 열 때 로그에 씀 (없으면 "")
    public List<MapChoice> maps = new List<MapChoice>(); // scene "map"일 때만 항목이 옴 (다른 장면은 [])
    public NewMapInfo newMap;          // summary.result "NEW_MAP"일 때만 옴
    public ArenaInfo arena;            // scene "arena"일 때만 옴 (다른 장면은 null)
    public StoryEvent @event;          // 선택지 사건. 없으면 null (JSON 키는 "event")

    /// <summary>
    /// 실제 서버 JSON은 키가 빠지거나 null이라 FromJson 뒤 string·객체·리스트가 null일 수 있습니다.
    /// FromJson 직후 불러 빈 값으로 채웁니다. 이미 있는 값은 바꾸지 않습니다.
    /// </summary>
    public GameResponse FillDefaults()
    {
        action ??= ""; scene ??= ""; logId ??= ""; text ??= "";
        error ??= new ServerError(); error.code ??= ""; error.message ??= "";
        encounter = Fill(encounter);
        enemy = Fill(enemy);
        currentQuest ??= new QuestInfo(); currentQuest.id ??= ""; currentQuest.title ??= "";
        nextState ??= new PlayerState();
        nextState.nickname ??= ""; nextState.location ??= ""; nextState.mapId ??= ""; nextState.weapon ??= ""; nextState.armor ??= "";
        nextActions ??= new List<ActionInfo>();
        nextActions.RemoveAll(a => a == null);
        foreach (ActionInfo a in nextActions) { a.id ??= ""; a.label ??= ""; a.hint ??= ""; a.reason ??= ""; }
        summary ??= new Summary(); summary.result ??= "";
        player ??= new BattlePlayer(); player.name ??= "";
        events ??= new List<BattleEvent>();
        events.RemoveAll(e => e == null);
        foreach (BattleEvent e in events) { e.type ??= ""; e.actor ??= ""; e.target ??= ""; e.text ??= ""; }
        levelUp ??= new LevelUp();
        completedQuests ??= new List<CompletedQuest>();
        completedQuests.RemoveAll(q => q == null);
        foreach (CompletedQuest q in completedQuests) { q.id ??= ""; q.title ??= ""; }
        arena ??= new ArenaInfo();
        arena.season ??= new SeasonInfo();
        arena.season.start ??= ""; arena.season.end ??= ""; arena.season.label ??= ""; arena.season.lastWinner ??= "";
        arena.opponents ??= new List<ArenaOpponent>();
        arena.opponents.RemoveAll(o => o == null);
        foreach (ArenaOpponent o in arena.opponents) { o.name ??= ""; o.reason ??= ""; }
        arena.ranking ??= new List<ArenaRank>();
        arena.ranking.RemoveAll(k => k == null);
        foreach (ArenaRank k in arena.ranking) k.name ??= "";
        arena.history ??= new List<ArenaHistory>();
        arena.history.RemoveAll(h => h == null);
        foreach (ArenaHistory h in arena.history) { h.role ??= ""; h.opponent ??= ""; h.result ??= ""; }
        newMap ??= new NewMapInfo(); newMap.id ??= ""; newMap.name ??= "";
        @event ??= new StoryEvent();
        @event.id ??= ""; @event.title ??= ""; @event.story ??= ""; @event.ask ??= "";
        maps ??= new List<MapChoice>();
        maps.RemoveAll(m => m == null);
        foreach (MapChoice m in maps) { m.id ??= ""; m.name ??= ""; m.effect ??= ""; m.reason ??= ""; }
        shop = Fill(shop);
        market = Fill(market);
        smith = Fill(smith);
        smithTalk ??= "";
        return this;
    }

    private static List<T> Fill<T>(List<T> items) where T : ShopItem
    {
        items ??= new List<T>();
        items.RemoveAll(i => i == null);
        foreach (T i in items) { i.id ??= ""; i.name ??= ""; i.kind ??= ""; i.effect ??= ""; i.reason ??= ""; }
        return items;
    }

    private static EncounterInfo Fill(EncounterInfo e)
    {
        e ??= new EncounterInfo();
        e.name ??= ""; e.art ??= "";
        return e;
    }

    public bool HasEvents => events != null && events.Count > 0;
    public bool HasState => nextState != null && !string.IsNullOrEmpty(scene);
    public bool HasEnemy => enemy != null && !enemy.IsEmpty;
    public bool HasEncounter => encounter != null && !encounter.IsEmpty;
    public bool HasMaps => scene == "map" && maps != null && maps.Count > 0;
    public bool HasStoryEvent => @event != null && !string.IsNullOrEmpty(@event.title);
    public bool HasQuest => currentQuest != null && !string.IsNullOrEmpty(currentQuest.title);
}

/// <summary>상점 품목. 구입: {"action":"buy","itemId":id}</summary>
[Serializable]
public class ShopItem
{
    public string id;
    public string name;
    public string kind;    // potion, weapon, armor
    public string effect;
    public int price;
    public bool equipped;
    public bool enabled;
    public string reason;  // enabled가 false일 때 이유
}

/// <summary>대장간 강화 줄. 강화: {"action":"buy","itemId":"up_weapon"}. effect 예: "공격 +15 → 17 · 성공 90%"</summary>
[Serializable]
public class SmithItem : ShopItem
{
    public int rate;       // 성공 %
    public int plus;       // 지금 단계
    public int maxPlus;    // 최고 단계 (10)
}

/// <summary>고를 수 있는 모험 지역. 고르기: {"action":"go_{id}"}. effect 예: "몬스터 Lv.12 · 승리 60G · 강적 30%"</summary>
[Serializable] public class MapChoice { public string id, name, effect; public bool enabled; public string reason; }

/// <summary>사건 창 내용. 선택지는 nextActions의 choice_1~3. ask는 수수께끼에만 있음</summary>
[Serializable] public class StoryEvent { public string id, title, story, ask; }

/// <summary>새로 발견한 모험 지역. id: grassland, moss_forest, rocky_ridge, ancient_gate</summary>
[Serializable] public class NewMapInfo { public string id; public string name; }

/// <summary>아레나. 도전: {"action":"pvp_battle","opponent":닉네임}</summary>
[Serializable]
public class ArenaInfo
{
    public int left, limit, cost, rating, myRank;
    public List<ArenaOpponent> opponents = new List<ArenaOpponent>(); // 최대 4
    public List<ArenaRank> ranking = new List<ArenaRank>();           // 최대 7
    public List<ArenaHistory> history = new List<ArenaHistory>();     // 최대 7
    public SeasonInfo season = new SeasonInfo();                      // 주간 시즌
}

/// <summary>예: label "12.21 ~ 12.27", lastWinner "히히 1234점" 또는 ""</summary>
[Serializable] public class SeasonInfo { public string start, end; public int daysLeft; public string label, lastWinner; }

[Serializable] public class ArenaOpponent { public string name; public int level, rating; public bool isBot, enabled; public string reason; }
[Serializable] public class ArenaRank { public int rank; public string name; public int level, rating; public bool isMe; }
[Serializable] public class ArenaHistory { public string role; public string opponent; public string result; public int ratingDelta; }

[Serializable] public class ServerError { public string code; public string message; }

[Serializable]
public class EncounterInfo
{
    public string name;
    public int level;
    public int maxHp;
    public int startHp;
    public string art;   // 서버 값: wolf, imp. Resources/Art/{art}_{포즈} 로 불러옴
    public bool elite;

    public bool IsEmpty => string.IsNullOrEmpty(name);
}

[Serializable]
public class QuestInfo { public string id; public string title; public int progress; public int goal; public int rewardGold; }

[Serializable]
public class PlayerState
{
    public string nickname;
    public int day;
    public string location;
    public string mapId;
    public int level, exp, expToNext, atk, def, statPoints;
    public int potions, meals, materials;
    public string weapon, armor;
    public int hp, maxHp, stamina, maxStamina;
    public int gold, rating, arenaLeft;
    public bool armored;   // 갑옷을 입었으면 마을·상점·모험의 idle을 player_armor로
}

[Serializable]
public class ActionInfo
{
    public string id;      // adventure, sleep, explore, rest, potion, town, battle, flee
    public string label;
    public string hint;
    public string reason;  // enabled가 false일 때 이유
    public int costStamina;
    public bool enabled;
}

[Serializable]
public class Summary
{
    public string result;  // WIN, LOSE, MONSTER, GOLD, POTION, FLED, FLEE_FAILED
    public int goldDelta, expDelta, potionDelta, hpDelta;
}

[Serializable] public class BattlePlayer { public string name; public int level; public int startHp; public int maxHp; }

[Serializable]
public class BattleEvent
{
    public int step;
    public string type;    // TEXT, WARN, HEAL, ATTACK, SKILL
    public string actor;   // player, enemy (공격 이벤트만)
    public string target;  // player, enemy (공격 이벤트만)
    public int value;
    public int targetHp;
    public string text;

    public bool IsHit => !string.IsNullOrEmpty(target);
}

[Serializable]
public class LevelUp
{
    public int level, maxHp, atk, statPoints;
    public bool IsEmpty => level <= 0;
}

[Serializable] public class CompletedQuest { public string id; public string title; public int rewardGold; }
