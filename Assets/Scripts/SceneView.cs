using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 제목판과 넓은 무대(주인공·몬스터가 배경을 함께 씀)를 그립니다. (STAGE_GUIDE 2번)
/// 캐릭터 그림은 Resources/Art/{art}_{포즈} 를 불러오고, 없는 포즈는 idle로 대신합니다.
/// 상태는 들고 있지 않고 GameStateManager/SimulationPlayer가 부르는 대로만 그립니다.
/// </summary>
public class SceneView : MonoBehaviour
{
    [Serializable]
    public class CardView
    {
        public Image shadow;            // 발밑 그림자
        public Image character;         // 아래 가운데 기준
        public RectTransform rim;       // 적만: 캐릭터 뒤 밝은 테두리 (스프라이트 모양 마스크 4장)
        public Image[] rimMasks;
        public TMP_Text nameText;
        public GameObject hpBar;
        public Image hpFill;
        public TMP_Text hpText;
        public Image fx;
        public TMP_Text damageText;

        [NonSerialized] public string art = "player";
        [NonSerialized] public string pose = "idle";
        [NonSerialized] public bool dimmed; // ko 그림이 없어 hit을 어둡게 쓰는 중
        [NonSerialized] public Vector2 basePos;
        [NonSerialized] public Vector2 offset;
        [NonSerialized] public float rise; // 데미지 숫자가 떠오른 높이
        [NonSerialized] public int hp, maxHp;
        [NonSerialized] public Coroutine poseRoutine, hpRoutine, fxRoutine, motionRoutine;
    }

    // 무대(1000x676) 왼쪽 아래 기준. x는 캐릭터 상자의 가운데
    private const float FloorY = 150f, FxY = 350f, DamageY = 460f;
    private const float SoloX = 500f, PlayerX = 275f, EnemyX = 740f, EnemyEnterX = 1240f;
    private const float MoveSeconds = 0.25f; // 혼자 ↔ 둘
    private static readonly Vector2 SoloSize = new Vector2(640f, 480f), DuoSize = new Vector2(570f, 428f);
    private static readonly Vector2 SoloName = new Vector2(500f, 90f), DuoName = new Vector2(270f, 138f);
    private static readonly Vector2 SoloNameSize = new Vector2(860f, 52f), DuoNameSize = new Vector2(400f, 52f);

    [SerializeField] private TMP_Text titleText;
    [SerializeField] private GameObject stageRoot;
    [SerializeField] private Image stageBackground;
    [SerializeField] private CardView playerCard = new CardView();
    [SerializeField] private CardView enemyCard = new CardView();

    private static readonly Color NameColor = Hex("#F0CF8E");
    private static readonly Color EliteNameColor = Hex("#FF8A78");
    private static readonly Color SkillColor = Hex("#D9A8FF");
    private static readonly Color HitFlash = new Color(1f, 0.35f, 0.35f);
    private static readonly Color KoDim = new Color(0.4f, 0.4f, 0.4f, 1f);

    private readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();

    public bool EnemyVisible => enemyCard.character != null && enemyCard.character.gameObject.activeSelf;

    private float duo; // 0 = 혼자, 1 = 둘
    private string playerName = "", playerStats = "";

    private void Awake()
    {
        Init(playerCard);
        Init(enemyCard);
        playerCard.art = "player";
        SetPose(playerCard, "idle");
        ShowEnemy(null);
    }

    private static void Init(CardView card)
    {
        if (card.fx != null) card.fx.gameObject.SetActive(false);
        if (card.damageText != null) card.damageText.gameObject.SetActive(false);
    }

    private void Update()
    {
        duo = Mathf.MoveTowards(duo, EnemyVisible ? 1f : 0f, Time.deltaTime / MoveSeconds);
        Layout();
    }

    /// <summary>duo 값에 맞춰 두 캐릭터와 이름의 위치·크기를 정합니다.</summary>
    private void Layout()
    {
        float k = Mathf.SmoothStep(0f, 1f, duo);
        Place(playerCard, Mathf.Lerp(SoloX, PlayerX, k), Vector2.Lerp(SoloSize, DuoSize, k));
        Place(enemyCard, Mathf.Lerp(EnemyEnterX, EnemyX, k), DuoSize);
        // 혼자일 때 HP는 상태창에 있음. 이동 중에는 이름과 겹치므로 자리를 잡은 뒤 켬
        if (playerCard.hpBar != null) playerCard.hpBar.SetActive(EnemyVisible && duo >= 1f);
        if (playerCard.nameText != null)
        {
            RectTransform rt = playerCard.nameText.rectTransform;
            rt.anchoredPosition = Vector2.Lerp(SoloName, DuoName, k);
            rt.sizeDelta = Vector2.Lerp(SoloNameSize, DuoNameSize, k);
        }
    }

    private static void Place(CardView card, float x, Vector2 size)
    {
        if (card.character == null) return;
        card.basePos = new Vector2(x, FloorY);
        // 평소 idle은 위아래 4px 숨쉬기
        float breath = card.pose == "idle" ? (Mathf.Sin(Time.time * Mathf.PI) + 1f) * 2f : 0f;
        RectTransform rt = card.character.rectTransform;
        rt.sizeDelta = size;
        rt.anchoredPosition = card.basePos + card.offset + new Vector2(0f, breath);
        if (card.rim != null)
        {
            card.rim.sizeDelta = size;
            card.rim.anchoredPosition = rt.anchoredPosition;
            card.rim.localScale = rt.localScale;
        }
        if (card.shadow != null) card.shadow.rectTransform.anchoredPosition = card.basePos + new Vector2(card.offset.x, 12f);
        if (card.fx != null) card.fx.rectTransform.anchoredPosition = new Vector2(x, FxY);
        if (card.damageText != null) card.damageText.rectTransform.anchoredPosition = new Vector2(x, DamageY + card.rise);
    }

    private void DrawPlayerName()
    {
        // 혼자일 때는 이름 옆에 능력치, 적이 있으면 이름만
        if (playerCard.nameText != null) playerCard.nameText.text = EnemyVisible ? playerName : playerName + playerStats;
    }

    /* ---------- 상태 표시 ---------- */

    public void SetTitle(string text)
    {
        if (titleText != null) titleText.text = text;
    }

    public void ShowPlayer(PlayerState s)
    {
        playerName = s.nickname + " <size=80%>Lv." + s.level + "</size>";
        playerStats = " <size=74%><color=#F0E6D0>공격 " + s.atk + " · 방어 " + s.def + "</color></size>";
        DrawPlayerName();
        SetHp(playerCard, s.hp, s.maxHp, false);
    }

    /// <summary>적을 보이거나(null이면) 숨깁니다. 자리는 Update가 0.25초 동안 옮깁니다. 적이 없으면 나만 가운데.</summary>
    public void ShowEnemy(EncounterInfo enemy, int hp = -1)
    {
        bool show = enemy != null && !enemy.IsEmpty && cardsVisible; // 목록 화면에서는 적을 켜지 않음
        SetEnemyActive(show);
        DrawPlayerName();
        RefreshPlayerIdle(); // 적이 보이면(전투·발견) 갑옷 idle 대신 기본 idle
        if (!show)
        {
            Layout();
            return;
        }

        enemyCard.art = string.IsNullOrEmpty(enemy.art) ? "wolf" : enemy.art;
        // 아레나 상대(art "player")는 주인공 그림을 좌우로 뒤집어 왼쪽을 보게 함
        if (enemyCard.character != null)
        {
            Vector3 scale = enemyCard.character.rectTransform.localScale;
            scale.x = enemyCard.art == "player" ? -Mathf.Abs(scale.x) : Mathf.Abs(scale.x);
            enemyCard.character.rectTransform.localScale = scale;
        }
        if (enemyCard.nameText != null)
        {
            enemyCard.nameText.text = enemy.name + " <size=80%>Lv." + enemy.level + "</size>";
            enemyCard.nameText.color = enemy.elite ? EliteNameColor : NameColor;
        }
        SetHp(enemyCard, hp >= 0 ? hp : enemy.maxHp, enemy.maxHp, false);
        SetPose(enemyCard, "idle");
        Layout();
    }

    private void SetEnemyActive(bool show)
    {
        if (enemyCard.shadow != null) enemyCard.shadow.gameObject.SetActive(show);
        if (enemyCard.rim != null) enemyCard.rim.gameObject.SetActive(show);
        if (enemyCard.character != null) enemyCard.character.gameObject.SetActive(show);
        if (enemyCard.nameText != null) enemyCard.nameText.gameObject.SetActive(show);
        if (enemyCard.hpBar != null) enemyCard.hpBar.SetActive(show);
        if (show) return;
        if (enemyCard.fx != null) enemyCard.fx.gameObject.SetActive(false);
        if (enemyCard.damageText != null) enemyCard.damageText.gameObject.SetActive(false);
    }

    /// <summary>상점·아레나 목록은 무대 자리에 놓으므로 무대를 숨깁니다. 다시 보일 때 적은 ShowEnemy가 맞춥니다.</summary>
    public void SetCardsVisible(bool show)
    {
        cardsVisible = show;
        if (stageRoot != null) stageRoot.SetActive(show);
        if (show) return;
        SetEnemyActive(false);
        duo = 0f; // 다시 열릴 때 혼자 자리에서 시작
    }

    private bool cardsVisible = true;
    private Coroutine bgRoutine;

    /// <summary>무대 배경: mapId가 있으면 Art/stage_{mapId}, 없거나 파일이 없으면 Art/stage_town. fade면 0.4초.</summary>
    public void SetPlayerBackground(string mapId, bool fade)
    {
        Image image = stageBackground;
        Sprite sprite = (string.IsNullOrEmpty(mapId) ? null : Load("Art/stage_" + mapId)) ?? Load("Art/stage_town");
        if (image == null || sprite == null) return;
        if (!fade || !isActiveAndEnabled)
        {
            if (bgRoutine != null) { StopCoroutine(bgRoutine); bgRoutine = null; }
            image.sprite = sprite;
            image.color = Color.white;
            return;
        }
        if (bgRoutine == null && image.sprite == sprite) return;
        if (bgRoutine != null) StopCoroutine(bgRoutine);
        bgRoutine = StartCoroutine(FadeBackground(image, sprite, 0.4f));
    }

    /// <summary>어둡게 → 그림 교체 → 밝게 (합쳐서 seconds초)</summary>
    private IEnumerator FadeBackground(Image image, Sprite sprite, float seconds)
    {
        Color dark = new Color(0.15f, 0.15f, 0.15f, 1f);
        float half = seconds / 2f;
        for (float t = 0f; t < half; t += Time.deltaTime)
        {
            image.color = Color.Lerp(Color.white, dark, t / half);
            yield return null;
        }
        image.sprite = sprite;
        for (float t = 0f; t < half; t += Time.deltaTime)
        {
            image.color = Color.Lerp(dark, Color.white, t / half);
            yield return null;
        }
        image.color = Color.white;
        bgRoutine = null;
    }

    /* ---------- 포즈 ---------- */

    public void SetPlayerPose(string pose) => SetPose(playerCard, pose);

    /// <summary>갑옷 착용. 적이 없을 때(마을·상점·모험)만 idle을 player_armor로 보여 줍니다.</summary>
    public void SetArmored(bool value)
    {
        armored = value;
        RefreshPlayerIdle();
    }

    private void RefreshPlayerIdle()
    {
        if (playerCard.pose == "idle" && playerCard.poseRoutine == null && playerCard.character != null)
            playerCard.character.sprite = PoseSprite(playerCard.art, "idle");
    }
    public void SetEnemyPose(string pose) => SetPose(enemyCard, pose);

    /// <summary>몬스터 발견: growl(늑대)·taunt(도깨비)를 0.8초 보여 주고 idle.</summary>
    public void PlayDiscover()
    {
        string pose = HasPose(enemyCard.art, "growl") ? "growl" : HasPose(enemyCard.art, "taunt") ? "taunt" : "idle";
        HoldPose(enemyCard, pose, 0.8f);
        SetPose(playerCard, "idle");
    }

    private void SetPose(CardView card, string pose)
    {
        if (card.poseRoutine != null) { StopCoroutine(card.poseRoutine); card.poseRoutine = null; }
        card.pose = pose;
        if (card.character == null) return;
        // ko 그림이 없으면(아레나 상대 player) hit 그림을 어둡게
        bool dim = pose == "ko" && !HasPose(card.art, "ko");
        card.character.sprite = dim ? PoseSprite(card.art, "hit") : PoseSprite(card.art, pose);
        if (card.rimMasks != null)
            foreach (Image mask in card.rimMasks) mask.sprite = card.character.sprite;
        if (dim) card.character.color = KoDim;
        else if (card.dimmed) card.character.color = Color.white;
        card.dimmed = dim;
    }

    private bool armored;

    private Sprite PoseSprite(string art, string pose)
    {
        // pose 이름은 "idle"로 두어 숨쉬기는 그대로, 그림만 갑옷으로
        if (pose == "idle" && art == "player" && armored && !EnemyVisible)
            return Load("Art/player_armor") ?? Load("Art/player_idle");
        return Load("Art/" + art + "_" + pose) ?? Load("Art/" + art + "_idle");
    }

    private void HoldPose(CardView card, string pose, float seconds)
    {
        SetPose(card, pose);
        card.poseRoutine = StartCoroutine(BackToIdle(card, seconds));
    }

    private IEnumerator BackToIdle(CardView card, float seconds)
    {
        yield return new WaitForSeconds(seconds);
        card.poseRoutine = null;
        SetPose(card, "idle");
    }

    private bool HasPose(string art, string pose) => Load("Art/" + art + "_" + pose) != null;

    private Sprite Load(string path)
    {
        if (!sprites.TryGetValue(path, out Sprite sprite))
        {
            sprite = Resources.Load<Sprite>(path);
            sprites[path] = sprite; // 없는 것도 기억해 매번 찾지 않음
        }
        return sprite;
    }

    /* ---------- 전투 연출 ---------- */

    /// <summary>
    /// 공격 한 번. 공격하는 쪽: attack 0.35초 + 상대 쪽으로 40px 갔다가 복귀.
    /// 맞는 쪽: hit 0.3초 + 흔들림 + 붉은 깜빡임 + 타격 효과 + 숫자, HP 바는 0.3초 동안 줄어듦.
    /// </summary>
    public void PlayAttack(string target, bool isSkill, int value, int targetHp)
    {
        bool toEnemy = target == "enemy";
        CardView attacker = toEnemy ? playerCard : enemyCard;
        CardView victim = toEnemy ? enemyCard : playerCard;

        HoldPose(attacker, "attack", 0.35f);
        Restart(ref attacker.motionRoutine, Lunge(attacker, toEnemy ? 40f : -40f));

        HoldPose(victim, "hit", 0.3f);
        Restart(ref victim.motionRoutine, Shake(victim));
        Restart(ref victim.fxRoutine, Fx(victim, isSkill, value));
        SetHp(victim, targetHp, victim.maxHp, true);

        if (toEnemy && targetHp <= 0) StartCoroutine(KoAfter(0.3f));
    }

    public void SetPlayerHp(int hp, int max) => SetHp(playerCard, hp, max, false);

    public void PlayHeal(int hp) => SetHp(playerCard, hp, playerCard.maxHp, true);

    /// <summary>전투 끝 포즈. 승리: player_win + 몬스터 ko. 패배: player_hit + 몬스터 idle.</summary>
    public void PlayBattleEnd(bool win)
    {
        SetPose(playerCard, win ? "win" : "hit");
        if (win) Ko();
        else SetPose(enemyCard, "idle");
    }

    /// <summary>스킵: 진행 중인 움직임·효과를 모두 멈추고 끝 상태로 바로 맞춥니다.</summary>
    public void SnapToEnd(int playerHp, int enemyHp)
    {
        StopAllCoroutines();
        foreach (CardView card in new[] { playerCard, enemyCard })
        {
            card.poseRoutine = card.hpRoutine = card.fxRoutine = card.motionRoutine = null;
            card.offset = Vector2.zero;
            card.rise = 0f;
            if (card.character != null) card.character.color = Color.white;
            if (card.fx != null) card.fx.gameObject.SetActive(false);
            if (card.damageText != null) card.damageText.gameObject.SetActive(false);
            SetPose(card, "idle");
        }
        SetHp(playerCard, playerHp, playerCard.maxHp, false);
        duo = EnemyVisible ? 1f : 0f;
        Layout();
        if (EnemyVisible)
        {
            SetHp(enemyCard, enemyHp, enemyCard.maxHp, false);
            if (enemyHp <= 0) Ko();
        }
    }

    private IEnumerator KoAfter(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        Ko();
    }

    private void Ko()
    {
        SetPose(enemyCard, "ko"); // 글자 없이 쓰러진 포즈(+어둡게)만
    }

    private void Restart(ref Coroutine slot, IEnumerator routine)
    {
        if (slot != null) StopCoroutine(slot);
        slot = StartCoroutine(routine);
    }

    private static IEnumerator Lunge(CardView card, float distance)
    {
        const float half = 0.175f;
        if (card.character != null) card.character.color = Color.white; // 맞다가 끊긴 붉은색 지움
        for (float t = 0f; t < half * 2f; t += Time.deltaTime)
        {
            float k = t < half ? t / half : 2f - t / half;
            card.offset = new Vector2(distance * k, 0f);
            yield return null;
        }
        card.offset = Vector2.zero;
    }

    private static IEnumerator Shake(CardView card)
    {
        if (card.character != null) card.character.color = HitFlash;
        for (int i = 0; i < 8; i++)
        {
            card.offset = new Vector2(i % 2 == 0 ? 10f : -10f, 0f);
            if (card.character != null) card.character.color = i % 2 == 0 ? HitFlash : Color.white;
            yield return new WaitForSeconds(0.035f);
        }
        card.offset = Vector2.zero;
        if (card.character != null) card.character.color = Color.white;
    }

    private IEnumerator Fx(CardView card, bool isSkill, int value)
    {
        if (card.fx != null)
        {
            Sprite sprite = Load(isSkill ? "UI/fx_slash" : "UI/fx_hit");
            if (sprite != null)
            {
                card.fx.sprite = sprite;
                card.fx.SetNativeSize();
                card.fx.color = Color.white;
                card.fx.gameObject.SetActive(true);
            }
        }
        if (card.damageText != null)
        {
            card.damageText.text = "-" + value;
            card.damageText.fontSize = isSkill ? 110 : 72;
            card.damageText.color = isSkill ? SkillColor : Color.white;
            card.damageText.gameObject.SetActive(true);
            card.rise = 0f;
        }

        const float duration = 0.55f;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = t / duration;
            float alpha = k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f;
            if (card.fx != null) card.fx.color = new Color(1f, 1f, 1f, alpha);
            if (card.damageText != null)
            {
                card.rise = 30f * k; // 위치는 Place가 맞춤
                Color c = card.damageText.color;
                card.damageText.color = new Color(c.r, c.g, c.b, alpha);
            }
            yield return null;
        }
        if (card.fx != null) card.fx.gameObject.SetActive(false);
        card.rise = 0f;
        if (card.damageText != null) card.damageText.gameObject.SetActive(false);
        card.fxRoutine = null;
    }

    /* ---------- HP 바 ---------- */

    private void SetHp(CardView card, int hp, int max, bool animate)
    {
        if (max > 0) card.maxHp = max;
        int from = card.hp;
        card.hp = Mathf.Max(0, hp);
        if (card.hpRoutine != null) { StopCoroutine(card.hpRoutine); card.hpRoutine = null; }
        if (animate && isActiveAndEnabled) card.hpRoutine = StartCoroutine(TweenHp(card, from, card.hp));
        else DrawHp(card, card.hp);
    }

    private IEnumerator TweenHp(CardView card, int from, int to)
    {
        const float duration = 0.3f;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            DrawHp(card, Mathf.RoundToInt(Mathf.Lerp(from, to, t / duration)));
            yield return null;
        }
        DrawHp(card, to);
        card.hpRoutine = null;
    }

    private static void DrawHp(CardView card, int hp)
    {
        if (card.hpFill != null) card.hpFill.fillAmount = card.maxHp > 0 ? Mathf.Clamp01((float)hp / card.maxHp) : 0f;
        if (card.hpText != null) card.hpText.text = hp + " / " + card.maxHp;
    }

    private static Color Hex(string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out Color c);
        return c;
    }
}
