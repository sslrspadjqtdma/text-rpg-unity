using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 제목판과 두 카드(주인공·몬스터)를 그립니다. (UI_GUIDE 2·3번)
/// 캐릭터 그림은 Resources/Art/{art}_{포즈} 를 불러오고, 없는 포즈는 idle로 대신합니다.
/// 상태는 들고 있지 않고 GameStateManager/SimulationPlayer가 부르는 대로만 그립니다.
/// </summary>
public class SceneView : MonoBehaviour
{
    [Serializable]
    public class CardView
    {
        public RectTransform root;      // 카드 470x676 (위 왼쪽 기준)
        public Image background;        // RectMask2D 안, 비율 유지·넘치면 자름
        public Image character;         // 640x480, 아래 가운데 기준
        public TMP_Text nameText;
        public TMP_Text statsText;      // 내 카드만
        public Image hpFill;
        public TMP_Text hpText;
        public Image fx;
        public TMP_Text damageText;
        public GameObject koLabel;      // 적 카드만 ("처치")

        [NonSerialized] public string art = "player";
        [NonSerialized] public string pose = "idle";
        [NonSerialized] public bool dimmed; // ko 그림이 없어 hit을 어둡게 쓰는 중
        [NonSerialized] public Vector2 basePos;
        [NonSerialized] public Vector2 offset;
        [NonSerialized] public int hp, maxHp;
        [NonSerialized] public Coroutine poseRoutine, hpRoutine, fxRoutine, motionRoutine;
    }

    private const float LeftX = 40f, RightX = 570f, SoloX = 305f; // 카드 x (1080 기준)

    [SerializeField] private TMP_Text titleText;
    [SerializeField] private CardView playerCard = new CardView();
    [SerializeField] private CardView enemyCard = new CardView();

    private static readonly Color NameColor = Hex("#F0CF8E");
    private static readonly Color EliteNameColor = Hex("#FF8A78");
    private static readonly Color SkillColor = Hex("#D9A8FF");
    private static readonly Color HitFlash = new Color(1f, 0.35f, 0.35f);
    private static readonly Color KoDim = new Color(0.4f, 0.4f, 0.4f, 1f);

    private readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();

    public bool EnemyVisible => enemyCard.root != null && enemyCard.root.gameObject.activeSelf;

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
        if (card.character != null) card.basePos = card.character.rectTransform.anchoredPosition;
        if (card.fx != null) card.fx.gameObject.SetActive(false);
        if (card.damageText != null) card.damageText.gameObject.SetActive(false);
        if (card.koLabel != null) card.koLabel.SetActive(false);
    }

    private void Update()
    {
        // 평소 idle은 위아래 4px 숨쉬기
        Move(playerCard);
        Move(enemyCard);
    }

    private static void Move(CardView card)
    {
        if (card.character == null) return;
        float breath = card.pose == "idle" ? (Mathf.Sin(Time.time * Mathf.PI) + 1f) * 2f : 0f;
        card.character.rectTransform.anchoredPosition = card.basePos + card.offset + new Vector2(0f, breath);
    }

    /* ---------- 상태 표시 ---------- */

    public void SetTitle(string text)
    {
        if (titleText != null) titleText.text = text;
    }

    public void ShowPlayer(PlayerState s)
    {
        if (playerCard.nameText != null) playerCard.nameText.text = s.nickname + " <size=80%>Lv." + s.level + "</size>";
        if (playerCard.statsText != null) playerCard.statsText.text = "공격 " + s.atk + " · 방어 " + s.def;
        SetHp(playerCard, s.hp, s.maxHp, false);
    }

    /// <summary>적 카드를 보이거나(null이면) 숨기고, 카드 위치를 맞춥니다. 적이 없으면 내 카드만 가운데.</summary>
    public void ShowEnemy(EncounterInfo enemy, int hp = -1)
    {
        bool show = enemy != null && !enemy.IsEmpty && cardsVisible; // 목록 화면에서는 적 카드를 켜지 않음
        if (enemyCard.root != null) enemyCard.root.gameObject.SetActive(show);
        SetX(playerCard.root, show ? LeftX : SoloX);
        SetX(enemyCard.root, RightX);
        RefreshPlayerIdle(); // 적이 보이면(전투·발견) 갑옷 idle 대신 기본 idle
        if (!show) return;

        enemyCard.art = string.IsNullOrEmpty(enemy.art) ? "wolf" : enemy.art;
        // 아레나 상대(art "player")는 주인공 그림을 좌우로 뒤집어 왼쪽을 보게 함. 배경은 bg_player
        if (enemyCard.character != null)
        {
            Vector3 scale = enemyCard.character.rectTransform.localScale;
            scale.x = enemyCard.art == "player" ? -Mathf.Abs(scale.x) : Mathf.Abs(scale.x);
            enemyCard.character.rectTransform.localScale = scale;
        }
        if (enemyCard.background != null)
        {
            Sprite bg = Load("Art/bg_" + enemyCard.art);
            if (bg != null) enemyCard.background.sprite = bg;
        }
        if (enemyCard.nameText != null)
        {
            enemyCard.nameText.text = enemy.name + " <size=80%>Lv." + enemy.level + "</size>";
            enemyCard.nameText.color = enemy.elite ? EliteNameColor : NameColor;
        }
        if (enemyCard.koLabel != null) enemyCard.koLabel.SetActive(false);
        SetHp(enemyCard, hp >= 0 ? hp : enemy.maxHp, enemy.maxHp, false);
        SetPose(enemyCard, "idle");
    }

    /// <summary>상점에서는 카드 자리에 목록을 놓으므로 두 카드를 숨깁니다. 다시 보일 때 적 카드는 ShowEnemy가 맞춥니다.</summary>
    public void SetCardsVisible(bool show)
    {
        cardsVisible = show;
        if (playerCard.root != null) playerCard.root.gameObject.SetActive(show);
        if (!show && enemyCard.root != null) enemyCard.root.gameObject.SetActive(false);
    }

    private bool cardsVisible = true;
    private Coroutine bgRoutine;

    /// <summary>내 카드 배경: mapId가 있으면 Art/map_{mapId}, 없거나 파일이 없으면 Art/bg_player. fade면 0.4초.</summary>
    public void SetPlayerBackground(string mapId, bool fade)
    {
        Image image = playerCard.background;
        Sprite sprite = (string.IsNullOrEmpty(mapId) ? null : Load("Art/map_" + mapId)) ?? Load("Art/bg_player");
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

    private static void SetX(RectTransform rt, float x)
    {
        if (rt != null) rt.anchoredPosition = new Vector2(x, rt.anchoredPosition.y);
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
            if (card.character != null) card.character.color = Color.white;
            if (card.fx != null) card.fx.gameObject.SetActive(false);
            if (card.damageText != null) card.damageText.gameObject.SetActive(false);
            SetPose(card, "idle");
        }
        SetHp(playerCard, playerHp, playerCard.maxHp, false);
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
        RectTransform numRt = null;
        Vector2 numBase = Vector2.zero;
        if (card.damageText != null)
        {
            card.damageText.text = "-" + value;
            card.damageText.fontSize = isSkill ? 110 : 72;
            card.damageText.color = isSkill ? SkillColor : Color.white;
            card.damageText.gameObject.SetActive(true);
            numRt = card.damageText.rectTransform;
            numBase = numRt.anchoredPosition;
        }

        const float duration = 0.55f;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = t / duration;
            float alpha = k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f;
            if (card.fx != null) card.fx.color = new Color(1f, 1f, 1f, alpha);
            if (numRt != null)
            {
                numRt.anchoredPosition = numBase + new Vector2(0f, 30f * k);
                Color c = card.damageText.color;
                card.damageText.color = new Color(c.r, c.g, c.b, alpha);
            }
            yield return null;
        }
        if (card.fx != null) card.fx.gameObject.SetActive(false);
        if (numRt != null)
        {
            numRt.anchoredPosition = numBase;
            card.damageText.gameObject.SetActive(false);
        }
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
