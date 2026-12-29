using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 서버가 보낸 events 배열을 0.6초 간격으로 재생합니다. 결과는 서버가 이미 정했으므로 보여 주기만 합니다. (UI_GUIDE 3번)
/// [스킵]을 누르면 남은 이벤트의 로그와 HP를 한 번에 반영하고 끝 상태로 갑니다.
/// </summary>
public class SimulationPlayer : MonoBehaviour
{
    [SerializeField] private SceneView sceneView;

    [Header("로그")]
    [SerializeField] private TMP_Text logText;
    [SerializeField] private ScrollRect logScroll;
    [SerializeField] private int maxLines = 50;
    [Tooltip("로그 한 줄 높이. Viewport 높이는 이 값의 정수배(빌더: 6줄)")]
    [SerializeField] private float lineHeight = 38f;

    [Header("스킵 (제목판 오른쪽 badge)")]
    [SerializeField] private Button skipButton;

    [Header("속도 (초)")]
    [SerializeField] private float eventInterval = 0.6f;
    [SerializeField] private float discoverDelay = 0.8f;
    [SerializeField] private float endDelay = 0.6f;
    [SerializeField] private float newMapTitleTime = 1.5f;
    [SerializeField] private float newMapFadeTime = 0.4f;

    public bool IsPlaying { get; private set; }

    /// <summary>방금 재생한 결과가 전투였는지. 끝난 뒤에도 전투 화면을 잠시 남겨 둘 때 씁니다.</summary>
    public bool LastWasBattle { get; private set; }

    private readonly Queue<string> lines = new Queue<string>();
    private bool skip;

    private void Awake()
    {
        if (skipButton != null)
        {
            skipButton.onClick.AddListener(Skip);
            skipButton.gameObject.SetActive(false);
        }
    }

    public void Skip() => skip = true;

    /// <summary>결과 하나를 재생합니다. 끝나면 onDone을 부릅니다.</summary>
    public void Play(GameResponse result, Action onDone)
    {
        if (IsPlaying)
        {
            Debug.LogWarning("[SimulationPlayer] 이미 재생 중입니다.");
            return;
        }
        StartCoroutine(PlayRoutine(result, onDone));
    }

    private IEnumerator PlayRoutine(GameResponse result, Action onDone)
    {
        IsPlaying = true;
        skip = false;
        if (skipButton != null) skipButton.gameObject.SetActive(true);

        string outcome = result.summary != null ? result.summary.result : "";
        bool battle = result.HasEnemy;
        string battleTitle = result.action == "pvp_battle" ? "아레나" : "전투";
        LastWasBattle = battle;
        int playerHp = result.nextState != null ? result.nextState.hp : 0;
        int enemyHp = 0;
        int turn = 0;

        if (battle)
        {
            int playerMax = result.player != null && result.player.maxHp > 0 ? result.player.maxHp : result.nextState.maxHp;
            playerHp = result.player != null ? result.player.startHp : playerHp;
            enemyHp = result.enemy.startHp > 0 ? result.enemy.startHp : result.enemy.maxHp;
            sceneView.SetPlayerHp(playerHp, playerMax);
            sceneView.ShowEnemy(result.enemy, enemyHp);
            sceneView.SetTitle(battleTitle);
        }
        else if (outcome == "MONSTER" && result.HasEncounter)
        {
            sceneView.SetPlayerPose("idle");
            sceneView.SetPlayerBackground(result.nextState.mapId, false); // 발견 화면부터 지역 배경
            sceneView.ShowEnemy(result.encounter);
            sceneView.SetTitle("몬스터 발견");
            sceneView.PlayDiscover();
            yield return Wait(discoverDelay);
        }

        foreach (BattleEvent e in result.events)
        {
            if (e.IsHit)
            {
                bool toEnemy = e.target == "enemy";
                bool isSkill = e.type == "SKILL";
                if (toEnemy)
                {
                    turn++;
                    enemyHp = e.targetHp;
                    sceneView.SetTitle(battleTitle + " · " + turn + "턴");
                }
                else
                {
                    playerHp = e.targetHp;
                }
                AddLog(e.text, isSkill ? "skill" : toEnemy ? "attack" : "hurt");
                if (!skip) sceneView.PlayAttack(e.target, isSkill, e.value, e.targetHp);
            }
            else
            {
                AddLog(e.text, e.type == "WARN" ? "warn" : e.type == "HEAL" ? "heal" : "");
                if (e.type == "HEAL")
                {
                    playerHp = e.targetHp;
                    if (!skip) sceneView.PlayHeal(e.targetHp);
                }
            }
            if (!skip) yield return Wait(eventInterval);
        }

        if (skip) sceneView.SnapToEnd(playerHp, enemyHp);
        if (battle) sceneView.PlayBattleEnd(outcome == "WIN");
        LogSummary(result);

        if (!skip) yield return Wait(endDelay);
        if (outcome == "NEW_MAP")
        {
            // 새 지역: 제목판 1.5초 → 배경 0.4초 페이드 → (끝나면 GameStateManager가 "모험"으로)
            string mapId = result.newMap != null && !string.IsNullOrEmpty(result.newMap.id) ? result.newMap.id : result.nextState.mapId;
            sceneView.SetTitle("새 지역 발견");
            if (!skip) yield return Wait(newMapTitleTime);
            sceneView.SetPlayerBackground(mapId, !skip);
            if (!skip) yield return Wait(newMapFadeTime);
        }
        if (skipButton != null) skipButton.gameObject.SetActive(false);
        IsPlaying = false;
        onDone?.Invoke();
    }

    /// <summary>재생이 끝난 뒤 summary·퀘스트·레벨업을 로그에 씁니다.</summary>
    private void LogSummary(GameResponse r)
    {
        Summary s = r.summary;
        if (s != null && s.result == "WIN") AddLog("승리했습니다!", "strong");
        if (s != null && s.result == "LOSE") AddLog("패배했습니다. 마을 사람들이 업고 돌아왔습니다.", "strong");

        var gains = new List<string>();
        if (s != null && s.goldDelta > 0) gains.Add("골드 +" + s.goldDelta);
        if (s != null && s.potionDelta > 0) gains.Add("물약 +" + s.potionDelta);
        if (s != null && s.expDelta > 0) gains.Add("경험치 +" + s.expDelta);
        if (gains.Count > 0) AddLog(string.Join(" · ", gains), "reward");

        if (r.levelUp != null && !r.levelUp.IsEmpty)
        {
            LevelUp up = r.levelUp;
            AddLog("레벨 업! Lv." + up.level + " · 최대 HP +" + up.maxHp + " · 공격력 +" + up.atk + " · 능력치 포인트 +" + up.statPoints, "reward");
        }
        if (r.completedQuests != null)
            foreach (CompletedQuest q in r.completedQuests)
                if (!string.IsNullOrEmpty(q.title)) AddLog("[퀘스트 완료] " + q.title + " · +" + q.rewardGold + "G", "reward");
    }

    /// <summary>로그 한 줄 추가 (최근 50줄). type: attack, hurt, skill, reward, warn, heal, ai, error, strong</summary>
    public void AddLog(string text, string type = "")
    {
        if (string.IsNullOrEmpty(text)) return;
        string safe = "<noparse>" + text.Replace("</noparse>", "") + "</noparse>"; // 서버 문구 속 꺾쇠가 태그로 읽히지 않게
        string color = ColorOf(type);
        lines.Enqueue(color == null ? safe : "<color=" + color + ">" + safe + "</color>");
        while (lines.Count > maxLines) lines.Dequeue();

        if (logText == null) return;
        var sb = new StringBuilder();
        foreach (string line in lines)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(line);
        }
        // 줄 간격을 고정하고 내용 높이를 (줄 수 x 줄 높이)로 맞춰, 맨 아래로 스크롤하면 윗줄이 줄 경계에 딱 맞게 함
        logText.text = "<line-height=" + lineHeight.ToString(CultureInfo.InvariantCulture) + ">" + sb;
        logText.ForceMeshUpdate();
        RectTransform content = logText.rectTransform;
        content.sizeDelta = new Vector2(content.sizeDelta.x, Mathf.Max(1, logText.textInfo.lineCount) * lineHeight);
        if (logScroll != null)
        {
            Canvas.ForceUpdateCanvases();
            logScroll.verticalNormalizedPosition = 0f;
        }
    }

    private static string ColorOf(string type)
    {
        switch (type)
        {
            case "attack": return "#7FC8FF";
            case "hurt": return "#FF8A78";
            case "skill": return "#D9A8FF";
            case "reward": return "#FFD76A";
            case "warn": return "#FFB83D";
            case "heal": return "#7FE0A0";
            case "ai": return "#7FD8E8";
            case "error": return "#FF8A78";
            case "strong": return "#F0CF8E";
            default: return null; // 기본 글자색 #F0E6D0
        }
    }

    /// <summary>기다리다가 스킵을 누르는 순간 끝납니다.</summary>
    private IEnumerator Wait(float seconds)
    {
        float end = Time.time + seconds;
        while (!skip && Time.time < end) yield return null;
    }
}
