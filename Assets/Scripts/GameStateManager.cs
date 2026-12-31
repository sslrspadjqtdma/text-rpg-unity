using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 흐름: 버튼 → WebBridge.RequestAction → (React → Apps Script) → OnServerResponse
///       → 파싱 → SimulationPlayer로 events 재생 → 끝나면 nextState·nextActions를 화면에 반영.
/// 요청을 보내면 응답(과 재생)이 끝날 때까지 버튼 전체를 잠급니다.
/// 실패 응답 {ok:false,error:{code,message}} 이 오면 문구를 로그에 보이고 잠금을 풉니다.
/// </summary>
public class GameStateManager : MonoBehaviour
{
    private enum Phase { Idle, Waiting, Playing }

    [Serializable]
    public class StatRow
    {
        public TMP_Text label;
        public TMP_Text count;
        public Button minus;
        public Button plus;
    }

    [SerializeField] private SceneView sceneView;
    [SerializeField] private SimulationPlayer simulation;

    [Header("상태창")]
    [SerializeField] private TMP_Text nameLevelText;
    [SerializeField] private TMP_Text dateText;
    [SerializeField] private TMP_Text goldText;
    [SerializeField] private TMP_Text potionText;
    [SerializeField] private Image hpFill;            // Image Type = Filled
    [SerializeField] private TMP_Text hpText;
    [SerializeField] private Image staminaFill;
    [SerializeField] private TMP_Text staminaText;
    [SerializeField] private Image expFill;
    [SerializeField] private TMP_Text expText;
    [SerializeField] private Button statPointsButton;  // statPoints > 0 일 때만 보임
    [SerializeField] private TMP_Text statPointsText;

    [Header("퀘스트")]
    [SerializeField] private GameObject questRoot;
    [SerializeField] private TMP_Text questText;

    [Header("행동 버튼")]
    [SerializeField] private Transform actionContainer;   // Horizontal Layout Group
    [SerializeField] private Button actionButtonTemplate; // 꺼 둔 버튼. 자식 TMP_Text 2개: 라벨, 힌트

    [Header("목록 패널 (장터·아레나·지역 공용, 카드 자리)")]
    [SerializeField] private GameObject shopRoot;
    [SerializeField] private Transform shopContainer;      // Vertical Layout Group
    [SerializeField] private GameObject shopRowTemplate;   // 꺼 둔 줄. 자식: Name, Effect(TMP), Buy(Button + TMP)
    [SerializeField] private TMP_Text arenaSeason;         // 아레나 맨 위: 시즌 기간·남은 날
    [SerializeField] private TMP_Text arenaHeader;         // 아레나에서만: 레이팅·순위·남은 도전
    [SerializeField] private TMP_Text arenaLastWinner;     // 랭킹 탭 맨 아래: 지난주 1위 (없으면 숨김)
    [SerializeField] private Button[] arenaTabs = new Button[3]; // 상대, 랭킹, 전적

    [Header("지역 고르기 (scene \"map\", 목록 패널 안의 스크롤, MAP_GUIDE)")]
    [SerializeField] private ScrollRect mapScroll;
    [SerializeField] private GameObject mapRowTemplate;    // 꺼 둔 줄. 자식: Art(Image), Name, Info, Reward(TMP), Go(Button + TMP)

    [Header("장터 (scene \"shop\", 목록 패널 안, MARKET_GUIDE)")]
    [SerializeField] private Button[] marketTabs = new Button[2]; // 상점, 대장간
    [SerializeField] private ScrollRect marketScroll;      // 상점 탭
    [SerializeField] private GameObject marketRowTemplate; // 꺼 둔 줄. 자식: Name, Effect(TMP), Buy(Button + TMP)
    [SerializeField] private RectTransform smithRoot;      // 대장간 탭
    [SerializeField] private GameObject smithSlotTemplate; // 꺼 둔 칸. 자식: Name, Effect(TMP), Steps(칸마다 Fill), Up(Button + TMP 2개), Flash(Image)

    [Header("AI 전투 리포트 (제목판 오른쪽 badge)")]
    [SerializeField] private Button reportButton;

    [Header("내 정보 창 (내 카드를 누르면, 마을·모험에서만)")]
    [SerializeField] private Button playerCardButton;
    [SerializeField] private GameObject infoPopup;
    [SerializeField] private TMP_Text infoTitle;
    [SerializeField] private TMP_Text[] infoLines = new TMP_Text[5]; // 무기, 갑옷, 공격·방어, 최대 HP, 물약
    [SerializeField] private Button infoCloseButton;

    [Header("능력치 팝업")]
    [SerializeField] private GameObject statPopup;
    [SerializeField] private TMP_Text statLeftText;
    [SerializeField] private StatRow[] statRows = new StatRow[3]; // 공격력, 방어력, 최대 HP
    [SerializeField] private Button statConfirmButton;
    [SerializeField] private Button statCancelButton;

    [Header("사건 창 (event가 있을 때, EVENT_GUIDE)")]
    [SerializeField] private GameObject eventPopup;
    [SerializeField] private Image eventDim;
    [SerializeField] private CanvasGroup eventPaper;
    [SerializeField] private TMP_Text eventDay;
    [SerializeField] private TMP_Text eventPlace;
    [SerializeField] private Image eventArt;
    [SerializeField] private TMP_Text eventTitle;
    [SerializeField] private TMP_Text eventStory;
    [SerializeField] private TMP_Text eventAsk;
    [SerializeField] private Button[] eventButtons = new Button[3]; // choice_1~3

    private const float EventDimAlpha = 0.72f, EventDimTime = 0.15f, EventPaperTime = 0.25f, EventPaperScale = 0.92f;
    private static readonly string[] StatKeys = { "atk", "def", "maxHp" };
    private static readonly string[] StatNames = { "공격력", "방어력", "최대 HP" };
    private static readonly int[] StatPerPoint = { 2, 2, 10 };
    private const float ButtonPadX = 20f, ButtonPadY = 14f; // 버튼 글자 영역 안쪽 여백 (RpgSceneBuilder와 같은 값)
    private static readonly Color TextColor = Hex("#F0E6D0");
    private static readonly Color DimTextColor = Hex("#8C877C");

    private readonly List<Button> actionButtons = new List<Button>();
    private readonly List<bool> actionEnabled = new List<bool>();
    private readonly List<GameObject> shopRows = new List<GameObject>();
    private readonly List<Button> shopButtons = new List<Button>();
    private readonly List<bool> shopEnabled = new List<bool>();
    private static readonly Color GoldColor = Hex("#FFD76A");
    private readonly int[] statPoints = new int[3];
    private readonly bool[] eventEnabled = new bool[3];
    private Coroutine eventRoutine;
    private GameResponse current;
    private Phase phase = Phase.Idle;
    private bool battleShown;  // 전투가 끝난 화면을 다음 행동 전까지 남겨 둠
    private string lastLogId;
    private int arenaTab; // 0 상대, 1 랭킹, 2 전적
    private int marketTab; // 0 상점, 1 대장간
    private bool smithTalked; // 이번에 장터에 들어온 뒤 대장장이 말을 로그에 썼는지
    private string smithPending; // 응답을 기다리는 강화 itemId

    private void Start()
    {
        WebBridge.Instance.ResponseReceived += OnResponse;
        if (reportButton != null)
        {
            reportButton.onClick.AddListener(RequestReport);
            reportButton.gameObject.SetActive(false);
        }
        if (statPointsButton != null)
        {
            statPointsButton.onClick.AddListener(OpenStatPopup);
            statPointsButton.gameObject.SetActive(false);
        }
        SetupStatPopup();
        if (playerCardButton != null) playerCardButton.onClick.AddListener(OpenInfoPopup);
        if (infoCloseButton != null) infoCloseButton.onClick.AddListener(() => infoPopup.SetActive(false));
        if (infoPopup != null) infoPopup.SetActive(false);
        SetupEventPopup();
        if (questRoot != null) questRoot.SetActive(false);
        if (actionButtonTemplate != null) actionButtonTemplate.gameObject.SetActive(false);
        if (shopRowTemplate != null) shopRowTemplate.SetActive(false);
        if (mapRowTemplate != null) mapRowTemplate.SetActive(false);
        SetScreen(false, false, null);
        for (int i = 0; i < arenaTabs.Length; i++)
        {
            int index = i;
            if (arenaTabs[i] != null) arenaTabs[i].onClick.AddListener(() => SelectArenaTab(index));
        }
        for (int i = 0; i < marketTabs.Length; i++)
        {
            int index = i;
            if (marketTabs[i] != null) marketTabs[i].onClick.AddListener(() => SelectMarketTab(index));
        }
        Sync(); // React가 토큰을 붙여 login을 보내 줍니다.
    }

    private void OnDestroy()
    {
        if (WebBridge.Instance != null) WebBridge.Instance.ResponseReceived -= OnResponse;
    }

    /* ---------- 보내기 ---------- */

    /// <summary>행동 버튼이 부릅니다.</summary>
    public void Act(string actionId)
    {
        if (phase != Phase.Idle) return;
        ClearBattleView();
        if (!Send("{\"action\":\"" + actionId + "\"}")) return;
        if (actionId == "explore") sceneView.SetPlayerPose("walk"); // 탐색 요청 중 walk
    }

    private void Sync() => Send("{\"action\":\"login\"}");

    /// <summary>장터의 구입·강화 버튼이 부릅니다.</summary>
    private bool Buy(string itemId)
    {
        if (phase != Phase.Idle) return false;
        return Send("{\"action\":\"buy\",\"itemId\":\"" + itemId.Replace("\\", "").Replace("\"", "") + "\"}");
    }

    private void RequestReport()
    {
        if (phase != Phase.Idle || string.IsNullOrEmpty(lastLogId)) return;
        if (Send("{\"action\":\"ai_report\",\"type\":\"battle\",\"id\":\"" + lastLogId.Replace("\"", "") + "\"}"))
        {
            simulation.AddLog("AI가 전투를 돌아보는 중…", "ai");
            lastLogId = null;
            reportButton.gameObject.SetActive(false);
        }
    }

    private bool Send(string json)
    {
        // 먼저 잠급니다. 응답이 RequestAction 안에서 바로 돌아와 잠금을 풀 수도 있기 때문입니다.
        Phase before = phase;
        SetPhase(Phase.Waiting);
        if (WebBridge.Instance.RequestAction(json)) return true;
        SetPhase(before);
        return false;
    }

    /* ---------- 받기 ---------- */

    private void OnResponse(string json)
    {
        string upgradeId = smithPending;
        smithPending = null;
        GameResponse r = null;
        try
        {
            r = JsonUtility.FromJson<GameResponse>(json)?.FillDefaults();
        }
        catch (Exception e)
        {
            Debug.LogError("[GameStateManager] JSON 파싱 실패: " + e.Message + "\n" + json);
        }

        if (r == null || !r.ok)
        {
            string message = r?.error != null && !string.IsNullOrEmpty(r.error.message) ? r.error.message : "응답을 읽지 못했습니다.";
            simulation.AddLog(message, "error");
            sceneView.SetPlayerPose("idle"); // 탐색 중 walk였다면 되돌림
            if (current == null) BuildRetry();
            SetPhase(Phase.Idle);
            return;
        }

        // ai_report 응답은 {action:"ai_report", text}만 온다: 로그에 추가하고 나머지 화면은 유지
        if (r.action == "ai_report")
        {
            simulation.AddLog(string.IsNullOrEmpty(r.text) ? "리포트가 비어 있습니다." : r.text, "ai");
            SetPhase(Phase.Idle);
            return;
        }

        if (!r.HasState)
        {
            Debug.LogWarning("[GameStateManager] 상태가 없는 응답: " + json);
            sceneView.SetPlayerPose("idle");
            SetPhase(Phase.Idle);
            return;
        }

        CloseEvent();
        if (current == null) simulation.AddLog(r.nextState.location + "에 있습니다.");

        if (r.HasEvents)
        {
            SetPhase(Phase.Playing);
            if (r.HasEnemy) SetScreen(false, false, null); // battle·pvp_battle: 재생 전에 목록을 숨기고 카드를 켬
            FlashSmith(upgradeId, current, r);
            simulation.Play(r, () => ApplyState(r));
        }
        else
        {
            GameResponse before = current;
            ApplyState(r);
            FlashSmith(upgradeId, before, r); // 다시 그린 칸을 밝힘
        }
    }

    /// <summary>재생이 끝난 뒤 서버가 보낸 최종 상태로 화면을 맞춥니다.</summary>
    private void ApplyState(GameResponse r)
    {
        if (r.scene == "arena" && current?.scene != "arena") arenaTab = 0; // 들어올 때는 "상대" 탭
        bool enterMarket = r.scene == "shop" && current?.scene != "shop";
        if (enterMarket) { marketTab = 0; smithTalked = false; } // 들어올 때는 "상점" 탭
        bool enterMap = r.scene == "map" && current?.scene != "map";
        current = r;
        PlayerState s = r.nextState;

        sceneView.ShowPlayer(s);
        sceneView.SetArmored(s.armored);
        if (r.HasEnemy)
        {
            // 방금 끝난 전투(승리 포즈, 처치 표시)는 다음 행동 전까지 그대로 둡니다.
            battleShown = true;
            lastLogId = r.logId;
        }
        else
        {
            ShowSceneView(r);
        }
        if (reportButton != null) reportButton.gameObject.SetActive(battleShown && !string.IsNullOrEmpty(lastLogId));

        SetText(nameLevelText, s.nickname + " <size=75%>Lv." + s.level + "</size>");
        SetText(dateText, s.day + "일차 · " + s.location);
        SetText(goldText, s.gold + "G");
        SetText(potionText, "물약 " + s.potions);
        SetBar(hpFill, hpText, s.hp, s.maxHp);
        SetBar(staminaFill, staminaText, s.stamina, s.maxStamina);
        SetBar(expFill, expText, s.exp, s.expToNext);
        if (statPointsButton != null) statPointsButton.gameObject.SetActive(s.statPoints > 0);
        SetText(statPointsText, "능력치 +" + s.statPoints);

        if (questRoot != null) questRoot.SetActive(r.HasQuest);
        if (r.HasQuest)
        {
            QuestInfo q = r.currentQuest;
            SetText(questText, "퀘스트: " + q.title + " (" + q.progress + "/" + q.goal + ") · +" + q.rewardGold + "G");
        }

        // 지역은 목록에서 고르므로 아래 줄에는 go_*를 빼고 취소(town)만
        bool mapList = r.HasMaps && mapScroll != null;
        BuildActions(mapList ? r.nextActions.FindAll(a => !a.id.StartsWith("go_", StringComparison.Ordinal)) : r.nextActions);
        bool eventOpen = OpenEvent(r);
        if (actionContainer != null) actionContainer.gameObject.SetActive(!eventOpen);
        BuildList(r);
        if (enterMap) ScrollToHighestMap(r.maps);
        if (enterMarket && marketScroll != null)
        {
            marketScroll.StopMovement();
            marketScroll.content.anchoredPosition = Vector2.zero;
        }
        SetPhase(Phase.Idle);
    }

    /// <summary>
    /// 카드·목록 패널·아레나 머리글/탭·장터 탭의 표시를 정하는 유일한 곳. list면 패널만(arena면 머리글·탭 포함), 아니면 카드만.
    /// 부르는 곳: Start, ShowSceneView(장면 반영), 전투 재생 직전. 전투 뒤 결과 카드는 다음 행동 전까지 그대로 둠.
    /// </summary>
    private void SetScreen(bool list, bool arena, EncounterInfo enemy, bool map = false, bool market = false)
    {
        if (shopRoot != null) shopRoot.SetActive(list);
        if (mapScroll != null) mapScroll.gameObject.SetActive(list && map);
        if (arenaHeader != null) arenaHeader.gameObject.SetActive(list && arena);
        if (arenaSeason != null) arenaSeason.gameObject.SetActive(list && arena);
        if (arenaLastWinner != null) arenaLastWinner.gameObject.SetActive(false); // 아레나 랭킹 탭에서만 BuildArena가 켬
        foreach (Button tab in arenaTabs)
        {
            if (tab == null) continue;
            tab.gameObject.SetActive(list && arena);
            tab.interactable = true; // 탭은 서버 요청이 없으므로 잠그지 않음
        }
        foreach (Button tab in marketTabs)
        {
            if (tab == null) continue;
            tab.gameObject.SetActive(list && market);
            tab.interactable = true;
        }
        ShowMarketTab(list && market);
        sceneView.SetCardsVisible(!list);
        sceneView.ShowEnemy(list ? null : enemy);
    }

    /// <summary>scene에 맞는 제목판·카드. 적이 없으면 내 카드만 가운데.</summary>
    private void ShowSceneView(GameResponse r)
    {
        bool encounter = r.scene == "encounter" && r.HasEncounter;
        bool list = r.scene == "shop" || r.scene == "arena" || r.scene == "map";
        SetScreen(list, r.scene == "arena", encounter ? r.encounter : null, r.scene == "map", r.scene == "shop");
        sceneView.SetPlayerPose("idle");
        bool choice = r.nextActions.Exists(a => a.id == "choice_1");
        sceneView.SetTitle(choice ? "선택의 순간" : r.scene == "town" ? "마을" : r.scene == "shop" ? "장터" : r.scene == "arena" ? "아레나" : r.scene == "map" ? "어디로 떠날까" : encounter ? "몬스터 발견" : "모험");
        // 모험·몬스터 발견은 지역 배경, 그 밖(마을·상점)은 bg_player. 전투 중에는 이 함수가 불리지 않아 지역 배경 유지
        bool field = r.scene == "adventure" || r.scene == "encounter";
        sceneView.SetPlayerBackground(field ? r.nextState.mapId : null, false);
    }

    private void ClearBattleView()
    {
        if (!battleShown) return;
        battleShown = false;
        lastLogId = null;
        if (reportButton != null) reportButton.gameObject.SetActive(false);
        if (current != null) ShowSceneView(current);
    }

    /* ---------- 행동 버튼 ---------- */

    private void BuildActions(List<ActionInfo> actions)
    {
        ClearActions();
        if (actions == null) return;
        foreach (ActionInfo a in actions)
        {
            string id = a.id;
            AddActionButton(a.label, a.enabled ? a.hint : a.reason, a.enabled ? ButtonSprite(id) : "btn_gray", a.enabled, () => Act(id));
        }
    }

    /// <summary>처음 불러오기에 실패해 nextActions가 없을 때 쓰는 버튼.</summary>
    private void BuildRetry()
    {
        ClearActions();
        AddActionButton("다시 시도", "상태 불러오기", "btn_green", true, Sync);
    }

    private void ClearActions()
    {
        foreach (Button b in actionButtons) Destroy(b.gameObject);
        actionButtons.Clear();
        actionEnabled.Clear();
    }

    private void AddActionButton(string label, string hint, string sprite, bool enabled, Action onClick)
    {
        if (actionContainer == null || actionButtonTemplate == null) return;
        Button button = Instantiate(actionButtonTemplate, actionContainer);
        button.gameObject.SetActive(true);
        button.name = "Action_" + label;
        TMP_Text[] texts = FillButton(button, label, hint, sprite, enabled);
        bool hasHint = !string.IsNullOrEmpty(hint);
        if (texts.Length > 0 && !hasHint)
        {
            // hint/reason이 없으면 label을 버튼 세로 가운데로
            RectTransform rt = texts[0].rectTransform;
            rt.offsetMin = new Vector2(ButtonPadX, ButtonPadY);
            rt.offsetMax = new Vector2(-ButtonPadX, -ButtonPadY);
        }
        button.onClick.AddListener(() => onClick());
        actionButtons.Add(button);
        actionEnabled.Add(enabled);
    }

    /// <summary>버튼 그림과 글자(라벨, 힌트)를 채웁니다. 행동 버튼과 사건 창 선택지가 함께 씁니다.</summary>
    private static TMP_Text[] FillButton(Button button, string label, string hint, string sprite, bool enabled)
    {
        Sprite bg = Resources.Load<Sprite>("UI/" + sprite);
        if (bg != null && button.image != null) button.image.sprite = bg;

        TMP_Text[] texts = button.GetComponentsInChildren<TMP_Text>(true);
        Color color = enabled ? TextColor : DimTextColor;
        if (texts.Length > 0) { texts[0].text = label; texts[0].color = color; }
        if (texts.Length > 1) { texts[1].text = hint ?? ""; texts[1].color = color; texts[1].gameObject.SetActive(!string.IsNullOrEmpty(hint)); }
        return texts;
    }

    /* ---------- 사건 창 ---------- */

    private void SetupEventPopup()
    {
        if (eventPopup == null) return;
        eventPopup.SetActive(false);
        for (int i = 0; i < eventButtons.Length; i++)
        {
            string id = "choice_" + (i + 1);
            if (eventButtons[i] != null) eventButtons[i].onClick.AddListener(() => Act(id));
        }
    }

    /// <summary>사건과 선택지가 있으면 창을 엽니다. 열지 않았으면 false: 아래 행동 버튼 줄을 그대로 씁니다.</summary>
    private bool OpenEvent(GameResponse r)
    {
        CloseEvent();
        if (eventPopup == null || !r.HasStoryEvent) return false;

        bool anyChoice = false;
        for (int i = 0; i < eventButtons.Length; i++)
        {
            string id = "choice_" + (i + 1);
            ActionInfo a = r.nextActions.Find(x => x.id == id);
            eventEnabled[i] = a != null && a.enabled;
            if (eventButtons[i] == null) continue;
            eventButtons[i].gameObject.SetActive(a != null);
            if (a == null) continue;
            anyChoice = true;
            FillButton(eventButtons[i], a.label, a.enabled ? a.hint : a.reason, a.enabled ? ButtonSprite(id) : "btn_gray", a.enabled);
        }
        if (!anyChoice) return false; // 고를 것이 없으면 창에 갇히므로 열지 않음

        StoryEvent e = r.@event;
        SetText(eventDay, r.nextState.day + "일차");
        SetText(eventPlace, r.nextState.location);
        SetText(eventTitle, e.title);
        // TMP 설정이 한글을 글자 단위로 줄바꿈하므로, 낱말을 묶어 띄어쓰기에서만 줄을 바꿈
        SetText(eventStory, Regex.Replace(e.story, @"\S+", "<nobr>$0</nobr>"));
        SetText(eventAsk, e.ask);
        if (eventAsk != null) eventAsk.gameObject.SetActive(!string.IsNullOrEmpty(e.ask));
        if (eventArt != null)
        {
            Sprite art = Resources.Load<Sprite>("Art/event_" + e.id);
            if (art == null) art = Resources.Load<Sprite>("Art/stage_" + r.nextState.mapId);
            eventArt.sprite = art;
            eventArt.enabled = art != null;
        }

        eventPopup.SetActive(true);
        eventRoutine = StartCoroutine(EventOpenRoutine());
        return true;
    }

    private void CloseEvent()
    {
        if (eventRoutine != null) StopCoroutine(eventRoutine);
        eventRoutine = null;
        if (eventPopup != null) eventPopup.SetActive(false);
    }

    private IEnumerator EventOpenRoutine()
    {
        for (float t = 0f; ; t += Time.unscaledDeltaTime)
        {
            if (eventDim != null) eventDim.color = new Color(0f, 0f, 0f, EventDimAlpha * Mathf.Clamp01(t / EventDimTime));
            if (eventPaper != null)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / EventPaperTime);
                eventPaper.alpha = k;
                eventPaper.transform.localScale = Vector3.one * Mathf.Lerp(EventPaperScale, 1f, k);
            }
            if (t >= EventPaperTime) break;
            yield return null;
        }
        eventRoutine = null;
    }

    /* ---------- 목록 패널 (카드 자리) ---------- */

    private const float ListPadX = 16f, ListButtonW = 210f;
    // 아레나: 시즌(y28) · 머리글(y66) · 탭(y114) 아래 60 x 7, 그 아래 지난주 1위(y604)
    private static readonly Vector2 ArenaRowsPos = new Vector2(44f, -178f), ArenaRowsSize = new Vector2(912f, 420f);
    private static readonly string[] ArenaTabNames = { "상대", "랭킹", "전적" };

    private void ClearList()
    {
        foreach (GameObject row in shopRows) Destroy(row);
        shopRows.Clear();
        shopButtons.Clear();
        shopEnabled.Clear();
    }

    /// <summary>
    /// 줄 하나: 이름(위) + 설명(아래, 없으면 이름만 세로 가운데) + 오른쪽 버튼(없으면 숨기고 글자 칸을 넓힘).
    /// buttonLabel이 null이면 버튼 없음.
    /// </summary>
    private void AddListRow(float height, string name, Color nameColor, string effect, string buttonLabel, string buttonSprite, bool enabled, Action onClick, float buttonW = ListButtonW)
    {
        GameObject row = Instantiate(shopRowTemplate, shopContainer);
        row.SetActive(true);
        var rt = (RectTransform)row.transform;
        rt.sizeDelta = new Vector2(rt.sizeDelta.x, height);

        bool twoLines = !string.IsNullOrEmpty(effect);
        bool hasButton = buttonLabel != null;
        float right = hasButton ? buttonW + ListPadX * 2 : ListPadX;

        var nameText = row.transform.Find("Name")?.GetComponent<TMP_Text>();
        if (nameText != null)
        {
            Place(nameText.rectTransform, new Vector2(0f, twoLines ? 0.5f : 0f), Vector2.one, new Vector2(ListPadX, twoLines ? 0f : 4f), new Vector2(-right, -4f));
            nameText.text = name;
            nameText.color = nameColor;
        }
        var effectText = row.transform.Find("Effect")?.GetComponent<TMP_Text>();
        if (effectText != null)
        {
            effectText.gameObject.SetActive(twoLines);
            Place(effectText.rectTransform, Vector2.zero, new Vector2(1f, 0.5f), new Vector2(ListPadX, 4f), new Vector2(-right, 0f));
            effectText.text = effect ?? "";
        }
        var button = row.transform.Find("Buy")?.GetComponent<Button>();
        if (button != null)
        {
            button.gameObject.SetActive(hasButton);
            if (hasButton)
            {
                Place((RectTransform)button.transform, new Vector2(1f, 0f), Vector2.one, new Vector2(-buttonW, 8f), new Vector2(0f, -8f));
                Sprite bg = Resources.Load<Sprite>("UI/" + (enabled ? buttonSprite : "btn_gray"));
                if (bg != null && button.image != null) button.image.sprite = bg;
                TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
                if (label != null)
                {
                    label.text = buttonLabel;
                    label.color = enabled ? TextColor : DimTextColor;
                }
                button.onClick.AddListener(() => onClick?.Invoke());
                shopButtons.Add(button);
                shopEnabled.Add(enabled);
            }
        }
        shopRows.Add(row);
    }

    private static void Place(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
    }

    private void BuildList(GameResponse r)
    {
        ClearList();
        if (r.scene == "shop")
        {
            BuildMarket(r);
        }
        else if (r.scene == "arena")
        {
            if (shopContainer == null || shopRowTemplate == null) return;
            if (shopContainer is RectTransform rows)
            {
                rows.anchoredPosition = ArenaRowsPos;
                rows.sizeDelta = ArenaRowsSize;
            }
            BuildArena(r.arena);
        }
        else if (r.scene == "map")
        {
            BuildMaps(r.maps);
        }
    }

    /* ---------- 장터 ---------- */

    private const float MarketRowH = 120f, SmithSlotH = 232f, SmithSlotGap = 14f, SmithTop = 5f;
    private const float SmithFlashTime = 0.2f, SmithFlashAlpha = 0.55f;
    private static readonly string[] MarketTabNames = { "상점", "대장간" };
    private static readonly Color StepOnColor = Hex("#D6AA5C"), StepOffColor = Hex("#28364E");
    private static readonly Color FlashFailColor = Hex("#E0483A");

    /// <summary>탭에 맞는 목록만 켭니다.</summary>
    private void ShowMarketTab(bool market)
    {
        if (marketScroll != null) marketScroll.gameObject.SetActive(market && marketTab == 0);
        if (smithRoot != null) smithRoot.gameObject.SetActive(market && marketTab == 1);
    }

    private void BuildMarket(GameResponse r)
    {
        for (int i = 0; i < marketTabs.Length; i++)
        {
            if (marketTabs[i] == null) continue;
            bool selected = i == marketTab;
            TMP_Text[] texts = FillButton(marketTabs[i], MarketTabNames[i], null, selected ? "btn_blue" : "btn_gray", selected);
            if (selected && texts.Length > 0) texts[0].color = GoldColor;
        }
        if (marketTab == 0) BuildMarketRows(r.market.Count > 0 ? r.market : r.shop); // 예전 서버는 shop만 보냄
        else BuildSmith(r.smith);
        SetPhase(phase); // 새로 만든 구입·강화 버튼에도 잠금 상태 반영
    }

    private void BuildMarketRows(List<ShopItem> items)
    {
        if (marketScroll == null || marketRowTemplate == null) return;
        RectTransform content = marketScroll.content;
        content.sizeDelta = new Vector2(content.sizeDelta.x, items.Count * MarketRowH);
        for (int i = 0; i < items.Count; i++)
        {
            ShopItem item = items[i];
            string id = item.id;
            Color color = item.enabled ? TextColor : DimTextColor;
            GameObject row = AddSlot(marketRowTemplate, content, "Market_" + id, -i * MarketRowH);
            SetRowText(row, "Name", item.name, color);
            SetRowText(row, "Effect", item.effect, color);

            var button = row.transform.Find("Buy")?.GetComponent<Button>();
            if (button == null) continue;
            TMP_Text[] texts = FillButton(button, item.enabled ? item.price + "G" : item.reason, null, item.enabled ? "btn_gold" : "btn_gray", item.enabled);
            if (texts.Length > 0) texts[0].fontSizeMax = item.enabled ? 34f : 28f;
            AddShopButton(button, item.enabled, () => Buy(id));
        }
    }

    private void BuildSmith(List<SmithItem> items)
    {
        if (smithRoot == null || smithSlotTemplate == null) return;
        for (int i = 0; i < items.Count; i++)
        {
            SmithItem item = items[i];
            string id = item.id;
            GameObject slot = AddSlot(smithSlotTemplate, smithRoot, "Smith_" + id, -SmithTop - i * (SmithSlotH + SmithSlotGap));

            // "공격 +15 → 17 · 성공 90%" → 뒷부분만 금색
            string[] parts = item.effect.Split(new[] { " · " }, 2, StringSplitOptions.None);
            string effect = parts.Length > 1 ? parts[0] + "<space=36><color=#FFD76A>" + parts[1] + "</color>" : item.effect;
            SetRowText(slot, "Name", item.name, TextColor);
            SetRowText(slot, "Effect", effect, TextColor);

            Transform steps = slot.transform.Find("Steps");
            for (int s = 0; steps != null && s < steps.childCount; s++)
            {
                Transform step = steps.GetChild(s);
                step.gameObject.SetActive(s < item.maxPlus);
                var fill = step.Find("Fill")?.GetComponent<Image>();
                if (fill != null) fill.color = s < item.plus ? StepOnColor : StepOffColor;
            }

            var button = slot.transform.Find("Up")?.GetComponent<Button>();
            if (button == null) continue;
            TMP_Text[] texts = FillButton(button, item.enabled ? "강화" : item.reason, item.enabled ? item.price + "G" : null, item.enabled ? "btn_red" : "btn_gray", item.enabled);
            if (!item.enabled && texts.Length > 0)
            {
                // 이유 한 줄만: 버튼 세로 가운데로
                texts[0].fontSizeMax = 28f;
                texts[0].rectTransform.offsetMin = new Vector2(12f, 8f);
                texts[0].rectTransform.offsetMax = new Vector2(-12f, -8f);
            }
            AddShopButton(button, item.enabled, () => Upgrade(id));
        }
    }

    private GameObject AddSlot(GameObject template, RectTransform parent, string name, float y)
    {
        GameObject slot = Instantiate(template, parent);
        slot.name = name;
        slot.SetActive(true);
        ((RectTransform)slot.transform).anchoredPosition = new Vector2(0f, y);
        shopRows.Add(slot);
        return slot;
    }

    private void AddShopButton(Button button, bool enabled, Action onClick)
    {
        button.onClick.AddListener(() => onClick());
        shopButtons.Add(button);
        shopEnabled.Add(enabled);
    }

    /// <summary>탭 전환은 서버 요청 없이 이미 받은 목록으로 다시 그립니다. 요청 중에도 됩니다.</summary>
    private void SelectMarketTab(int index)
    {
        if (current == null || current.scene != "shop" || index == marketTab) return;
        marketTab = index;
        if (index == 1 && !smithTalked) // 대장간 탭을 처음 열 때 한 번만, 이미 받은 값으로
        {
            smithTalked = true;
            if (!string.IsNullOrEmpty(current.smithTalk)) simulation.AddLog(current.smithTalk);
        }
        ShowMarketTab(true);
        ClearList();
        BuildMarket(current);
    }

    private void Upgrade(string itemId)
    {
        if (phase != Phase.Idle) return;
        smithPending = itemId; // 응답이 Send 안에서 바로 올 수 있어 먼저 기억
        if (!Buy(itemId)) smithPending = null;
    }

    /// <summary>강화한 칸을 잠깐 밝힙니다. plus가 늘었으면 금색, 아니면 붉은색. 그 칸이 안 보이면 건너뜀.</summary>
    private void FlashSmith(string itemId, GameResponse before, GameResponse after)
    {
        if (itemId == null || before == null) return;
        SmithItem was = before.smith.Find(i => i.id == itemId), now = after.smith.Find(i => i.id == itemId);
        if (was == null || now == null) return;
        GameObject slot = shopRows.Find(row => row.name == "Smith_" + itemId);
        var flash = slot != null ? slot.transform.Find("Flash")?.GetComponent<Image>() : null;
        if (flash != null) StartCoroutine(FlashRoutine(flash, now.plus > was.plus ? GoldColor : FlashFailColor));
    }

    private static IEnumerator FlashRoutine(Image flash, Color color)
    {
        for (float t = 0f; t < SmithFlashTime; t += Time.unscaledDeltaTime)
        {
            if (flash == null) yield break; // 탭을 바꿔 칸이 사라짐
            color.a = SmithFlashAlpha * (1f - t / SmithFlashTime);
            flash.color = color;
            yield return null;
        }
        if (flash != null) flash.color = Color.clear;
    }

    /* ---------- 지역 고르기 ---------- */

    private const float MapRowH = 160f;
    private static readonly Color LockedArtColor = new Color(0.45f, 0.47f, 0.53f);

    private void BuildMaps(List<MapChoice> maps)
    {
        if (mapScroll == null || mapRowTemplate == null) return;
        RectTransform content = mapScroll.content;
        content.sizeDelta = new Vector2(content.sizeDelta.x, maps.Count * MapRowH);
        for (int i = 0; i < maps.Count; i++)
        {
            MapChoice m = maps[i];
            GameObject row = Instantiate(mapRowTemplate, content);
            row.name = "Map_" + m.id;
            row.SetActive(true);
            ((RectTransform)row.transform).anchoredPosition = new Vector2(0f, -i * MapRowH);
            shopRows.Add(row);

            var art = row.transform.Find("Art")?.GetComponent<Image>();
            if (art != null)
            {
                art.sprite = Resources.Load<Sprite>("Art/stage_" + m.id);
                art.enabled = art.sprite != null;
                art.color = m.enabled ? Color.white : LockedArtColor;
            }

            // "몬스터 Lv.12 · 승리 60G · 강적 30%" → 둘째 줄 "몬스터 Lv.12 · 강적 30%", 셋째 줄 "승리 60G"
            var parts = new List<string>(m.effect.Split(new[] { " · " }, StringSplitOptions.None));
            string reward = "";
            if (parts.Count > 1)
            {
                reward = parts[1];
                parts.RemoveAt(1);
            }
            SetRowText(row, "Name", m.name, m.enabled ? TextColor : DimTextColor);
            SetRowText(row, "Info", string.Join(" · ", parts), m.enabled ? TextColor : DimTextColor);
            SetRowText(row, "Reward", reward, m.enabled ? GoldColor : DimTextColor);

            var button = row.transform.Find("Go")?.GetComponent<Button>();
            if (button == null) continue;
            TMP_Text[] texts = FillButton(button, m.enabled ? "출발" : m.reason, null, m.enabled ? "btn_green" : "btn_gray", m.enabled);
            if (texts.Length > 0) texts[0].fontSizeMax = m.enabled ? 40f : 32f;
            string id = "go_" + m.id;
            button.onClick.AddListener(() => Act(id));
            shopButtons.Add(button); // 요청 중 잠금은 상점 버튼과 함께
            shopEnabled.Add(m.enabled);
        }
    }

    private static void SetRowText(GameObject row, string child, string value, Color color)
    {
        var text = row.transform.Find(child)?.GetComponent<TMP_Text>();
        if (text == null) return;
        text.text = value;
        text.color = color;
    }

    /// <summary>갈 수 있는 지역 중 가장 높은(마지막) 줄이 다 보일 만큼만 내립니다.</summary>
    private void ScrollToHighestMap(List<MapChoice> maps)
    {
        if (mapScroll == null) return;
        int last = maps.FindLastIndex(m => m.enabled);
        float viewH = mapScroll.viewport.rect.height;
        float max = Mathf.Max(0f, maps.Count * MapRowH - viewH);
        mapScroll.StopMovement();
        mapScroll.content.anchoredPosition = new Vector2(0f, Mathf.Clamp((last + 1) * MapRowH - viewH, 0f, max));
    }

    /* ---------- 아레나 ---------- */

    private void BuildArena(ArenaInfo a)
    {
        string rank = a.myRank > 0 ? " · " + a.myRank + "위" : "";
        SetText(arenaHeader, "레이팅 " + a.rating + rank + " · 남은 도전 " + a.left + "/" + a.limit);
        SeasonInfo season = a.season;
        SetText(arenaSeason, string.IsNullOrEmpty(season.label) ? ""
            : "시즌 " + season.label + " · " + (season.daysLeft <= 1 ? "오늘 마감" : season.daysLeft + "일 남음"));
        bool showWinner = arenaTab == 1 && !string.IsNullOrEmpty(season.lastWinner);
        if (arenaLastWinner != null)
        {
            arenaLastWinner.gameObject.SetActive(showWinner);
            arenaLastWinner.text = "지난주 1위: " + season.lastWinner;
        }
        for (int i = 0; i < arenaTabs.Length; i++)
        {
            TMP_Text label = arenaTabs[i] != null ? arenaTabs[i].GetComponentInChildren<TMP_Text>(true) : null;
            if (label == null) continue;
            label.text = ArenaTabNames[i];
            label.color = i == arenaTab ? GoldColor : DimTextColor;
        }

        const float rowH = 60f;
        const float opponentRowH = 96f, opponentButtonW = 336f; // 상대는 최대 4줄: 1.6배
        if (arenaTab == 0)
        {
            foreach (ArenaOpponent o in a.opponents)
            {
                string name = o.name;
                string info = "Lv." + o.level + " · 레이팅 " + o.rating + (o.isBot ? " · 봇" : "");
                AddListRow(opponentRowH, o.name, TextColor, info, o.enabled ? "도전" : o.reason, "btn_red", o.enabled, () => Challenge(name), opponentButtonW);
            }
        }
        else if (arenaTab == 1)
        {
            foreach (ArenaRank k in a.ranking)
                AddListRow(rowH, k.rank + "위 " + k.name + " <size=80%>Lv." + k.level + "</size>  " + k.rating, k.isMe ? GoldColor : TextColor, null, null, null, false, null);
        }
        else if (a.history.Count == 0)
        {
            AddListRow(rowH, "아직 전적이 없습니다.", DimTextColor, null, null, null, false, null);
        }
        else
        {
            foreach (ArenaHistory h in a.history)
            {
                bool win = h.result == "WIN";
                string result = win ? "<color=#7FE0A0>승</color>" : "<color=#FF8A78>패</color>";
                string delta = (h.ratingDelta >= 0 ? "+" : "") + h.ratingDelta;
                AddListRow(rowH, (h.role == "defense" ? "방어" : "공격") + " · " + h.opponent + " · " + result + " · " + delta, TextColor, null, null, null, false, null);
            }
        }
        SetPhase(phase); // 새로 만든 도전 버튼에도 잠금 상태 반영
    }

    /// <summary>탭 전환은 서버 요청 없이 이미 받은 arena로 다시 그립니다.</summary>
    private void SelectArenaTab(int index)
    {
        if (current == null || current.scene != "arena") return;
        arenaTab = index;
        ClearList();
        BuildArena(current.arena);
    }

    private void Challenge(string opponent)
    {
        if (phase != Phase.Idle) return;
        Send("{\"action\":\"pvp_battle\",\"opponent\":" + JsonString(opponent) + "}");
    }

    private static string JsonString(string value) =>
        "\"" + (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    /// <summary>adventure, explore=green / sleep, rest=blue / battle, potion, boss=red / flee=gold / town=gray / choice_1~3=red, green, orange</summary>
    private static string ButtonSprite(string id)
    {
        switch (id)
        {
            case "adventure": case "explore": case "choice_2": return "btn_green";
            case "sleep": case "rest": return "btn_blue";
            case "battle": case "potion": case "arena": case "boss": case "choice_1": return "btn_red";
            case "flee": case "shop": return "btn_gold";
            case "town": case "choice_3": return "btn_orange";
            default: return "btn_gray";
        }
    }

    private void SetPhase(Phase next)
    {
        phase = next;
        bool idle = next == Phase.Idle;
        for (int i = 0; i < actionButtons.Count; i++) actionButtons[i].interactable = idle && actionEnabled[i];
        for (int i = 0; i < shopButtons.Count; i++) shopButtons[i].interactable = idle && shopEnabled[i]; // 요청 중에는 구입도 잠금
        for (int i = 0; i < eventButtons.Length; i++)
            if (eventButtons[i] != null) eventButtons[i].interactable = idle && eventEnabled[i];
        if (statPointsButton != null) statPointsButton.interactable = idle;
        if (reportButton != null) reportButton.interactable = idle;
        if (!idle && statPopup != null) statPopup.SetActive(false);
        if (!idle && infoPopup != null) infoPopup.SetActive(false);
    }

    /* ---------- 내 정보 창 ---------- */

    /// <summary>이미 받은 nextState만 보여 줍니다. 서버 요청 없음. 전투·몬스터 발견·요청 중에는 열지 않음.</summary>
    private void OpenInfoPopup()
    {
        if (phase != Phase.Idle || current == null || infoPopup == null || battleShown) return;
        if (current.scene != "town" && current.scene != "adventure") return;
        PlayerState s = current.nextState;
        SetText(infoTitle, s.nickname + " <size=75%>Lv." + s.level + "</size>");
        string[] values =
        {
            "무기: " + s.weapon,
            "갑옷: " + s.armor,
            "공격 " + s.atk + " · 방어 " + s.def + " <size=75%>(장비 포함)</size>",
            "최대 HP: " + s.maxHp,
            "물약: " + s.potions + "개",
        };
        for (int i = 0; i < infoLines.Length && i < values.Length; i++) SetText(infoLines[i], values[i]);
        infoPopup.SetActive(true);
    }

    /* ---------- 능력치 팝업 ---------- */

    private void SetupStatPopup()
    {
        if (statPopup == null) return;
        statPopup.SetActive(false);
        for (int i = 0; i < statRows.Length && i < 3; i++)
        {
            if (statRows[i] == null) continue;
            int index = i;
            if (statRows[i].minus != null) statRows[i].minus.onClick.AddListener(() => ChangeStat(index, -1));
            if (statRows[i].plus != null) statRows[i].plus.onClick.AddListener(() => ChangeStat(index, 1));
        }
        if (statConfirmButton != null) statConfirmButton.onClick.AddListener(ConfirmStats);
        if (statCancelButton != null) statCancelButton.onClick.AddListener(() => statPopup.SetActive(false));
    }

    private void OpenStatPopup()
    {
        if (phase != Phase.Idle || current == null || statPopup == null || current.nextState.statPoints < 1) return;
        Array.Clear(statPoints, 0, statPoints.Length);
        statPopup.SetActive(true);
        RefreshStatPopup();
    }

    private void ChangeStat(int index, int amount)
    {
        statPoints[index] = Mathf.Max(0, statPoints[index] + amount);
        if (StatsLeft() < 0) statPoints[index] -= amount;
        RefreshStatPopup();
    }

    private int StatsLeft() => current.nextState.statPoints - statPoints[0] - statPoints[1] - statPoints[2];

    private void RefreshStatPopup()
    {
        PlayerState s = current.nextState;
        int[] values = { s.atk, s.def, s.maxHp };
        int left = StatsLeft();
        SetText(statLeftText, "남은 포인트 " + left);
        for (int i = 0; i < statRows.Length && i < 3; i++)
        {
            StatRow row = statRows[i];
            if (row == null) continue;
            string after = statPoints[i] > 0 ? " → " + (values[i] + statPoints[i] * StatPerPoint[i]) : "";
            SetText(row.label, StatNames[i] + " " + values[i] + after + "\n<size=70%>1포인트당 +" + StatPerPoint[i] + "</size>");
            SetText(row.count, statPoints[i].ToString());
            if (row.minus != null) row.minus.interactable = statPoints[i] > 0;
            if (row.plus != null) row.plus.interactable = left > 0;
        }
        if (statConfirmButton != null) statConfirmButton.interactable = left < s.statPoints;
    }

    private void ConfirmStats()
    {
        if (phase != Phase.Idle || current == null) return;
        string json = "{\"action\":\"stat_up\",\"stats\":{\"" + StatKeys[0] + "\":" + statPoints[0] + ",\"" + StatKeys[1] + "\":"
                      + statPoints[1] + ",\"" + StatKeys[2] + "\":" + statPoints[2] + "}}";
        statPopup.SetActive(false);
        ClearBattleView();
        Send(json);
    }

    /* ---------- 도우미 ---------- */

    private static void SetText(TMP_Text text, string value)
    {
        if (text != null) text.text = value;
    }

    private static void SetBar(Image fill, TMP_Text label, int value, int max)
    {
        if (fill != null) fill.fillAmount = max > 0 ? Mathf.Clamp01((float)value / max) : 0f;
        if (label != null) label.text = value + " / " + max;
    }

    private static Color Hex(string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out Color c);
        return c;
    }
}
