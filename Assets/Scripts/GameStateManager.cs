using System;
using System.Collections.Generic;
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

    [Header("상점 목록 (scene \"shop\", 카드 자리)")]
    [SerializeField] private GameObject shopRoot;
    [SerializeField] private Transform shopContainer;      // Vertical Layout Group
    [SerializeField] private GameObject shopRowTemplate;   // 꺼 둔 줄. 자식: Icon(Image), Name, Effect(TMP), Buy(Button + TMP)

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
    private GameResponse current;
    private Phase phase = Phase.Idle;
    private bool battleShown;  // 전투가 끝난 화면을 다음 행동 전까지 남겨 둠
    private string lastLogId;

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
        if (questRoot != null) questRoot.SetActive(false);
        if (actionButtonTemplate != null) actionButtonTemplate.gameObject.SetActive(false);
        if (shopRowTemplate != null) shopRowTemplate.SetActive(false);
        if (shopRoot != null) shopRoot.SetActive(false);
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

    /// <summary>상점 구입 버튼이 부릅니다.</summary>
    private void Buy(string itemId)
    {
        if (phase != Phase.Idle) return;
        Send("{\"action\":\"buy\",\"itemId\":\"" + itemId.Replace("\\", "").Replace("\"", "") + "\"}");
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

        if (current == null) simulation.AddLog(r.nextState.location + "에 있습니다.");

        if (r.HasEvents)
        {
            SetPhase(Phase.Playing);
            simulation.Play(r, () => ApplyState(r));
        }
        else
        {
            ApplyState(r);
        }
    }

    /// <summary>재생이 끝난 뒤 서버가 보낸 최종 상태로 화면을 맞춥니다.</summary>
    private void ApplyState(GameResponse r)
    {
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

        BuildActions(r.nextActions);
        BuildShop(r.scene == "shop" ? r.shop : null);
        SetPhase(Phase.Idle);
    }

    /// <summary>scene에 맞는 제목판·카드. 적이 없으면 내 카드만 가운데.</summary>
    private void ShowSceneView(GameResponse r)
    {
        bool encounter = r.scene == "encounter" && r.HasEncounter;
        bool shop = r.scene == "shop";
        sceneView.ShowEnemy(encounter ? r.encounter : null);
        sceneView.SetCardsVisible(!shop); // 상점이면 카드 대신 목록
        if (shopRoot != null) shopRoot.SetActive(shop);
        sceneView.SetPlayerPose("idle");
        sceneView.SetTitle(r.scene == "town" ? "마을" : r.scene == "shop" ? "상점" : encounter ? "몬스터 발견" : "모험");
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
        Sprite bg = Resources.Load<Sprite>("UI/" + sprite);
        if (bg != null && button.image != null) button.image.sprite = bg;

        TMP_Text[] texts = button.GetComponentsInChildren<TMP_Text>(true);
        if (texts.Length > 0) { texts[0].text = label; texts[0].color = enabled ? TextColor : DimTextColor; }
        bool hasHint = !string.IsNullOrEmpty(hint);
        if (texts.Length > 1) { texts[1].text = hint ?? ""; texts[1].color = enabled ? TextColor : DimTextColor; texts[1].gameObject.SetActive(hasHint); }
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

    /* ---------- 상점 목록 ---------- */

    private void BuildShop(List<ShopItem> items)
    {
        foreach (GameObject row in shopRows) Destroy(row);
        shopRows.Clear();
        shopButtons.Clear();
        shopEnabled.Clear();
        if (items == null || shopContainer == null || shopRowTemplate == null) return;

        foreach (ShopItem item in items)
        {
            GameObject row = Instantiate(shopRowTemplate, shopContainer);
            row.SetActive(true);
            row.name = "Item_" + item.id;

            var name = row.transform.Find("Name")?.GetComponent<TMP_Text>();
            if (name != null)
            {
                name.text = item.name;
                name.color = item.equipped ? GoldColor : TextColor; // 장착 중이면 금색
            }
            // 살 수 없어도 가격은 effect 옆에 표시
            SetText(row.transform.Find("Effect")?.GetComponent<TMP_Text>(), item.effect + " · " + item.price + "G");

            var buy = row.transform.Find("Buy")?.GetComponent<Button>();
            if (buy != null)
            {
                Sprite bg = Resources.Load<Sprite>(item.enabled ? "UI/btn_gold" : "UI/btn_gray");
                if (bg != null && buy.image != null) buy.image.sprite = bg;
                TMP_Text label = buy.GetComponentInChildren<TMP_Text>(true);
                if (label != null)
                {
                    label.text = item.enabled ? item.price + "G" : item.reason;
                    label.color = item.enabled ? TextColor : DimTextColor;
                }
                string id = item.id;
                buy.onClick.AddListener(() => Buy(id));
                shopButtons.Add(buy);
                shopEnabled.Add(item.enabled);
            }
            shopRows.Add(row);
        }
    }

    /// <summary>adventure, explore=green / sleep, rest=blue / battle, potion=red / flee=gold / town=gray</summary>
    private static string ButtonSprite(string id)
    {
        switch (id)
        {
            case "adventure": case "explore": return "btn_green";
            case "sleep": case "rest": return "btn_blue";
            case "battle": case "potion": return "btn_red";
            case "flee": case "shop": return "btn_gold";
            default: return "btn_gray";
        }
    }

    private void SetPhase(Phase next)
    {
        phase = next;
        bool idle = next == Phase.Idle;
        for (int i = 0; i < actionButtons.Count; i++) actionButtons[i].interactable = idle && actionEnabled[i];
        for (int i = 0; i < shopButtons.Count; i++) shopButtons[i].interactable = idle && shopEnabled[i]; // 요청 중에는 구입도 잠금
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
