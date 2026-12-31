using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

/// <summary>
/// Tools/Build RPG Scene: 이미지 import 설정 → Dynamic TMP 폰트 → 씬·UI·참조 연결 → Assets/Scenes/RPG.unity 저장·빌드 목록 등록.
/// 씬은 매번 새로 만들어 같은 경로에 덮어쓰므로, 다시 눌러도 오브젝트·폰트·빌드 목록이 중복되지 않습니다.
/// 배치 숫자는 Docs/UI_GUIDE.md 2번, 무대는 Docs/STAGE_GUIDE.md 2번 (1080x1920, y는 위에서부터).
/// </summary>
public static class RpgSceneBuilder
{
    private const string ScenePath = "Assets/Scenes/RPG.unity";
    private const string FontFolder = "Assets/Fonts";
    private const string ResourcesRoot = "Assets/Resources/";
    private const float LogLineHeight = 40f;  // 로그 한 줄 높이 (글자 28)
    private const int LogVisibleLines = 6;     // Viewport = 6줄 = 240, 로그창 280에서 위아래 여백 20
    private const float ButtonPadX = 20f, ButtonPadY = 14f; // GameStateManager와 같은 값

    private static readonly Color Background = Hex("#0B1420");
    private static readonly Color TextColor = Hex("#F0E6D0");
    private static readonly Color NameColor = Hex("#F0CF8E");
    private static readonly Color GoldColor = Hex("#FFD76A");
    private static readonly Color QuestColor = Hex("#3A2A14");
    private static readonly Color HpColor = Hex("#D8402C");
    private static readonly Color StaminaColor = Hex("#2F8FE0");
    private static readonly Color ExpColor = Hex("#2FB59A");
    private static readonly Color WarnColor = Hex("#FFB83D");

    // UI_GUIDE 1번 표의 border (L, B, R, T). 나머지는 0.
    private static readonly Dictionary<string, Vector4> Borders = new Dictionary<string, Vector4>
    {
        { "UI/panel", new Vector4(56, 56, 56, 56) },
        { "UI/quest", new Vector4(40, 40, 40, 40) },
        { "UI/btn_green", new Vector4(40, 40, 40, 40) },
        { "UI/btn_gold", new Vector4(40, 40, 40, 40) },
        { "UI/btn_blue", new Vector4(40, 40, 40, 40) },
        { "UI/btn_red", new Vector4(40, 40, 40, 40) },
        { "UI/btn_orange", new Vector4(40, 40, 40, 40) },
        { "UI/btn_gray", new Vector4(40, 40, 40, 40) },
        { "UI/badge", new Vector4(20, 20, 20, 20) },
        { "UI/bar_frame", new Vector4(30, 0, 30, 0) },
    };

    private static TMP_FontAsset font;
    private static Material shadowMaterial;
    private static int uiLayer;

    [MenuItem("Tools/Build RPG Scene")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        ImportSprites();
        font = CreateOrLoadFont();
        if (font == null) return;
        shadowMaterial = CreateOrUpdateShadowMaterial();

        uiLayer = LayerMask.NameToLayer("UI");
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        BuildScene();

        Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
        if (!EditorSceneManager.SaveScene(scene, ScenePath))
        {
            Debug.LogError("[RpgSceneBuilder] 씬을 저장하지 못했습니다: " + ScenePath);
            return;
        }
        RegisterScene();
        AssetDatabase.SaveAssets();
        Debug.Log("[RpgSceneBuilder] 완료: " + ScenePath + " (빌드 목록 첫 번째)");
    }

    /* ---------- 1. 이미지 import ---------- */

    private static void ImportSprites()
    {
        string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { ResourcesRoot + "UI", ResourcesRoot + "Art" });
        int changedCount = 0;
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) continue;

            string key = Path.ChangeExtension(path.Substring(ResourcesRoot.Length), null).Replace('\\', '/');
            Vector4 border = Borders.TryGetValue(key, out Vector4 b) ? b : Vector4.zero;
            bool changed = false;

            // Full Rect 메시는 TextureImporterSettings로만 바꿀 수 있어 먼저 처리
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            if (settings.spriteMeshType != SpriteMeshType.FullRect)
            {
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);
                changed = true;
            }
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; changed = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; changed = true; }
            if (!Mathf.Approximately(importer.spritePixelsPerUnit, 100f)) { importer.spritePixelsPerUnit = 100f; changed = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; changed = true; }
            if (importer.filterMode != FilterMode.Bilinear) { importer.filterMode = FilterMode.Bilinear; changed = true; }
            if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; changed = true; }
            if (importer.spriteBorder != border) { importer.spriteBorder = border; changed = true; }

            if (changed)
            {
                importer.SaveAndReimport();
                changedCount++;
            }
        }
        Debug.Log("[RpgSceneBuilder] 이미지 " + guids.Length + "개 확인, " + changedCount + "개 설정 변경");
    }

    /* ---------- 2. Dynamic TMP 폰트 ---------- */

    private static TMP_FontAsset CreateOrLoadFont()
    {
        string ttf = AssetDatabase.FindAssets("t:Font", new[] { FontFolder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .FirstOrDefault(p => p.EndsWith(".ttf", System.StringComparison.OrdinalIgnoreCase));
        if (ttf == null)
        {
            EditorUtility.DisplayDialog("Build RPG Scene", FontFolder + "에 .ttf 파일이 없습니다.", "확인");
            return null;
        }

        string assetPath = Path.ChangeExtension(ttf, null) + " SDF.asset";
        var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath);
        if (existing != null) return existing;

        var source = AssetDatabase.LoadAssetAtPath<Font>(ttf);
        TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(source, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
        if (asset == null)
        {
            Debug.LogError("[RpgSceneBuilder] TMP 폰트를 만들지 못했습니다: " + ttf);
            return null;
        }
        asset.name = Path.GetFileNameWithoutExtension(assetPath);
        AssetDatabase.CreateAsset(asset, assetPath);
        foreach (Texture2D texture in asset.atlasTextures)
        {
            if (texture == null || AssetDatabase.Contains(texture)) continue;
            texture.name = asset.name + " Atlas";
            AssetDatabase.AddObjectToAsset(texture, asset);
        }
        asset.material.name = asset.name + " Material";
        AssetDatabase.AddObjectToAsset(asset.material, asset);
        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssets();
        Debug.Log("[RpgSceneBuilder] Dynamic TMP 폰트 생성: " + assetPath);
        return asset;
    }

    /// <summary>글자 아래쪽 어두운 그림자(Underlay). 상태창·무대·버튼이 함께 쓰는 머티리얼 1개.</summary>
    private static Material CreateOrUpdateShadowMaterial()
    {
        string path = FontFolder + "/" + font.name + " Shadow.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(font.material);
            AssetDatabase.CreateAsset(material, path);
        }
        else
        {
            material.shader = font.material.shader;
            material.CopyPropertiesFromMaterial(font.material);
        }
        material.name = font.name + " Shadow";
        material.EnableKeyword("UNDERLAY_ON");
        material.SetColor("_UnderlayColor", new Color(0f, 0f, 0f, 0.85f));
        material.SetFloat("_UnderlayOffsetX", 0f);
        material.SetFloat("_UnderlayOffsetY", -0.7f);
        material.SetFloat("_UnderlayDilate", 0.15f);
        material.SetFloat("_UnderlaySoftness", 0.2f);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static void AddTextShadow(Transform parent)
    {
        foreach (TMP_Text text in parent.GetComponentsInChildren<TMP_Text>(true)) text.fontSharedMaterial = shadowMaterial;
    }

    /* ---------- 3. 씬 ---------- */

    private static void BuildScene()
    {
        var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
        cameraGo.transform.position = new Vector3(0f, 0f, -10f);
        var cam = cameraGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Background;

        // 이 프로젝트는 Input System 전용이라 InputSystemUIInputModule을 씁니다.
        var eventSystem = new GameObject("EventSystem", typeof(EventSystem));
        var inputModule = System.Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
        if (inputModule != null) eventSystem.AddComponent(inputModule);
        else eventSystem.AddComponent<StandaloneInputModule>();

        new GameObject("WebBridge").AddComponent<WebBridge>();

        // Canvas: Scale With Screen Size 1080x1920, Match 0.5, Reference PPU 100
        var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.layer = uiLayer;
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080f, 1920f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        scaler.referencePixelsPerUnit = 100f;

        // 화면 비율이 달라도 비율을 유지하며 화면을 채움
        Image bg = Simple(Stretch(canvasGo.transform, "Background", 0, 0, 0, 0), "UI/screen_bg");
        var bgFitter = bg.gameObject.AddComponent<AspectRatioFitter>();
        bgFitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        bgFitter.aspectRatio = 1080f / 1920f;

        // 1080x1920 기준 영역. 화면 비율이 달라도 가운데에 놓입니다.
        var root = NewRect(canvasGo.transform, "Root");
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
        root.sizeDelta = new Vector2(1080f, 1920f);

        var game = new GameObject("Game");
        var sceneView = game.AddComponent<SceneView>();
        var simulation = game.AddComponent<SimulationPlayer>();
        var manager = game.AddComponent<GameStateManager>();
        var viewSo = new SerializedObject(sceneView);
        var simSo = new SerializedObject(simulation);
        var gmSo = new SerializedObject(manager);
        Set(simSo, "sceneView", sceneView);
        Set(gmSo, "sceneView", sceneView);
        Set(gmSo, "simulation", simulation);

        BuildStatus(root, gmSo);
        BuildQuest(root, gmSo);
        BuildTitle(root, viewSo, simSo, gmSo);
        BuildStage(root, viewSo, gmSo);
        BuildShop(root, gmSo);
        BuildLog(root, simSo);
        BuildActions(root, gmSo);
        BuildStatPopup(root, gmSo);
        BuildInfoPopup(root, gmSo);
        BuildEventPopup(root, gmSo);

        AddTextShadow(root.Find("StatusPanel"));
        AddTextShadow(root.Find("Stage"));
        foreach (Button button in root.GetComponentsInChildren<Button>(true)) AddTextShadow(button.transform);

        viewSo.ApplyModifiedPropertiesWithoutUndo();
        simSo.ApplyModifiedPropertiesWithoutUndo();
        gmSo.ApplyModifiedPropertiesWithoutUndo();
    }

    // 상태창 y40 h425
    private static void BuildStatus(RectTransform root, SerializedObject gm)
    {
        var panel = Rect(root, "StatusPanel", 40, 40, 1000, 425);
        Sliced(panel, "UI/panel");

        Set(gm, "nameLevelText", Fit(Text(Rect(panel, "NameLevel", 56, 34, 400, 68), "나그네 Lv.1", 46, NameColor, TextAlignmentOptions.Left)));

        // 시계 + 날짜·장소 (오른쪽 정렬)
        var date = Rect(panel, "Date", 470, 40, 474, 60);
        var row = date.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.childAlignment = TextAnchor.MiddleRight;
        row.spacing = 10;
        row.childControlWidth = row.childControlHeight = true;
        row.childForceExpandWidth = row.childForceExpandHeight = false;
        var clock = Simple(NewRect(date, "Icon"), "UI/icon_clock");
        var clockSize = clock.gameObject.AddComponent<LayoutElement>();
        clockSize.minWidth = clockSize.preferredWidth = clockSize.preferredHeight = 46;
        TMP_Text dateText = Fit(Text(NewRect(date, "Text"), "1일차 · 산마을", 34, TextColor, TextAlignmentOptions.Right));
        dateText.gameObject.AddComponent<LayoutElement>().minWidth = 0; // 칸보다 길면 줄어든 폭 안에서 Auto Size
        Set(gm, "dateText", dateText);

        Simple(Rect(panel, "CoinIcon", 56, 116, 48, 48), "UI/icon_coin");
        Set(gm, "goldText", Fit(Text(Rect(panel, "Gold", 114, 108, 400, 64), "0G", 38, GoldColor, TextAlignmentOptions.Left)));

        var potion = Rect(panel, "Potion", 754, 106, 190, 64);
        Sliced(potion, "UI/badge");
        Simple(Rect(potion, "Icon", 18, 10, 44, 44), "UI/icon_potion");
        Set(gm, "potionText", Fit(Text(Rect(potion, "Text", 68, 0, 116, 64), "물약 0", 30, TextColor, TextAlignmentOptions.Left)));

        BarRow(panel, gm, "HP", 184, 774, HpColor, "hpFill", "hpText");
        BarRow(panel, gm, "기력", 248, 774, StaminaColor, "staminaFill", "staminaText");
        BarRow(panel, gm, "경험", 312, 564, ExpColor, "expFill", "expText");

        var stat = Rect(panel, "StatPoints", 754, 304, 190, 64);
        Button statButton = BadgeButton(stat, "능력치 +0", 28, out TMP_Text statText);
        statText.rectTransform.offsetMin = new Vector2(62, 0);
        statText.color = GoldColor;
        Simple(Rect(stat, "Icon", 18, 12, 40, 40), "UI/icon_up");
        Set(gm, "statPointsButton", statButton);
        Set(gm, "statPointsText", statText);
    }

    private static void BarRow(RectTransform panel, SerializedObject gm, string label, float y, float width, Color color, string fillField, string textField)
    {
        Fit(Text(Rect(panel, label + "Label", 56, y, 110, 48), label, 34, TextColor, TextAlignmentOptions.Left));
        Image fill = Bar(panel, label + "Bar", 170, y, width, color, out TMP_Text value);
        Set(gm, fillField, fill);
        Set(gm, textField, value);
    }

    // 퀘스트 y488 h100
    private static void BuildQuest(RectTransform root, SerializedObject gm)
    {
        var quest = Rect(root, "Quest", 40, 488, 1000, 100);
        Sliced(quest, "UI/quest");
        Simple(Rect(quest, "Icon", 36, 26, 48, 48), "UI/icon_scroll");
        TMP_Text text = Text(Rect(quest, "Text", 100, 0, 860, 100), "퀘스트", 36, QuestColor, TextAlignmentOptions.Left);
        Fit(text);
        Set(gm, "questRoot", quest.gameObject);
        Set(gm, "questText", text);
    }

    // 제목판 y620 + 오른쪽 badge 버튼(스킵 / AI 전투 리포트)
    private static void BuildTitle(RectTransform root, SerializedObject view, SerializedObject sim, SerializedObject gm)
    {
        var title = Rect(root, "Title", 280, 620, 520, 104);
        Simple(title, "UI/title");
        Set(view, "titleText", Fit(Text(Stretch(title, "Text", 40, 0, 40, 0), "마을", 40, NameColor, TextAlignmentOptions.Center)));

        Set(sim, "skipButton", BadgeButton(Rect(root, "SkipButton", 820, 640, 220, 64), "스킵", 30, out _));
        Set(gm, "reportButton", BadgeButton(Rect(root, "ReportButton", 820, 640, 220, 64), "AI 전투 리포트", 26, out _));
    }

    // 무대 x40 y732 w1000 h676. 겹치는 순서: 배경 → 그늘 → 그림자 → 캐릭터 → 이름·HP → 효과 → 테두리 → 데미지 숫자
    // 캐릭터·이름·효과의 위치와 크기는 실행 중에 SceneView.Layout이 맞춤
    private static void BuildStage(RectTransform root, SerializedObject view, SerializedObject gm)
    {
        var stage = Rect(root, "Stage", 40, 732, 1000, 676);
        Set(view, "stageRoot", stage.gameObject);

        // 그림 영역(36 안쪽 928x604) 밖은 자름. 좌표는 무대 기준 그대로
        var area = Stretch(stage, "Area", 0, 0, 0, 0);
        area.gameObject.AddComponent<RectMask2D>().padding = new Vector4(36, 36, 36, 36);
        Set(view, "stageBackground", Simple(Rect(area, "Background", 36, 36, 928, 604), "Art/stage_town"));
        Simple(Rect(area, "Shade", 36, 36, 928, 604), "UI/stage_shade");

        Set(view, "playerCard.shadow", Simple(OnStage(area, "PlayerShadow", 500, 162, 240, 60, 0.5f), "UI/shadow"));
        // 적이 어두운 배경에 묻히지 않게 하는 빛. glow = shadow와 같은 모양의 흰색(shadow는 검은색이라 색을 곱해도 검음)
        Image glow = Simple(OnStage(area, "EnemyGlow", 740, 300, 420, 300, 0.5f), "UI/glow");
        glow.color = new Color(1f, 1f, 1f, 0.2f);
        Set(view, "enemyCard.glow", glow);
        Set(view, "enemyCard.shadow", Simple(OnStage(area, "EnemyShadow", 740, 162, 340, 60, 0.5f), "UI/shadow"));
        Image enemy = Simple(OnStage(area, "Enemy", 740, 150, 570, 428, 0f), "Art/wolf_idle");
        Image player = Simple(OnStage(area, "Player", 500, 150, 640, 480, 0f), "Art/player_idle");
        Set(view, "enemyCard.character", enemy);
        Set(view, "playerCard.character", player);

        // 캐릭터와 그 아래 이름을 누르는 투명 버튼. 캐릭터의 자식이라 자리를 따라감
        var hit = Stretch(player.transform, "InfoButton", 60, -110, 60, 0);
        var hitImage = hit.gameObject.AddComponent<Image>();
        hitImage.color = Color.clear;
        var infoButton = hit.gameObject.AddComponent<Button>();
        infoButton.transition = Selectable.Transition.None;
        infoButton.targetGraphic = hitImage;
        Set(gm, "playerCardButton", infoButton);

        BuildNameAndHp(stage, view, "playerCard", "Player", 270, "나그네 Lv.1");
        BuildNameAndHp(stage, view, "enemyCard", "Enemy", 730, "검은늑대 Lv.1");
        BuildFx(stage, view, "playerCard", "PlayerFx", 500);
        BuildFx(stage, view, "enemyCard", "EnemyFx", 740);
        Simple(Stretch(stage, "Frame", 0, 0, 0, 0), "UI/stage_frame");
        BuildDamage(stage, view, "playerCard", "PlayerDamage", 500);
        BuildDamage(stage, view, "enemyCard", "EnemyDamage", 740);
    }

    // 이름 y512, HP 바 y564 w380
    private static void BuildNameAndHp(RectTransform stage, SerializedObject view, string field, string name, float centerX, string label)
    {
        Set(view, field + ".nameText", Fit(Text(OnStage(stage, name + "Name", centerX, 138, 400, 52, 0.5f), label, 38, NameColor, TextAlignmentOptions.Center)));
        Image fill = Bar(stage, name + "HpBar", centerX - 190, 564, 380, HpColor, out TMP_Text hpText);
        Set(view, field + ".hpBar", fill.transform.parent.gameObject);
        Set(view, field + ".hpFill", fill);
        Set(view, field + ".hpText", hpText);
    }

    private static void BuildFx(RectTransform stage, SerializedObject view, string field, string name, float x)
    {
        Image fx = Simple(OnStage(stage, name, x, 350, 300, 300, 0.5f), "UI/fx_hit");
        fx.SetNativeSize();
        fx.gameObject.SetActive(false);
        Set(view, field + ".fx", fx);
    }

    private static void BuildDamage(RectTransform stage, SerializedObject view, string field, string name, float x)
    {
        TMP_Text damage = Text(OnStage(stage, name, x, 460, 420, 150, 0.5f), "-0", 72, Color.white, TextAlignmentOptions.Center);
        damage.gameObject.SetActive(false);
        Set(view, field + ".damageText", damage);
    }

    // 목록 패널(장터·아레나·지역): 무대 자리(y732 h676, 폭 1000). Rows는 아레나 줄
    private static void BuildShop(RectTransform root, SerializedObject gm)
    {
        const float rowH = 84f, rowsW = 912f;
        var shop = Rect(root, "Shop", 40, 732, 1000, 676);
        Sliced(shop, "UI/panel");

        var rows = Rect(shop, "Rows", 44, 44, rowsW, rowH * 7);
        var layout = rows.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        layout.spacing = 0;

        // 줄: 이름(32)·effect(24) 왼쪽부터 | 구입 버튼 210
        // 아레나에서만 보이는 머리글과 탭 3개(상대/랭킹/전적). 아레나에서는 줄 영역이 y168, 66 x 7로 내려감
        // 아레나 배치: 시즌 y28 h36 / 머리글 y66 h44 / 탭 y114 h56 / 줄 y178 60x7 / 지난주 1위 y604 h36
        TMP_Text season = Fit(Text(Rect(shop, "ArenaSeason", 44, 28, rowsW, 36), "시즌 12.21 ~ 12.27 · 4일 남음", 26, TextColor, TextAlignmentOptions.Center));
        season.gameObject.SetActive(false);
        Set(gm, "arenaSeason", season);
        TMP_Text winner = Fit(Text(Rect(shop, "ArenaLastWinner", 44, 604, rowsW, 36), "지난주 1위: -", 28, GoldColor, TextAlignmentOptions.Center));
        winner.gameObject.SetActive(false);
        Set(gm, "arenaLastWinner", winner);
        Set(gm, "arenaHeader", Fit(Text(Rect(shop, "ArenaHeader", 44, 66, rowsW, 44), "레이팅 1000 · 남은 도전 5/5", 32, NameColor, TextAlignmentOptions.Center)));
        SerializedProperty tabs = gm.FindProperty("arenaTabs");
        tabs.arraySize = 3;
        string[] tabNames = { "상대", "랭킹", "전적" };
        const float tabGap = 12f, tabW = (rowsW - tabGap * 2) / 3f;
        for (int i = 0; i < 3; i++)
        {
            Button tab = BadgeButton(Rect(shop, "ArenaTab" + i, 44 + i * (tabW + tabGap), 114, tabW, 56), tabNames[i], 30, out _);
            tab.gameObject.SetActive(false);
            Set(gm, "arenaTabs.Array.data[" + i + "]", tab);
        }
        ((RectTransform)shop.Find("ArenaHeader")).gameObject.SetActive(false);

        var row = Rect(rows, "ItemTemplate", 0, 0, rowsW, rowH);
        Fit(Text(Rect(row, "Name", 16, 4, rowsW - 210 - 32, 44), "물약", 32, TextColor, TextAlignmentOptions.Left));
        Fit(Text(Rect(row, "Effect", 16, 48, rowsW - 210 - 32, 32), "HP +50 회복 · 30G", 24, TextColor, TextAlignmentOptions.Left));
        var buy = Rect(row, "Buy", rowsW - 210, 8, 210, 68);
        ImageButton(buy, "UI/btn_gold");
        Fit(Text(Stretch(buy, "Label", 16, 8, 16, 8), "30G", 30, TextColor, TextAlignmentOptions.Center));
        row.gameObject.SetActive(false);

        Set(gm, "shopRoot", shop.gameObject);
        Set(gm, "shopContainer", rows);
        Set(gm, "shopRowTemplate", row.gameObject);
        BuildMapList(shop, gm);
        BuildMarket(shop, gm);
        shop.gameObject.SetActive(false);
    }

    // 지역 고르기 (Docs/MAP_GUIDE.md): 목록 패널 안의 스크롤 912x588, 한 줄 160. 상점·아레나의 Rows와 따로 둠
    private static void BuildMapList(RectTransform shop, SerializedObject gm)
    {
        const float w = 912f, h = 588f, rowH = 160f;
        var list = Rect(shop, "MapList", 44, 44, w, h);
        ScrollRect scroll = ScrollArea(list, 0, 0, w, h);

        AddScrollbar(list, scroll, h);

        // 그림과 글자는 raycast를 받지 않고 버튼은 끌기를 처리하지 않으므로, 어디서 끌어도 ScrollRect가 받음
        var row = Rect(scroll.content, "MapTemplate", 0, 0, w, rowH);
        var border = Rect(row, "ArtBorder", 2, 8, 218, 144).gameObject.AddComponent<Image>(); // 그림 둘레 2px
        border.color = Hex("#B0803E");
        border.raycastTarget = false;
        Simple(Rect(row, "Art", 4, 10, 214, 140), "Art/stage_grassland");
        Fit(Text(Rect(row, "Name", 242, 10, 442, 56), "초원 길목", 44, TextColor, TextAlignmentOptions.Left));
        Fit(Text(Rect(row, "Info", 242, 64, 442, 42), "몬스터 Lv.1 · 강적 15%", 30, TextColor, TextAlignmentOptions.Left));
        Fit(Text(Rect(row, "Reward", 242, 105, 442, 42), "승리 30G", 30, GoldColor, TextAlignmentOptions.Left));
        var go = Rect(row, "Go", 696, (rowH - 116f) / 2f, 190, 116);
        ImageButton(go, "UI/btn_green");
        Fit(Text(Stretch(go, "Label", 12, 8, 12, 8), "출발", 40, TextColor, TextAlignmentOptions.Center));
        row.gameObject.SetActive(false);

        Set(gm, "mapScroll", scroll);
        Set(gm, "mapRowTemplate", row.gameObject);
        list.gameObject.SetActive(false);
    }

    /// <summary>목록 오른쪽 스크롤바 (지역 목록과 장터 상점 탭).</summary>
    private static void AddScrollbar(RectTransform list, ScrollRect scroll, float h)
    {
        var bar = Rect(list, "Scrollbar", 900, 0, 8, h);
        bar.gameObject.AddComponent<Image>().color = Hex("#283446");
        var handle = Stretch(bar, "Handle", 0, 0, 0, 0);
        var handleImage = handle.gameObject.AddComponent<Image>();
        handleImage.color = Hex("#D6AA5C");
        var scrollbar = bar.gameObject.AddComponent<Scrollbar>();
        scrollbar.transition = Selectable.Transition.None;
        scrollbar.targetGraphic = handleImage;
        scrollbar.handleRect = handle;
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scroll.verticalScrollbar = scrollbar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
    }

    // 장터 (Docs/MARKET_GUIDE.md): 탭 2개 + 목록 영역 (44,134) 912x500. 상점 탭은 스크롤, 대장간 탭은 칸 2개
    private static void BuildMarket(RectTransform shop, SerializedObject gm)
    {
        const float w = 912f, h = 500f, rowH = 120f;
        string[] tabNames = { "상점", "대장간" };
        gm.FindProperty("marketTabs").arraySize = tabNames.Length;
        for (int i = 0; i < tabNames.Length; i++)
        {
            var tab = Rect(shop, "MarketTab" + i, 44 + i * 466, 40, 446, 76);
            Set(gm, "marketTabs.Array.data[" + i + "]", ImageButton(tab, i == 0 ? "UI/btn_blue" : "UI/btn_gray"));
            Fit(Text(Stretch(tab, "Label", 16, 4, 16, 4), tabNames[i], 36, TextColor, TextAlignmentOptions.Center));
            tab.gameObject.SetActive(false);
        }

        var list = Rect(shop, "MarketList", 44, 134, w, h);
        ScrollRect scroll = ScrollArea(list, 0, 0, w, h);
        AddScrollbar(list, scroll, h);
        var row = Rect(scroll.content, "MarketTemplate", 0, 0, w, rowH);
        Fit(Text(Rect(row, "Name", 8, 10, 660, 56), "물약", 42, TextColor, TextAlignmentOptions.Left));
        Fit(Text(Rect(row, "Effect", 8, 67, 660, 42), "HP +50 · 보유 2개", 30, TextColor, TextAlignmentOptions.Left));
        var buy = Rect(row, "Buy", 690, (rowH - 92f) / 2f, 190, 92);
        ImageButton(buy, "UI/btn_gold");
        Fit(Text(Stretch(buy, "Label", 12, 8, 12, 8), "30G", 34, TextColor, TextAlignmentOptions.Center));
        Box(Rect(row, "Line", 8, rowH - 2f, 872, 2), Hex("#354764"), false);
        row.gameObject.SetActive(false);
        list.gameObject.SetActive(false);

        var smith = Rect(shop, "Smith", 44, 134, w, h);
        var slot = Rect(smith, "SmithTemplate", 0, 0, 900, 232);
        Box(slot, Hex("#5E4C30"), true);
        Box(Stretch(slot, "Fill", 2, 2, 2, 2), Hex("#121E32"), true);
        Fit(Text(Rect(slot, "Name", 28, 14, 630, 60), "강철검 +3 → +4", 44, TextColor, TextAlignmentOptions.Left));
        Fit(Text(Rect(slot, "Effect", 28, 80, 630, 44), "공격 +15 → 17", 32, TextColor, TextAlignmentOptions.Left));
        var steps = Rect(slot, "Steps", 28, 159, 608, 28);
        for (int i = 0; i < 10; i++)
        {
            var step = Rect(steps, "Step" + i, i * 62, 0, 50, 28);
            Box(step, Hex("#7D663E"), true);
            Box(Stretch(step, "Fill", 2, 2, 2, 2), Hex("#28364E"), true);
        }
        var up = Rect(slot, "Up", 674, 51, 200, 130);
        ImageButton(up, "UI/btn_red");
        Fit(Text(Stretch(up, "Label", 12, 58, 12, 16), "강화", 38, TextColor, TextAlignmentOptions.Center));
        Fit(Text(Stretch(up, "Price", 12, 16, 12, 74), "340G", 28, TextColor, TextAlignmentOptions.Center));
        Box(Stretch(slot, "Flash", 0, 0, 0, 0), Color.clear, true); // 강화 결과: GameStateManager가 잠깐 밝힘
        slot.gameObject.SetActive(false);
        smith.gameObject.SetActive(false);

        Set(gm, "marketScroll", scroll);
        Set(gm, "marketRowTemplate", row.gameObject);
        Set(gm, "smithRoot", smith);
        Set(gm, "smithSlotTemplate", slot.gameObject);
    }

    /// <summary>단색 상자. rounded면 Unity 기본 둥근 스프라이트를 씀.</summary>
    private static void Box(RectTransform rt, Color color, bool rounded)
    {
        var image = rt.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        if (!rounded) return;
        image.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        image.type = Image.Type.Sliced;
    }

    // 로그 y1434 h280: 스크롤
    private static void BuildLog(RectTransform root, SerializedObject sim)
    {
        var log = Rect(root, "Log", 40, 1434, 1000, 280);
        Sliced(log, "UI/panel");
        float viewportH = LogLineHeight * LogVisibleLines;
        ScrollRect scroll = ScrollArea(log, 44, (280f - viewportH) / 2f, 912, viewportH);
        RectTransform content = scroll.content;
        // 높이는 SimulationPlayer가 (줄 수 x 줄 높이)로 맞춤: 맨 아래로 스크롤해도 윗줄이 반만 보이지 않음
        TMP_Text text = Text(content, "", 28, TextColor, TextAlignmentOptions.TopLeft);
        text.textWrappingMode = TextWrappingModes.Normal;
        text.lineSpacing = 0;
        sim.FindProperty("lineHeight").floatValue = LogLineHeight;

        Set(sim, "logText", text);
        Set(sim, "logScroll", scroll);
    }

    // 버튼 y1752 h134: nextActions 개수만큼 같은 폭
    private static void BuildActions(RectTransform root, SerializedObject gm)
    {
        var bar = Rect(root, "Actions", 40, 1752, 1000, 134);
        var layout = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 20;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = true;

        var template = NewRect(bar, "ActionTemplate");
        Button button = ImageButton(template, "UI/btn_green");
        // 글자 영역: 안쪽 좌우 20, 위아래 14 (높이 106 = label 62 + 간격 4 + hint 40)
        Fit(Text(Stretch(template, "Label", ButtonPadX, ButtonPadY + 44, ButtonPadX, ButtonPadY), "탐색", 40, TextColor, TextAlignmentOptions.Center), 26f);
        Fit(Text(Stretch(template, "Hint", ButtonPadX, ButtonPadY, ButtonPadX, ButtonPadY + 66), "기력 -10", 24, TextColor, TextAlignmentOptions.Center), 18f);
        template.gameObject.SetActive(false);

        Set(gm, "actionContainer", bar);
        Set(gm, "actionButtonTemplate", button);
    }

    // 능력치 팝업 (panel)
    private static void BuildStatPopup(RectTransform root, SerializedObject gm)
    {
        var popup = Stretch(root, "StatPopup", 0, 0, 0, 0);
        var dim = popup.gameObject.AddComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.65f); // 뒤 버튼 클릭 막기

        var panel = Rect(popup, "Panel", 110, 560, 860, 800);
        Sliced(panel, "UI/panel");
        Text(Rect(panel, "Title", 0, 48, 860, 64), "능력치", 46, NameColor, TextAlignmentOptions.Center);
        Set(gm, "statLeftText", Text(Rect(panel, "Left", 0, 114, 860, 44), "남은 포인트 0", 32, GoldColor, TextAlignmentOptions.Center));

        SerializedProperty rows = gm.FindProperty("statRows");
        rows.arraySize = 3;
        string[] names = { "Atk", "Def", "MaxHp" };
        for (int i = 0; i < 3; i++)
        {
            float y = 184 + i * 146;
            string prefix = "statRows.Array.data[" + i + "].";
            Set(gm, prefix + "label", Text(Rect(panel, names[i] + "Label", 70, y, 440, 124), "공격력", 34, TextColor, TextAlignmentOptions.Left));
            Set(gm, prefix + "minus", BadgeButton(Rect(panel, names[i] + "Minus", 520, y + 22, 90, 80), "-", 44, out _));
            Set(gm, prefix + "count", Text(Rect(panel, names[i] + "Count", 616, y + 22, 88, 80), "0", 40, TextColor, TextAlignmentOptions.Center));
            Set(gm, prefix + "plus", BadgeButton(Rect(panel, names[i] + "Plus", 710, y + 22, 90, 80), "+", 44, out _));
        }

        var confirm = Rect(panel, "Confirm", 70, 640, 350, 112);
        Set(gm, "statConfirmButton", ImageButton(confirm, "UI/btn_gold"));
        Text(Stretch(confirm, "Label", 10, 10, 10, 10), "이대로 올리기", 38, TextColor, TextAlignmentOptions.Center);

        var cancel = Rect(panel, "Cancel", 440, 640, 350, 112);
        Set(gm, "statCancelButton", ImageButton(cancel, "UI/btn_gray"));
        Text(Stretch(cancel, "Label", 10, 10, 10, 10), "돌아가기", 38, TextColor, TextAlignmentOptions.Center);

        Set(gm, "statPopup", popup.gameObject);
        popup.gameObject.SetActive(false);
    }

    // 내 정보 창 (panel). 뒤쪽 클릭은 어두운 배경이 막음
    private static void BuildInfoPopup(RectTransform root, SerializedObject gm)
    {
        var popup = Stretch(root, "InfoPopup", 0, 0, 0, 0);
        popup.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.65f);

        var panel = Rect(popup, "Panel", 110, 560, 860, 800);
        Sliced(panel, "UI/panel");
        Set(gm, "infoTitle", Fit(Text(Rect(panel, "Title", 60, 48, 740, 64), "나그네 Lv.1", 44, NameColor, TextAlignmentOptions.Center)));

        SerializedProperty lines = gm.FindProperty("infoLines");
        lines.arraySize = 5;
        string[] names = { "Weapon", "Armor", "AtkDef", "MaxHp", "Potions" };
        for (int i = 0; i < 5; i++)
            Set(gm, "infoLines.Array.data[" + i + "]", Fit(Text(Rect(panel, names[i], 70, 140 + i * 84, 720, 64), "-", 36, TextColor, TextAlignmentOptions.Left)));

        var close = Rect(panel, "Close", 255, 640, 350, 112);
        Set(gm, "infoCloseButton", ImageButton(close, "UI/btn_gray"));
        Text(Stretch(close, "Label", 10, 10, 10, 10), "닫기", 38, TextColor, TextAlignmentOptions.Center);

        Set(gm, "infoPopup", popup.gameObject);
        popup.gameObject.SetActive(false);
    }

    // 사건 창 (Docs/EVENT_GUIDE.md 3번). 종이 x40 y160 w1000 h1600, 안쪽 좌표는 종이 기준
    private static void BuildEventPopup(RectTransform root, SerializedObject gm)
    {
        Color brown = Hex("#6E4A28");
        var popup = Stretch(root, "EventPopup", 0, 0, 0, 0);

        // 화면 비율이 달라도 Root 바깥까지 덮도록 넉넉히 넓힘. 뒤쪽 클릭 막기
        var dim = Stretch(popup, "Dim", -2000, -2000, -2000, -2000).gameObject.AddComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.72f);
        Set(gm, "eventDim", dim);

        var paper = Rect(popup, "Paper", 40, 160, 1000, 1600);
        paper.pivot = new Vector2(0.5f, 0.5f); // 가운데를 기준으로 커지게
        paper.anchoredPosition = new Vector2(40 + 500, -(160 + 800));
        Simple(paper, "UI/event_paper");
        Set(gm, "eventPaper", paper.gameObject.AddComponent<CanvasGroup>());

        Set(gm, "eventDay", Fit(Text(Rect(paper, "Day", 70, 60, 220, 48), "1일차", 28, brown, TextAlignmentOptions.Left)));
        Fit(Text(Rect(paper, "Header", 300, 50, 400, 64), "떠도는 소식", 46, Hex("#4A2A12"), TextAlignmentOptions.Center));
        Set(gm, "eventPlace", Fit(Text(Rect(paper, "Place", 710, 60, 220, 48), "초원 길목", 28, brown, TextAlignmentOptions.Right)));
        Set(gm, "eventArt", Simple(Rect(paper, "Art", 64, 175, 872, 568), "Art/stage_grassland"));
        Set(gm, "eventTitle", Fit(Text(Rect(paper, "Title", 70, 770, 860, 76), "사건", 56, Hex("#40200C"), TextAlignmentOptions.Center)));
        TMP_Text story = Fit(Text(Rect(paper, "Story", 75, 895, 850, 180), "이야기", 35, Hex("#482F1C"), TextAlignmentOptions.Top), 28f);
        story.textWrappingMode = TextWrappingModes.Normal;
        story.lineSpacing = 25;
        Set(gm, "eventStory", story);
        Set(gm, "eventAsk", Fit(Text(Rect(paper, "Ask", 75, 1070, 850, 60), "질문", 40, Hex("#962818"), TextAlignmentOptions.Center)));

        string[] sprites = { "UI/btn_red", "UI/btn_green", "UI/btn_orange" };
        gm.FindProperty("eventButtons").arraySize = sprites.Length;
        for (int i = 0; i < sprites.Length; i++)
        {
            var choice = Rect(paper, "Choice" + (i + 1), 70, 1172 + i * 130, 860, 116);
            Button button = ImageButton(choice, sprites[i]);
            ColorBlock colors = button.colors;
            colors.disabledColor = new Color(0.78f, 0.78f, 0.78f, 1f); // 잠겨도 종이가 비치지 않게
            button.colors = colors;
            Fit(Text(Stretch(choice, "Label", 50, 0, 370, 0), "선택", 40, TextColor, TextAlignmentOptions.Left));
            Fit(Text(Stretch(choice, "Hint", 500, 0, 50, 0), "설명", 29, TextColor, TextAlignmentOptions.Right));
            Set(gm, "eventButtons.Array.data[" + i + "]", button);
        }

        Set(gm, "eventPopup", popup.gameObject);
        popup.gameObject.SetActive(false);
    }

    /* ---------- 4. 빌드 목록 ---------- */

    private static void RegisterScene()
    {
        List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
        scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true)); // 첫 장면으로 실행
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    /* ---------- UI 도우미 ---------- */

    private static RectTransform NewRect(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform)) { layer = uiLayer };
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    /// <summary>부모의 위 왼쪽 기준 x, y(아래로 +), 폭, 높이.</summary>
    private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
    {
        var rt = NewRect(parent, name);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
        return rt;
    }

    /// <summary>부모를 채우고 안쪽 여백(왼, 아래, 오른, 위)을 둠.</summary>
    private static RectTransform Stretch(Transform parent, string name, float left, float bottom, float right, float top)
    {
        var rt = NewRect(parent, name);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-right, -top);
        return rt;
    }

    /// <summary>무대 왼쪽 아래 기준 x(가운데), y. pivotY 0이면 y가 상자 아래, 0.5면 상자 가운데.</summary>
    private static RectTransform OnStage(Transform parent, string name, float x, float y, float w, float h, float pivotY)
    {
        var rt = NewRect(parent, name);
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, pivotY);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(w, h);
        return rt;
    }

    /// <summary>세로 스크롤: owner에 ScrollRect, 그 안에 Viewport(RectMask2D)와 Content. Content 높이는 쓰는 쪽에서 맞춤.</summary>
    private static ScrollRect ScrollArea(RectTransform owner, float x, float y, float w, float h)
    {
        var scroll = owner.gameObject.AddComponent<ScrollRect>();
        var viewport = Rect(owner, "Viewport", x, y, w, h);
        viewport.gameObject.AddComponent<RectMask2D>();
        var hitArea = viewport.gameObject.AddComponent<Image>();
        hitArea.color = Color.clear; // 드래그를 받기 위한 투명 영역

        var content = NewRect(viewport, "Content");
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.sizeDelta = Vector2.zero;

        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 30;
        return scroll;
    }

    private static Sprite LoadSprite(string path)
    {
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(ResourcesRoot + path + ".png");
        if (sprite == null) Debug.LogWarning("[RpgSceneBuilder] 스프라이트 없음: " + path);
        return sprite;
    }

    private static Image Simple(RectTransform rt, string sprite)
    {
        var image = rt.gameObject.AddComponent<Image>();
        image.sprite = LoadSprite(sprite);
        image.type = Image.Type.Simple;
        image.raycastTarget = false;
        return image;
    }

    private static Image Sliced(RectTransform rt, string sprite)
    {
        var image = rt.gameObject.AddComponent<Image>();
        image.sprite = LoadSprite(sprite);
        image.type = Image.Type.Sliced;
        image.raycastTarget = false;
        return image;
    }

    private static Button ImageButton(RectTransform rt, string sprite)
    {
        Image image = Sliced(rt, sprite);
        image.raycastTarget = true;
        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        return button;
    }

    private static Button BadgeButton(RectTransform rt, string label, float size, out TMP_Text text)
    {
        Button button = ImageButton(rt, "UI/badge");
        text = Fit(Text(Stretch(rt, "Label", 8, 0, 8, 0), label, size, TextColor, TextAlignmentOptions.Center));
        return button;
    }

    /// <summary>bar_frame(높이 48) 위에 bar_fill(안쪽 여백 좌우 24, 위아래 10, Filled Horizontal), 숫자는 가운데.</summary>
    private static Image Bar(Transform parent, string name, float x, float y, float width, Color color, out TMP_Text value)
    {
        var frame = Rect(parent, name, x, y, width, 48);
        Sliced(frame, "UI/bar_frame");
        var fillRt = Stretch(frame, "Fill", 24, 10, 24, 10);
        Image fill = Simple(fillRt, "UI/bar_fill");
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Horizontal;
        fill.fillOrigin = (int)Image.OriginHorizontal.Left;
        fill.fillAmount = 1f;
        fill.color = color;
        value = Fit(Text(Stretch(frame, "Value", 24, 0, 24, 0), "0 / 0", 28, TextColor, TextAlignmentOptions.Center));
        return fill;
    }

    private static TextMeshProUGUI Text(RectTransform rt, string text, float size, Color color, TextAlignmentOptions align)
    {
        var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.text = text;
        tmp.fontSize = size;
        tmp.color = color;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.raycastTarget = false;
        return tmp;
    }

    /// <summary>한 줄, 칸을 넘으면 Auto Size(지금 크기 → min)로 줄이고 그래도 넘치면 말줄임.</summary>
    private static TMP_Text Fit(TMP_Text text, float min = 18f)
    {
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.fontSizeMax = text.fontSize;
        text.fontSizeMin = min;
        text.enableAutoSizing = true;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }

    private static void Set(SerializedObject so, string path, Object value)
    {
        SerializedProperty property = so.FindProperty(path);
        if (property == null)
        {
            Debug.LogError("[RpgSceneBuilder] " + so.targetObject.GetType().Name + "에 필드가 없습니다: " + path);
            return;
        }
        property.objectReferenceValue = value;
    }

    private static Color Hex(string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out Color c);
        return c;
    }
}
