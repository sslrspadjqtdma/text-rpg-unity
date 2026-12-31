using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// Unity ↔ React 통신 창구. 씬에 "WebBridge"라는 이름의 오브젝트 하나에 붙입니다.
/// Unity → React : RequestAction(json) → Bridge.jslib SendAction → window.dispatchReactUnityEvent("OnAction", json)
/// React → Unity : sendMessage("WebBridge", "OnServerResponse", json)
/// 에디터에서는 React가 없으므로 Mock 서버가 대신 응답합니다.
/// </summary>
public class WebBridge : MonoBehaviour
{
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] private static extern void SendAction(string json);
#endif

    public static WebBridge Instance { get; private set; }

    /// <summary>서버 응답 JSON 원문. GameStateManager가 구독합니다.</summary>
    public event Action<string> ResponseReceived;

    public bool IsWaiting { get; private set; }

    [Header("Mock (에디터 단독 테스트)")]
    [Tooltip("에디터/WebGL 외 플랫폼에서는 항상 Mock을 씁니다. WebGL 빌드에서도 Mock을 쓰려면 켜세요.")]
    [SerializeField] private bool forceMockInBuild = false;
    [SerializeField] private float mockDelay = 0.3f;
    [Tooltip("탐색 시 정예 몬스터가 나올 확률 (서버는 0.15)")]
    [Range(0f, 1f)] [SerializeField] private float mockEliteRate = 0.3f;
    [Tooltip("비워 두지 않으면 어떤 요청이든 이 JSON을 그대로 응답합니다.")]
    [TextArea(4, 16)] [SerializeField] private string mockResponseOverride = "";

    private MockServer mock;

    private bool UseMock
    {
        get
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return forceMockInBuild;
#else
            return true;
#endif
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        gameObject.name = "WebBridge"; // React sendMessage의 대상 이름과 같아야 함

#if UNITY_WEBGL && !UNITY_EDITOR
        // 한글 IME와 React 입력창이 키보드를 쓸 수 있게 Unity가 키 입력을 가로채지 않음
        WebGLInput.captureAllKeyboardInput = false;
#endif
    }

    /// <summary>{"action":"explore", ...} 형태의 JSON을 보냅니다. 응답 전에는 다시 보내지 않습니다.</summary>
    public bool RequestAction(string json)
    {
        if (IsWaiting)
        {
            Debug.LogWarning("[WebBridge] 이전 요청의 응답을 기다리는 중입니다: " + json);
            return false;
        }
        IsWaiting = true;

        if (UseMock)
        {
            // mockDelay가 0이면 실제 웹처럼 RequestAction 안에서 바로 응답합니다(재진입 시험용).
            if (mockDelay <= 0f) OnServerResponse(MockResponse(json));
            else StartCoroutine(MockRespond(json));
            return true;
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        SendAction(json);
#endif
        return true;
    }

    /// <summary>행동 이름만 보낼 때 쓰는 편의 함수.</summary>
    public bool Send(string action) => RequestAction("{\"action\":\"" + action + "\"}");

    /// <summary>React가 sendMessage로 부릅니다. 실패도 {"ok":false,"error":{...}} 형태로 받아야 잠금이 풀립니다.</summary>
    public void OnServerResponse(string json)
    {
        IsWaiting = false;
        ResponseReceived?.Invoke(json);
    }

    /// <summary>React가 응답 JSON 대신 오류 문구만 보낼 때. 실패 응답과 같게 처리합니다.</summary>
    public void OnError(string message)
    {
        var r = new GameResponse
        {
            ok = false,
            error = new ServerError { code = "CLIENT_ERROR", message = string.IsNullOrEmpty(message) ? "요청에 실패했습니다." : message },
        };
        OnServerResponse(JsonUtility.ToJson(r));
    }

    private IEnumerator MockRespond(string requestJson)
    {
        yield return new WaitForSeconds(mockDelay);
        OnServerResponse(MockResponse(requestJson));
    }

    private string MockResponse(string requestJson)
    {
        string response;
        if (!string.IsNullOrWhiteSpace(mockResponseOverride))
        {
            response = mockResponseOverride;
        }
        else
        {
            mock ??= new MockServer();
            mock.eliteRate = mockEliteRate;
            response = mock.Handle(requestJson);
        }
        Debug.Log("[WebBridge:Mock] " + requestJson + "\n→ " + response);
        return response;
    }

    // ------------------------------------------------------------------
    // Mock 서버: Game.gs 규칙을 간단히 흉내 냅니다. 숫자는 대략만 맞춥니다.
    // ------------------------------------------------------------------

    [Serializable] private class StatPoints { public int atk, def, maxHp; }
    [Serializable] private class ActionRequest { public string action; public StatPoints stats; public string itemId; public string opponent; }

    private class MockServer
    {
        public float eliteRate = 0.3f;

        private string scene = "town";
        private int day = 1, level = 1, exp = 0, hp = 100, maxHp = 100, stamina = 100, gold = 1500, potions = 2; // 장터를 바로 시험할 수 있는 골드
        private int atk = 24, def = 10, statPoints = 3; // 능력치 팝업을 바로 시험할 수 있게 3포인트로 시작
        private int weaponTier, armorTier; // 0 = 기본 장비, 1~3 = w1~w3 / a1~a3
        private int weaponPlus, armorPlus; // 강화 단계. 새 장비로 이어짐
        private const int MaxPlus = 10, PlusValue = 2;
        private int mapIndex, exploreCount; // 탐색 3번째마다 다음 지역으로, 취침하면 grassland

        // 아레나: 상대 4명(봇), 도전하면 승·패를 번갈아 냄
        private int rating = 1000, arenaLeft = 5, pvpCount;
        private const int ArenaLimit = 5, RatingStep = 16, ArenaCost = 25, ArenaWinGold = 50;
        private static readonly string[] OpponentNames = { "백전노장", "철벽수호자", "바람검객", "초보모험가" };
        private readonly int[] opponentLevels = { 7, 5, 4, 2 };
        private readonly int[] opponentRatings = { 1180, 1090, 1030, 960 };
        private readonly List<ArenaHistory> history = new List<ArenaHistory>();
        private static readonly string[] MapIds = { "grassland", "moss_forest", "rocky_ridge", "ancient_gate", "frost_lake", "ember_canyon", "sky_ruins" };
        private static readonly string[] MapNames = { "초원 길목", "이끼 숲", "바람 바위산", "고대 석문", "서리 호수", "불꽃 협곡", "하늘 성터" };
        // 지역 고르기 목록에 보이는 값 (필요 레벨, 몬스터 레벨, 승리 골드, 강적 %)
        private static readonly int[] MapNeedLevels = { 1, 1, 1, 1, 11, 15, 20 }, MapMonsterLevels = { 7, 9, 10, 12, 13, 15, 17 };
        private static readonly int[] MapGolds = { 30, 35, 45, 60, 80, 110, 150 }, MapElites = { 15, 15, 22, 30, 28, 28, 30 };

        // 상점 (Players.gs ITEMS와 같은 이름·값·가격). 물약 값은 임시
        private static readonly string[] WeaponNames = { "낡은 검", "청동검", "강철검", "참마검" };
        private static readonly string[] ArmorNames = { "누비옷", "가죽 갑옷", "철갑옷", "두정갑" };
        private static readonly int[] WeaponValues = { 0, 4, 9, 16 }, WeaponPrices = { 0, 120, 300, 700 };
        private static readonly int[] ArmorValues = { 0, 4, 9, 16 }, ArmorPrices = { 0, 100, 280, 650 };
        private const int PotionPrice = 30, MaxPotions = 9;
        private bool restUsed;
        private EncounterInfo encounter;
        private int questProgress;
        private StoryEvent storyEvent; // 고르기 전까지 남아 있음
        private const int AltarGold = 30;

        public string Handle(string requestJson)
        {
            ActionRequest request;
            try { request = JsonUtility.FromJson<ActionRequest>(requestJson); }
            catch (Exception) { return Fail("BAD_REQUEST", "요청 형식이 올바르지 않습니다."); }
            string action = request?.action ?? "";

            var r = new GameResponse { ok = true, action = action };
            switch (action)
            {
                case "login": break;
                case "ai_report":
                    // 실제 서버처럼 {ok, action, text}만 보냄
                    return "{\"ok\":true,\"action\":\"ai_report\",\"text\":" + Q("(Mock) 필살기 타이밍이 좋았습니다. HP가 절반 아래면 물약을 먼저 쓰는 편이 안전합니다.") + "}";
                case "stat_up":
                    StatPoints s = request.stats ?? new StatPoints();
                    int used = s.atk + s.def + s.maxHp;
                    if (used < 1 || used > statPoints || s.atk < 0 || s.def < 0 || s.maxHp < 0)
                        return Fail("INVALID_STATS", "능력치 포인트가 맞지 않습니다.");
                    statPoints -= used; atk += s.atk * 2; def += s.def * 2; maxHp += s.maxHp * 10; hp += s.maxHp * 10;
                    Text(r, "능력치를 올렸습니다.");
                    break;
                case "adventure": scene = "map"; Text(r, "어디로 떠날까요? 멀수록 몬스터가 강하고 보상이 큽니다."); break;
                case "town": scene = "town"; Text(r, "산마을로 돌아왔습니다."); break;
                case "shop": scene = "shop"; Text(r, "장터에 들어섰습니다."); break;
                case "arena": scene = "arena"; Text(r, "아레나 관중석이 술렁입니다."); break;
                case "pvp_battle":
                    string pvpError = PvpBattle(r, request.opponent ?? "");
                    if (pvpError != null) return Fail("CANNOT_CHALLENGE", pvpError);
                    break;
                case "buy":
                    string buyError = Buy(r, request.itemId ?? "");
                    if (buyError != null) return Fail("CANNOT_BUY", buyError);
                    break;
                case "sleep":
                    day++; hp = maxHp; stamina = 100; restUsed = false; mapIndex = 0;
                    Text(r, day + "일차 아침이 밝았습니다. HP와 기력을 모두 회복했습니다.");
                    break;
                case "rest":
                    if (restUsed) return Fail("REST_USED", "오늘은 사용함");
                    restUsed = true; stamina = Mathf.Min(100, stamina + 50);
                    Text(r, "나무 그늘에 앉아 숨을 골랐습니다.");
                    break;
                case "potion":
                    if (potions < 1) return Fail("NO_POTION", "물약 없음");
                    int heal = Mathf.Min(50, maxHp - hp);
                    hp += heal; potions--;
                    r.summary = new Summary { hpDelta = heal };
                    r.events.Add(new BattleEvent { step = 1, type = "HEAL", value = heal, targetHp = hp, text = "물약을 마셨습니다. (+" + heal + ")" });
                    break;
                case "explore": Explore(r); break;
                case "choice_1": case "choice_2": case "choice_3":
                    if (storyEvent == null) return Fail("NO_EVENT", "진행 중인 사건이 없습니다.");
                    if (action == "choice_1" && gold < AltarGold) return Fail("NO_GOLD", "골드 부족");
                    if (action == "choice_1") { gold -= AltarGold; hp = maxHp; Text(r, "제단이 따뜻하게 빛나며 상처가 아뭅니다. (-" + AltarGold + "G)"); }
                    else if (action == "choice_2") { hp = Mathf.Max(1, hp - 20); exp += 10; Text(r, "피가 스며들자 낯선 기억이 흘러듭니다. (경험 +10)"); }
                    else Text(r, "조용히 절하고 길을 떠났습니다.");
                    storyEvent = null;
                    break;
                case "battle": Battle(r); break;
                case "flee":
                    scene = "adventure";
                    Text(r, encounter.name + "에게서 무사히 도망쳤습니다.");
                    r.summary = new Summary { result = "FLED" };
                    encounter = null;
                    break;
                case string go when go.StartsWith("go_", StringComparison.Ordinal):
                    int target = Array.IndexOf(MapIds, go.Substring(3));
                    if (scene != "map" || target < 0) return Fail("BAD_MAP", "갈 수 없는 지역입니다.");
                    if (level < MapNeedLevels[target]) return Fail("LOCKED_MAP", "Lv." + MapNeedLevels[target] + "부터");
                    scene = "adventure"; mapIndex = target;
                    Text(r, MapNames[target] + "에 들어섰습니다.");
                    break;
                default: return Fail("BAD_ACTION", "Mock이 모르는 요청입니다: " + action);
            }
            FillState(r);
            return ServerJson(r, action != "login");
        }

        /// <summary>
        /// 실제 서버(Game.gs)와 같은 모양의 JSON. JsonUtility.ToJson처럼 모든 키를 채우지 않고,
        /// 없는 키는 빼고 encounter·levelUp은 null로 보내 에디터에서도 null 처리 오류가 드러나게 합니다.
        /// </summary>
        private static string ServerJson(GameResponse r, bool isActionResult)
        {
            var parts = new List<string> { "\"ok\":true", "\"action\":" + Q(r.action) };
            if (isActionResult)
            {
                if (r.summary != null) parts.Add("\"summary\":" + JsonUtility.ToJson(r.summary));
                if (r.player != null) parts.Add("\"player\":" + JsonUtility.ToJson(r.player));
                if (r.enemy != null && !r.enemy.IsEmpty) parts.Add("\"enemy\":" + JsonUtility.ToJson(r.enemy));
                var events = new List<string>();
                foreach (BattleEvent e in r.events) events.Add(EventJson(e));
                parts.Add("\"events\":[" + string.Join(",", events) + "]");
                parts.Add("\"levelUp\":" + (r.levelUp != null && !r.levelUp.IsEmpty ? JsonUtility.ToJson(r.levelUp) : "null"));
                var quests = new List<string>();
                foreach (CompletedQuest q in r.completedQuests) quests.Add(JsonUtility.ToJson(q));
                parts.Add("\"completedQuests\":[" + string.Join(",", quests) + "]");
                if (!string.IsNullOrEmpty(r.logId)) parts.Add("\"logId\":" + Q(r.logId));
                if (r.newMap != null && !string.IsNullOrEmpty(r.newMap.id)) parts.Add("\"newMap\":" + JsonUtility.ToJson(r.newMap));
            }
            parts.Add("\"scene\":" + Q(r.scene));
            EncounterInfo en = r.encounter;
            parts.Add("\"encounter\":" + (en == null || en.IsEmpty ? "null"
                : "{\"name\":" + Q(en.name) + ",\"level\":" + en.level + ",\"maxHp\":" + en.maxHp + ",\"art\":" + Q(en.art) + ",\"elite\":" + (en.elite ? "true" : "false") + "}"));
            parts.Add("\"currentQuest\":" + JsonUtility.ToJson(r.currentQuest));
            parts.Add("\"nextState\":" + JsonUtility.ToJson(r.nextState));
            var actions = new List<string>();
            foreach (ActionInfo a in r.nextActions)
            {
                string json = "{\"id\":" + Q(a.id) + ",\"label\":" + Q(a.label) + ",\"hint\":" + Q(a.hint) + ",\"costStamina\":" + a.costStamina
                              + ",\"enabled\":" + (a.enabled ? "true" : "false");
                if (!a.enabled) json += ",\"reason\":" + Q(a.reason); // 켜진 버튼에는 reason 키가 없음
                actions.Add(json + "}");
            }
            parts.Add("\"nextActions\":[" + string.Join(",", actions) + "]");
            var shop = new List<string>();
            foreach (ShopItem item in r.shop) shop.Add(JsonUtility.ToJson(item));
            parts.Add("\"shop\":[" + string.Join(",", shop) + "]"); // 장터가 아니면 []
            parts.Add("\"market\":[" + string.Join(",", r.market.ConvertAll(i => JsonUtility.ToJson(i))) + "]");
            parts.Add("\"smith\":[" + string.Join(",", r.smith.ConvertAll(i => JsonUtility.ToJson(i))) + "]");
            parts.Add("\"smithTalk\":" + Q(r.smithTalk ?? "")); // 장터가 아니면 ""
            var maps = new List<string>();
            foreach (MapChoice m in r.maps) maps.Add(JsonUtility.ToJson(m));
            parts.Add("\"maps\":[" + string.Join(",", maps) + "]"); // 지역 고르기가 아니면 []
            parts.Add("\"event\":" + (r.@event != null ? JsonUtility.ToJson(r.@event) : "null")); // 사건이 없으면 null
            parts.Add("\"arena\":" + (r.arena != null ? JsonUtility.ToJson(r.arena) : "null")); // 아레나가 아니면 null
            return "{" + string.Join(",", parts) + "}";
        }

        /// <summary>TEXT/WARN은 step·type·text만, HEAL은 value·targetHp 추가, 공격은 actor·target까지.</summary>
        private static string EventJson(BattleEvent e)
        {
            string json = "{\"step\":" + e.step + ",\"type\":" + Q(e.type);
            if (!string.IsNullOrEmpty(e.target)) json += ",\"actor\":" + Q(e.actor) + ",\"target\":" + Q(e.target);
            if (!string.IsNullOrEmpty(e.target) || e.type == "HEAL") json += ",\"value\":" + e.value + ",\"targetHp\":" + e.targetHp;
            return json + ",\"text\":" + Q(e.text) + "}";
        }

        private static string Q(string value) =>
            "\"" + (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

        private void Explore(GameResponse r)
        {
            if (stamina < 10) { Text(r, "기력이 부족합니다."); return; }
            stamina -= 10;
            exploreCount++;
            if (exploreCount == 1) // 첫 탐색은 항상 사건: 사건 창 시험용
            {
                storyEvent = new StoryEvent
                {
                    id = "altar", title = "이끼 낀 제단", ask = "",
                    story = "오래전에 잊힌 제단이 희미하게 빛납니다. 닳아 버린 글자 사이로 한 문장만 읽을 수 있습니다. \"바치는 자에게 돌려주리라.\"",
                };
                Text(r, storyEvent.title + ": " + storyEvent.story);
                return;
            }
            if (exploreCount % 3 == 0)
            {
                mapIndex = mapIndex % 3 + 1; // grassland 뒤로 moss_forest → rocky_ridge → ancient_gate → moss_forest …
                exp += 10;
                r.summary = new Summary { result = "NEW_MAP", expDelta = 10 };
                r.newMap = new NewMapInfo { id = MapIds[mapIndex], name = MapNames[mapIndex] };
                r.events.Add(new BattleEvent { step = 1, type = "TEXT", text = "낯선 길이 눈앞에 펼쳐집니다." });
                r.events.Add(new BattleEvent { step = 2, type = "WARN", text = "새 지역 발견: " + MapNames[mapIndex] + "!" });
                return;
            }
            bool elite = UnityEngine.Random.value < eliteRate;
            bool wolf = UnityEngine.Random.value < 0.5f;
            string baseName = wolf ? "검은늑대" : "숲도깨비";
            int monsterHp = Mathf.RoundToInt((wolf ? 60 : 72) * (elite ? 1.5f : 1f));
            encounter = new EncounterInfo
            {
                name = (elite ? "흉포한 " : "") + baseName, level = level, maxHp = monsterHp,
                art = wolf ? "wolf" : "imp", elite = elite,
            };
            scene = "encounter";
            r.summary = new Summary { result = "MONSTER" };
            r.events.Add(new BattleEvent { step = 1, type = "TEXT", text = "수풀이 크게 흔들립니다." });
            r.events.Add(new BattleEvent { step = 2, type = "TEXT", text = "Lv." + level + " " + encounter.name + " 발견!" });
            if (elite) r.events.Add(new BattleEvent { step = 3, type = "WARN", text = "강한 몬스터입니다! 이기면 골드와 경험치를 2배로 얻습니다." });
        }

        /// <summary>battle과 같은 모양. enemy.art는 "player", 마지막 event는 레이팅 변화 TEXT, 끝나면 마을.</summary>
        private string PvpBattle(GameResponse r, string opponent)
        {
            if (scene != "arena") return "아레나에서만 도전할 수 있습니다.";
            int index = Array.IndexOf(OpponentNames, opponent);
            if (index < 0) return "없는 상대입니다.";
            if (arenaLeft < 1) return "오늘 도전 횟수를 다 썼습니다.";
            if (stamina < ArenaCost) return "기력이 부족합니다.";
            arenaLeft--;
            stamina -= ArenaCost;

            bool win = pvpCount++ % 2 == 0; // 승, 패 번갈아
            int enemyMax = 100 + opponentLevels[index] * 5, enemyHp = enemyMax, myHp = hp;
            for (int turn = 1; turn <= 8 && enemyHp > 0 && myHp > 0; turn++)
            {
                bool skill = turn % 3 == 0;
                int dmg = (win ? 30 : 12) + (skill ? 10 : 0);
                enemyHp = Mathf.Max(0, enemyHp - dmg);
                r.events.Add(new BattleEvent
                {
                    step = r.events.Count + 1, actor = "player", target = "enemy", type = skill ? "SKILL" : "ATTACK",
                    value = dmg, targetHp = enemyHp, text = (skill ? "필살기 [일섬]!" : "날카로운 일격이 명중했습니다!") + " (-" + dmg + ")",
                });
                if (enemyHp <= 0) break;
                int back = (win ? 8 : 24) + (skill ? 6 : 0);
                myHp = Mathf.Max(0, myHp - back);
                r.events.Add(new BattleEvent
                {
                    step = r.events.Count + 1, actor = "enemy", target = "player", type = skill ? "SKILL" : "ATTACK",
                    value = back, targetHp = myHp, text = opponent + (skill ? "의 강한 일격!" : "의 반격!") + " (-" + back + ")",
                });
            }
            int delta = win ? RatingStep : -RatingStep;
            r.events.Add(new BattleEvent
            {
                step = r.events.Count + 1, type = "TEXT",
                text = "레이팅 " + rating + " → " + (rating + delta) + " (" + (delta > 0 ? "+" : "") + delta + ")",
            });
            rating += delta;
            history.Insert(0, new ArenaHistory { role = "attack", opponent = opponent, result = win ? "WIN" : "LOSE", ratingDelta = delta });
            if (history.Count > 7) history.RemoveAt(7);

            r.player = new BattlePlayer { name = "에디터", level = level, startHp = hp, maxHp = maxHp };
            r.enemy = new EncounterInfo { name = opponent, level = opponentLevels[index], startHp = enemyMax, maxHp = enemyMax, art = "player" };
            r.summary = new Summary { result = win ? "WIN" : "LOSE", goldDelta = win ? ArenaWinGold : 0 };
            hp = Mathf.Max(1, myHp); // 받은 피해를 남김
            gold += r.summary.goldDelta;
            r.logId = "a_mock_pvp_" + pvpCount;
            scene = "town";
            return null;
        }

        /// <summary>서버 arena 객체와 같은 모양</summary>
        private ArenaInfo ArenaView()
        {
            var view = new ArenaInfo { left = arenaLeft, limit = ArenaLimit, cost = ArenaCost, rating = rating };
            bool canFight = arenaLeft > 0 && stamina >= ArenaCost;
            for (int i = 0; i < OpponentNames.Length; i++)
            {
                view.opponents.Add(new ArenaOpponent
                {
                    name = OpponentNames[i], level = opponentLevels[i], rating = opponentRatings[i], isBot = true,
                    enabled = canFight, reason = canFight ? "" : arenaLeft < 1 ? "횟수 없음" : "기력 부족",
                });
            }
            var all = new List<ArenaRank> { new ArenaRank { name = "에디터", level = level, rating = rating, isMe = true } };
            for (int i = 0; i < OpponentNames.Length; i++)
                all.Add(new ArenaRank { name = OpponentNames[i], level = opponentLevels[i], rating = opponentRatings[i] });
            all.Add(new ArenaRank { name = "산마을수호자", level = 9, rating = 1240 });
            all.Add(new ArenaRank { name = "새내기", level = 1, rating = 900 });
            all.Add(new ArenaRank { name = "떠돌이", level = 3, rating = 940 });
            all.Sort((a, b) => b.rating.CompareTo(a.rating));
            for (int i = 0; i < all.Count; i++)
            {
                all[i].rank = i + 1;
                if (all[i].isMe) view.myRank = i + 1;
            }
            view.ranking = all.GetRange(0, Mathf.Min(7, all.Count));
            view.history = new List<ArenaHistory>(history);
            // 주간 시즌: 월요일 ~ 일요일
            DateTime today = DateTime.Today;
            DateTime monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7)), sunday = monday.AddDays(6);
            view.season = new SeasonInfo
            {
                start = monday.ToString("yyyy-MM-dd"), end = sunday.ToString("yyyy-MM-dd"),
                daysLeft = (sunday - today).Days + 1,
                label = monday.ToString("M.d") + " ~ " + sunday.ToString("M.d"),
                lastWinner = "산마을수호자 1240점",
            };
            return view;
        }

        private void Battle(GameResponse r)
        {
            stamina -= 10;
            int enemyHp = encounter.maxHp, startHp = hp;
            for (int turn = 1; turn <= 20 && enemyHp > 0 && hp > 0; turn++)
            {
                bool skill = turn % 3 == 0;
                int dmg = Mathf.RoundToInt((skill ? 30 : 20) * UnityEngine.Random.Range(0.8f, 1.2f));
                enemyHp = Mathf.Max(0, enemyHp - dmg);
                r.events.Add(new BattleEvent
                {
                    step = r.events.Count + 1, actor = "player", target = "enemy", type = skill ? "SKILL" : "ATTACK",
                    value = dmg, targetHp = enemyHp, text = (skill ? "필살기 [일섬]!" : "날카로운 일격이 명중했습니다!") + " (-" + dmg + ")",
                });
                if (enemyHp <= 0) break;
                int back = Mathf.RoundToInt((encounter.elite ? 18 : 12) * UnityEngine.Random.Range(0.8f, 1.2f));
                hp = Mathf.Max(0, hp - back);
                r.events.Add(new BattleEvent
                {
                    step = r.events.Count + 1, actor = "enemy", target = "player", type = skill ? "SKILL" : "ATTACK",
                    value = back, targetHp = hp, text = encounter.name + (skill ? "의 강한 일격!" : "의 반격!") + " (-" + back + ")",
                });
            }
            bool win = enemyHp <= 0;
            int reward = encounter.elite ? 2 : 1;
            r.player = new BattlePlayer { name = "에디터", level = level, startHp = startHp, maxHp = maxHp };
            r.enemy = new EncounterInfo
            {
                name = encounter.name, level = encounter.level, startHp = encounter.maxHp, maxHp = encounter.maxHp,
                art = encounter.art, elite = encounter.elite,
            };
            r.summary = new Summary { result = win ? "WIN" : "LOSE", goldDelta = win ? 30 * reward : 0, expDelta = win ? 20 * reward : 0 };
            hp = Mathf.Max(1, hp);
            gold += r.summary.goldDelta;
            exp += r.summary.expDelta;
            if (exp >= level * 50)
            {
                exp -= level * 50; level++; maxHp += 5; atk += 2; statPoints += 3;
                r.levelUp = new LevelUp { level = level, maxHp = 5, atk = 2, statPoints = 3 };
            }
            if (win && ++questProgress == 1)
                r.completedQuests.Add(new CompletedQuest { id = "q_002", title = "일반 전투 1승", rewardGold = 30 });
            r.logId = "a_mock_" + day + "_" + gold;
            scene = win ? "adventure" : "town";
            encounter = null;
        }

        private static void Text(GameResponse r, string text) =>
            r.events.Add(new BattleEvent { step = 1, type = "TEXT", text = text });

        private void FillState(GameResponse r)
        {
            r.scene = scene;
            r.encounter = encounter;
            r.currentQuest = new QuestInfo { id = "q_002", title = "일반 전투 1승", progress = Mathf.Min(questProgress, 1), goal = 1, rewardGold = 30 };
            r.nextState = new PlayerState
            {
                nickname = "에디터", day = day, location = scene == "town" || scene == "arena" || scene == "map" || scene == "shop" ? "산마을" : MapNames[mapIndex], mapId = MapIds[mapIndex],
                level = level, exp = exp, expToNext = level * 50, atk = atk + WeaponValues[weaponTier] + weaponPlus * PlusValue, def = def + ArmorValues[armorTier] + armorPlus * PlusValue,
                statPoints = statPoints, potions = potions,
                weapon = WeaponNames[weaponTier], armor = ArmorNames[armorTier], armored = armorTier > 0,
                hp = hp, maxHp = maxHp, stamina = stamina, maxStamina = 100,
                gold = gold, rating = rating, arenaLeft = arenaLeft,
            };
            string[] ids = scene == "town" ? new[] { "adventure", "shop", "arena", "sleep" }
                : scene == "arena" ? new[] { "town" }
                : scene == "shop" || scene == "map" ? new[] { "town" }
                : scene == "adventure" ? new[] { "explore", "rest", "potion", "town" }
                : new[] { "battle", "flee", "potion" };
            var labels = new Dictionary<string, string>
            {
                { "adventure", "모험" }, { "sleep", "취침" }, { "explore", "탐색" }, { "rest", "휴식" },
                { "potion", "물약 사용" }, { "town", "마을로" }, { "battle", "전투" }, { "flee", "도망가기" },
                { "shop", "장터" }, { "arena", "아레나" },
            };
            r.market = scene == "shop" ? MarketItems() : new List<ShopItem>();
            r.smith = scene == "shop" ? SmithItems() : new List<SmithItem>();
            r.smithTalk = scene == "shop" ? "\"낡은 장비도 잘 두드리면 쓸 만해지는 법이오.\"" : "";
            r.shop = r.market; // 예전 화면용. 모양만 같음
            r.arena = scene == "arena" ? ArenaView() : null;
            r.nextActions = new List<ActionInfo>();
            r.@event = storyEvent;
            if (storyEvent != null)
            {
                bool rich = gold >= AltarGold;
                r.nextActions.Add(new ActionInfo { id = "choice_1", label = "골드를 바친다", hint = "골드 -" + AltarGold + " · 회복", enabled = rich, reason = rich ? "" : "골드 부족" });
                r.nextActions.Add(new ActionInfo { id = "choice_2", label = "피를 바친다", hint = "HP 감소 · 경험", enabled = true });
                r.nextActions.Add(new ActionInfo { id = "choice_3", label = "절만 한다", hint = "아무 일 없음", enabled = true });
                return;
            }
            r.maps = scene == "map" ? MapChoices() : new List<MapChoice>();
            foreach (MapChoice m in r.maps)
                r.nextActions.Add(new ActionInfo { id = "go_" + m.id, label = m.name, hint = m.effect, enabled = m.enabled, reason = m.reason });
            if (scene == "map") labels["town"] = "취소";
            foreach (var id in ids)
            {
                bool enabled = !(id == "potion" && (potions < 1 || hp >= maxHp)) && !(id == "rest" && restUsed)
                               && !((id == "explore" || id == "battle") && stamina < 10);
                string hint = id == "potion" ? "HP +50 · " + potions + "개" : "";
                string reason = "지금은 사용할 수 없음";
                if (id == "town" && scene == "map") hint = "돌아가기";
                if (id == "shop") hint = "상점·대장간";
                if (id == "arena") hint = "남은 " + arenaLeft + "회";
                r.nextActions.Add(new ActionInfo
                {
                    id = id, label = labels[id], hint = hint,
                    enabled = enabled, reason = enabled ? "" : reason,
                });
            }
        }

        /// <summary>서버 maps 배열과 같은 모양: {id,name,effect,enabled,reason}</summary>
        private List<MapChoice> MapChoices()
        {
            var maps = new List<MapChoice>();
            for (int i = 0; i < MapIds.Length; i++)
            {
                bool open = level >= MapNeedLevels[i];
                maps.Add(new MapChoice
                {
                    id = MapIds[i], name = MapNames[i], enabled = open, reason = open ? "" : "Lv." + MapNeedLevels[i] + "부터",
                    effect = "몬스터 Lv." + MapMonsterLevels[i] + " · 승리 " + MapGolds[i] + "G · 강적 " + MapElites[i] + "%",
                });
            }
            return maps;
        }

        /// <summary>구입. 실패하면 이유 문구, 성공하면 null.</summary>
        private string Buy(GameResponse r, string itemId)
        {
            if (scene != "shop") return "장터에서만 살 수 있습니다.";
            ShopItem item = MarketItems().Find(i => i.id == itemId) ?? SmithItems().Find(i => i.id == itemId);
            if (item == null) return "없는 품목입니다.";
            if (!item.enabled) return item.reason;
            gold -= item.price;
            if (item is SmithItem up)
            {
                if (UnityEngine.Random.Range(0, 100) >= up.rate)
                {
                    r.events.Add(new BattleEvent { step = 1, type = "WARN", text = "강화에 실패했습니다. 장비는 무사합니다. (-" + up.price + "G)" });
                    return null;
                }
                if (up.kind == "weapon") weaponPlus++; else armorPlus++;
                Text(r, "강화 성공! (-" + up.price + "G)");
                return null;
            }
            if (item.kind == "potion") potions++;
            else if (item.kind == "weapon") weaponTier = itemId[1] - '0';
            else armorTier = itemId[1] - '0';
            Text(r, item.name + "을(를) 샀습니다. (-" + item.price + "G)");
            return null;
        }

        /// <summary>서버 market 배열과 같은 모양: {id,name,kind,effect,price,equipped,enabled,reason}</summary>
        private List<ShopItem> MarketItems()
        {
            var items = new List<ShopItem>
            {
                Priced(new ShopItem
                {
                    id = "potion", name = "물약", kind = "potion", effect = "HP +50 · 보유 " + potions + "개", price = PotionPrice,
                    reason = potions >= MaxPotions ? "최대 " + MaxPotions + "개" : "",
                }),
            };
            for (int i = 1; i <= 3; i++)
                items.Add(Gear("w" + i, WeaponNames[i], "weapon", "공격 +" + (WeaponValues[i] + weaponPlus * PlusValue), WeaponPrices[i], i, weaponTier));
            for (int i = 1; i <= 3; i++)
                items.Add(Gear("a" + i, ArmorNames[i], "armor", "방어 +" + (ArmorValues[i] + armorPlus * PlusValue), ArmorPrices[i], i, armorTier));
            return items;
        }

        private ShopItem Gear(string id, string name, string kind, string effect, int price, int tier, int wornTier) => Priced(new ShopItem
        {
            id = id, name = name, kind = kind, effect = effect, price = price, equipped = tier == wornTier,
            reason = tier > wornTier ? "" : tier == wornTier ? "착용 중" : "약한 장비",
        });

        /// <summary>서버 smith 배열과 같은 모양: market + {rate,plus,maxPlus}</summary>
        private List<SmithItem> SmithItems() => new List<SmithItem>
        {
            Smith("weapon", "공격 +", WeaponNames[weaponTier], WeaponValues[weaponTier], weaponPlus),
            Smith("armor", "방어 +", ArmorNames[armorTier], ArmorValues[armorTier], armorPlus),
        };

        /// <summary>기본 장비(낡은 검, 누비옷)도 강화할 수 있습니다.</summary>
        private SmithItem Smith(string kind, string stat, string name, int baseValue, int plus)
        {
            var item = new SmithItem { id = "up_" + kind, kind = kind, maxPlus = MaxPlus };
            bool max = plus >= MaxPlus;
            int value = baseValue + plus * PlusValue;
            item.plus = plus;
            item.price = 100 + plus * 80;
            item.rate = max ? 0 : plus < 3 ? 100 : 90 - (plus - 3) * 10; // 임시 값
            item.name = name + " +" + plus + (max ? "" : " → +" + (plus + 1));
            item.effect = stat + value + (max ? " · 강화 끝" : " → " + (value + PlusValue) + " · 성공 " + item.rate + "%");
            item.reason = max ? "최고 단계" : "";
            return Priced(item);
        }

        private T Priced<T>(T item) where T : ShopItem
        {
            if (item.reason == "" && gold < item.price) item.reason = "골드 부족";
            item.enabled = item.reason == "";
            return item;
        }

        private static string Fail(string code, string message) =>
            "{\"ok\":false,\"error\":{\"code\":" + Q(code) + ",\"message\":" + Q(message) + "}}";
    }
}
