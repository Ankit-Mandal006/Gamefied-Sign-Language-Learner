#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SignLanguageLearner.Duolingo;
using SignLanguageLearner.Hand3D;
using SignLanguageLearner.HandTracking;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SignLanguageLearner.EditorTools
{
    /// <summary>
    /// One-click generator that converts the procedural SignLingo UI into real editable Unity Prefabs,
    /// ScriptableObject Lesson assets, and separate Unity Scenes (Home, Dictionary, + 12 Level scenes).
    /// Run via: Tools > SignLingo > Build All Prefabs & Level Scenes
    /// </summary>
    public static class SignLingoSceneAndPrefabBuilder
    {
        private const string SpritesDir = "Assets/Sprites/SignLingo";
        private const string PrefabsDir = "Assets/Prefabs/SignLingo";
        private const string DataDir = "Assets/Data/Levels";
        private const string ScenesDir = "Assets/Scenes";
        private const string LevelsScenesDir = "Assets/Scenes/Levels";

        private static Sprite _roundedSprite;
        private static Sprite _circleSprite;

        [MenuItem("Tools/SignLingo/Build All Prefabs & Level Scenes", priority = 10)]
        public static void BuildAll()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            EnsureFolder(SpritesDir);
            EnsureFolder(PrefabsDir);
            EnsureFolder(DataDir);
            EnsureFolder(ScenesDir);
            EnsureFolder(LevelsScenesDir);

            // 1. Real Sprite assets on disk so Prefabs never lose their sprites
            GenerateSprites();

            // 2. ScriptableObject Lesson Data Assets + Catalog
            UnitCatalogAsset catalog = GenerateCurriculumAssets(out List<LessonDataAsset> lessonAssets);

            // 3. Real Editable Prefabs
            GameObject handRigPrefab = BuildHandTrackingRigPrefab();
            GameObject demoStagePrefab = BuildHand3DDemoStagePrefab();
            GameObject tactileBtnPrefab = BuildTactileButtonPrefab();
            GameObject unitBannerPrefab = BuildUnitBannerPrefab();
            GameObject lessonNodePrefab = BuildLessonNodePrefab();
            GameObject demoCardPrefab = BuildDemo3DCardPrefab();
            GameObject homeCanvasPrefab = BuildHomeCanvasPrefab();
            GameObject dictCanvasPrefab = BuildDictionaryCanvasPrefab();
            GameObject levelCanvasPrefab = BuildLevelCanvasPrefab(demoCardPrefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // 4. Separate Unity Scenes
            var buildScenes = new List<EditorBuildSettingsScene>();

            string homePath = $"{ScenesDir}/HomeScene.unity";
            CreateHomeScene(homePath, catalog, homeCanvasPrefab, unitBannerPrefab, lessonNodePrefab);
            buildScenes.Add(new EditorBuildSettingsScene(homePath, true));

            string dictPath = $"{ScenesDir}/DictionaryScene.unity";
            CreateDictionaryScene(dictPath, catalog, dictCanvasPrefab, demoStagePrefab, tactileBtnPrefab);
            buildScenes.Add(new EditorBuildSettingsScene(dictPath, true));

            for (int i = 0; i < lessonAssets.Count; i++)
            {
                var lesson = lessonAssets[i];
                string nextScene = (i + 1 < lessonAssets.Count) ? lessonAssets[i + 1].sceneName : string.Empty;
                string levelPath = $"{LevelsScenesDir}/{lesson.sceneName}.unity";
                CreateLevelScene(levelPath, lesson, catalog, nextScene, handRigPrefab, demoStagePrefab, levelCanvasPrefab);
                buildScenes.Add(new EditorBuildSettingsScene(levelPath, true));
            }

            SignTrainingSceneBuilder.CreateSceneAsset();
            buildScenes.Add(new EditorBuildSettingsScene(SignTrainingSceneBuilder.ScenePath, true));
            SignTrainingSceneBuilder.AddHomeButton();

            // Register the generated scenes in Build Settings
            EditorBuildSettings.scenes = buildScenes.ToArray();
            AssetDatabase.SaveAssets();

            // Open HomeScene so the user immediately sees the ready-to-play start screen
            EditorSceneManager.OpenScene(homePath, OpenSceneMode.Single);

            Debug.Log($"[SignLingo Builder] Done! Created 9 editable Prefabs in {PrefabsDir}, {lessonAssets.Count} Lesson assets in {DataDir}, and {buildScenes.Count} scenes added to Build Settings.");
            EditorUtility.DisplayDialog(
                "SignLingo Prefabs & Scenes Built",
                $"Successfully created:\n• 9 Prefabs in {PrefabsDir}\n• {lessonAssets.Count} Lesson Data Assets in {DataDir}\n• HomeScene, DictionaryScene, and {lessonAssets.Count} separate Level scenes\n\nAll {buildScenes.Count} scenes were added to File > Build Settings.",
                "Awesome!");
        }

        // ------------------------------------------------------------------
        // 1. Sprite Assets
        // ------------------------------------------------------------------

        private static void GenerateSprites()
        {
            string roundedPath = $"{SpritesDir}/RoundedPanel.png";
            SaveRoundedRectPng(roundedPath, 64, 18);
            ConfigureSpriteImporter(roundedPath, new Vector4(20, 20, 20, 20));
            _roundedSprite = AssetDatabase.LoadAssetAtPath<Sprite>(roundedPath);

            string circlePath = $"{SpritesDir}/Circle.png";
            SaveCirclePng(circlePath, 128);
            ConfigureSpriteImporter(circlePath, Vector4.zero);
            _circleSprite = AssetDatabase.LoadAssetAtPath<Sprite>(circlePath);
        }

        private static void SaveRoundedRectPng(string assetPath, int size, int r)
        {
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x < r ? r - x : (x > size - 1 - r ? x - (size - 1 - r) : 0f);
                    float dy = y < r ? r - y : (y > size - 1 - r ? y - (size - 1 - r) : 0f);
                    float alpha = (dx == 0f || dy == 0f) ? 1f : Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        }

        private static void SaveCirclePng(string assetPath, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            float half = (size - 1) * 0.5f;
            float r = half - 1.5f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float alpha = Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        }

        private static void ConfigureSpriteImporter(string assetPath, Vector4 border)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = border;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.SaveAndReimport();
        }

        // ------------------------------------------------------------------
        // 2. ScriptableObject Lesson Assets
        // ------------------------------------------------------------------

        private static UnitCatalogAsset GenerateCurriculumAssets(out List<LessonDataAsset> createdLessons)
        {
            createdLessons = new List<LessonDataAsset>();
            var units = DefaultCurriculum.Build();
            int levelNum = 1;

            for (int u = 0; u < units.Count; u++)
            {
                var unit = units[u];
                for (int l = 0; l < unit.lessons.Count; l++)
                {
                    var lesson = unit.lessons[l];
                    string cleanTitle = Regex.Replace(lesson.title, @"[^A-Za-z0-9]", "");
                    string sceneName = $"Level{levelNum:00}_{cleanTitle}";
                    string assetPath = $"{DataDir}/Lesson_{levelNum:00}_{cleanTitle}.asset";

                    var asset = AssetDatabase.LoadAssetAtPath<LessonDataAsset>(assetPath);
                    if (asset == null)
                    {
                        asset = ScriptableObject.CreateInstance<LessonDataAsset>();
                        AssetDatabase.CreateAsset(asset, assetPath);
                    }

                    asset.id = lesson.id;
                    asset.sceneName = sceneName;
                    asset.unitIndex = unit.index;
                    asset.unitTitle = unit.title;
                    asset.unitDescription = unit.description;
                    asset.accentColor = unit.accentColor;
                    asset.accentLipColor = unit.accentLipColor;
                    asset.title = lesson.title;
                    asset.subtitle = lesson.subtitle;
                    asset.xpReward = lesson.xpReward;
                    asset.focusSigns = lesson.focusSigns;
                    asset.exercises = lesson.exercises;

                    EditorUtility.SetDirty(asset);
                    createdLessons.Add(asset);
                    levelNum++;
                }
            }

            string catalogPath = $"{DataDir}/SignLingoCatalog.asset";
            var catalog = AssetDatabase.LoadAssetAtPath<UnitCatalogAsset>(catalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<UnitCatalogAsset>();
                AssetDatabase.CreateAsset(catalog, catalogPath);
            }

            catalog.homeSceneName = "HomeScene";
            catalog.dictionarySceneName = "DictionaryScene";
            catalog.lessons = createdLessons;
            EditorUtility.SetDirty(catalog);

            return catalog;
        }

        // ------------------------------------------------------------------
        // 3. Prefab Builders
        // ------------------------------------------------------------------

        private static GameObject BuildHandTrackingRigPrefab()
        {
            var root = new GameObject("HandTrackingRig");
            root.AddComponent<HandTrackerService>();
            root.AddComponent<GestureRecognizer>();
            var dyn = root.AddComponent<DynamicGestureRecognizer>();

            var dso = new SerializedObject(dyn);
            dso.FindProperty("_samplesFileName").stringValue = "curriculum_sign_samples.json";
            dso.FindProperty("_fallbackSamplesFileName").stringValue = "dynamic_sign_samples.json";
            dso.FindProperty("_windowSize").intValue = 20;
            dso.FindProperty("_minFramesToEvaluate").intValue = 8;
            dso.FindProperty("_minConfidenceThreshold").floatValue = 0.45f;
            dso.FindProperty("_distanceSensitivity").floatValue = 2.8f;
            dso.FindProperty("_minWinnerMargin").floatValue = 0.045f;
            dso.FindProperty("_velocityWeight").floatValue = 0.45f;
            dso.FindProperty("_evaluationIntervalSeconds").floatValue = 0.16f;
            dso.FindProperty("_liveSmoothingAlpha").floatValue = 0.45f;
            dso.FindProperty("_zAxisWeight").floatValue = 0.30f;
            dso.ApplyModifiedProperties();

            var gso = new SerializedObject(root.GetComponent<GestureRecognizer>());
            gso.FindProperty("_handTrackerService").objectReferenceValue = root.GetComponent<HandTrackerService>();
            gso.ApplyModifiedProperties();

            dso = new SerializedObject(dyn);
            dso.FindProperty("_handTrackerService").objectReferenceValue = root.GetComponent<HandTrackerService>();
            dso.ApplyModifiedProperties();

            return SaveAndDestroy(root, $"{PrefabsDir}/HandTrackingRig.prefab");
        }

        private static GameObject BuildHand3DDemoStagePrefab()
        {
            var root = new GameObject("Hand3DDemoStage");
            var player = root.AddComponent<Hand3DDemoPlayer>();
            root.AddComponent<DuolingoAudioFX>();

            var pso = new SerializedObject(player);
            pso.FindProperty("_loopDurationSeconds").floatValue = 2.0f;
            pso.FindProperty("_loopPauseSeconds").floatValue = 0.45f;
            pso.FindProperty("_mirrorHorizontally").boolValue = true;
            pso.FindProperty("_autoSway").boolValue = true;
            pso.ApplyModifiedProperties();

            return SaveAndDestroy(root, $"{PrefabsDir}/Hand3DDemoStage.prefab");
        }

        private static GameObject BuildTactileButtonPrefab()
        {
            var view = CreateTactileBtn("TactileButton", null, "Sign Word", DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 17f, 5f, false);
            var rt = view.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(170, 56);
            return SaveAndDestroy(view.gameObject, $"{PrefabsDir}/TactileButton.prefab");
        }

        private static GameObject BuildUnitBannerPrefab()
        {
            var img = CreateRoundedPanel("UnitBanner", null, DuolingoUITheme.Green);
            var brt = img.rectTransform;
            brt.anchorMin = new Vector2(0.5f, 1);
            brt.anchorMax = new Vector2(0.5f, 1);
            brt.pivot = new Vector2(0.5f, 1);
            brt.sizeDelta = new Vector2(680, 84);

            var uLabel = CreateTmp("UnitLabel", img.transform, "UNIT 1", 14, new Color(1, 1, 1, 0.85f), FontStyles.Bold, TextAlignmentOptions.Left);
            uLabel.rectTransform.anchorMin = new Vector2(0, 0.5f);
            uLabel.rectTransform.anchorMax = new Vector2(1, 1);
            uLabel.rectTransform.offsetMin = new Vector2(24, 0);
            uLabel.rectTransform.offsetMax = new Vector2(-24, -10);

            var uDesc = CreateTmp("UnitDesc", img.transform, "Unit Description", 24, Color.white, FontStyles.Bold, TextAlignmentOptions.Left);
            uDesc.rectTransform.anchorMin = new Vector2(0, 0);
            uDesc.rectTransform.anchorMax = new Vector2(1, 0.6f);
            uDesc.rectTransform.offsetMin = new Vector2(24, 10);
            uDesc.rectTransform.offsetMax = Vector2.zero;

            var view = img.gameObject.AddComponent<UnitBannerView>();
            view.background = img;
            view.unitLabel = uLabel;
            view.unitDescription = uDesc;

            return SaveAndDestroy(img.gameObject, $"{PrefabsDir}/UnitBanner.prefab");
        }

        private static GameObject BuildLessonNodePrefab()
        {
            var root = CreateRect("LessonNode", null);
            root.anchorMin = new Vector2(0.5f, 1);
            root.anchorMax = new Vector2(0.5f, 1);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(700, 110);

            var nodeBtn = CreateTactileBtn("NodeButton", root, "START", DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white, 18f, 9f, true);
            var nrt = nodeBtn.GetComponent<RectTransform>();
            nrt.anchorMin = new Vector2(0.5f, 0.5f);
            nrt.anchorMax = new Vector2(0.5f, 0.5f);
            nrt.pivot = new Vector2(0.5f, 0.5f);
            nrt.sizeDelta = new Vector2(102, 102);

            var capPanel = CreateRoundedPanel("CaptionPanel", root, DuolingoUITheme.Surface);
            var crt = capPanel.rectTransform;
            crt.anchorMin = new Vector2(0.5f, 0.5f);
            crt.anchorMax = new Vector2(0.5f, 0.5f);
            crt.pivot = new Vector2(0f, 0.5f);
            crt.sizeDelta = new Vector2(230, 62);

            var capTitle = CreateTmp("Title", capPanel.transform, "Lesson Title", 18, DuolingoUITheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Left);
            capTitle.rectTransform.anchorMin = new Vector2(0, 0.45f);
            capTitle.rectTransform.anchorMax = new Vector2(1, 1);
            capTitle.rectTransform.offsetMin = new Vector2(14, 0);
            capTitle.rectTransform.offsetMax = new Vector2(-10, -6);

            var capSub = CreateTmp("Subtitle", capPanel.transform, "Word1, Word2", 13, DuolingoUITheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.Left);
            capSub.rectTransform.anchorMin = new Vector2(0, 0);
            capSub.rectTransform.anchorMax = new Vector2(1, 0.52f);
            capSub.rectTransform.offsetMin = new Vector2(14, 6);
            capSub.rectTransform.offsetMax = new Vector2(-10, 0);

            var view = root.gameObject.AddComponent<LessonNodeView>();
            view.nodeButton = nodeBtn;
            view.captionPanel = crt;
            view.titleText = capTitle;
            view.subtitleText = capSub;

            return SaveAndDestroy(root.gameObject, $"{PrefabsDir}/LessonNode.prefab");
        }

        private static GameObject BuildDemo3DCardPrefab()
        {
            var card = CreateRoundedPanel("Demo3DCard", null, DuolingoUITheme.Surface);
            var cardRt = card.rectTransform;
            Stretch(cardRt);

            // Preview area with 1:1 AspectRatioFitter
            var previewContainer = CreateRect("PreviewContainer", cardRt);
            Stretch(previewContainer, 10, 10, 40, 58);
            var pcImg = previewContainer.gameObject.AddComponent<Image>();
            pcImg.color = new Color(0.07f, 0.13f, 0.17f, 1f);
            previewContainer.gameObject.AddComponent<RectMask2D>();
            var dragOrbit = previewContainer.gameObject.AddComponent<Hand3DDragOrbit>();

            var rawRect = CreateRect("Hand3DPreview", previewContainer);
            Stretch(rawRect);
            var arf = rawRect.gameObject.AddComponent<AspectRatioFitter>();
            arf.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            arf.aspectRatio = 1f;
            var rawImg = rawRect.gameObject.AddComponent<RawImage>();

            // Title top-left
            var wordTitle = CreateTmp("WordTitle", cardRt, "Hello", 22, Color.white, FontStyles.Bold, TextAlignmentOptions.Left);
            wordTitle.rectTransform.anchorMin = new Vector2(0, 1);
            wordTitle.rectTransform.anchorMax = new Vector2(0.68f, 1);
            wordTitle.rectTransform.pivot = new Vector2(0, 1);
            wordTitle.rectTransform.offsetMin = new Vector2(16, -38);
            wordTitle.rectTransform.offsetMax = new Vector2(0, -8);

            // Badge top-right
            var badge = CreateRoundedPanel("LoopBadge", cardRt, DuolingoUITheme.Blue);
            badge.rectTransform.anchorMin = new Vector2(1, 1);
            badge.rectTransform.anchorMax = new Vector2(1, 1);
            badge.rectTransform.pivot = new Vector2(1, 1);
            badge.rectTransform.anchoredPosition = new Vector2(-12, -9);
            badge.rectTransform.sizeDelta = new Vector2(104, 26);
            var badgeText = CreateTmp("Txt", badge.transform, "3D LOOP", 12, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(badgeText.rectTransform);

            // Drag hint
            var hint = CreateTmp("DragHint", cardRt, "Drag to rotate 3D", 12, new Color(1, 1, 1, 0.55f), FontStyles.Italic, TextAlignmentOptions.Right);
            hint.rectTransform.anchorMin = new Vector2(0.5f, 0);
            hint.rectTransform.anchorMax = new Vector2(1, 0);
            hint.rectTransform.pivot = new Vector2(1, 0);
            hint.rectTransform.anchoredPosition = new Vector2(-16, 60);
            hint.rectTransform.sizeDelta = new Vector2(160, 20);

            // Loop progress bar
            var loopTrack = CreateRoundedPanel("LoopTrack", cardRt, DuolingoUITheme.BgDark);
            loopTrack.rectTransform.anchorMin = new Vector2(0, 0);
            loopTrack.rectTransform.anchorMax = new Vector2(1, 0);
            loopTrack.rectTransform.offsetMin = new Vector2(14, 48);
            loopTrack.rectTransform.offsetMax = new Vector2(-14, 54);
            var loopFill = CreateRoundedPanel("LoopFill", loopTrack.transform, DuolingoUITheme.Blue);
            Stretch(loopFill.rectTransform);
            loopFill.type = Image.Type.Filled;
            loopFill.fillMethod = Image.FillMethod.Horizontal;
            loopFill.fillAmount = 0f;

            // Control pills row
            var controls = CreateRect("Controls", cardRt);
            controls.anchorMin = new Vector2(0, 0);
            controls.anchorMax = new Vector2(1, 0);
            controls.offsetMin = new Vector2(12, 8);
            controls.offsetMax = new Vector2(-12, 42);
            var hlg = controls.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            var slowBtn = CreateTactileBtn("SlowBtn", controls, "0.5x SLOW", DuolingoUITheme.SurfaceAlt, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 11f, 3f, false);
            var pauseBtn = CreateTactileBtn("PauseBtn", controls, "PAUSE", DuolingoUITheme.SurfaceAlt, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 11f, 3f, false);
            var mirrorBtn = CreateTactileBtn("MirrorBtn", controls, "MIRROR: ON", DuolingoUITheme.Blue, DuolingoUITheme.BlueLip, Color.white, 11f, 3f, false);
            var viewBtn = CreateTactileBtn("ViewAngleBtn", controls, "VIEW: 3/4", DuolingoUITheme.SurfaceAlt, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 11f, 3f, false);

            var cardUI = card.gameObject.AddComponent<Demo3DCardUI>();
            var so = new SerializedObject(cardUI);
            so.FindProperty("_previewImage").objectReferenceValue = rawImg;
            so.FindProperty("_dragOrbit").objectReferenceValue = dragOrbit;
            so.FindProperty("_wordTitle").objectReferenceValue = wordTitle;
            so.FindProperty("_badgeText").objectReferenceValue = badgeText;
            so.FindProperty("_loopFill").objectReferenceValue = loopFill;
            so.FindProperty("_slowBtn").objectReferenceValue = slowBtn.button;
            so.FindProperty("_slowBtnFace").objectReferenceValue = slowBtn.faceImage;
            so.FindProperty("_slowBtnText").objectReferenceValue = slowBtn.labelText;
            so.FindProperty("_pauseBtn").objectReferenceValue = pauseBtn.button;
            so.FindProperty("_pauseBtnText").objectReferenceValue = pauseBtn.labelText;
            so.FindProperty("_mirrorBtn").objectReferenceValue = mirrorBtn.button;
            so.FindProperty("_mirrorBtnFace").objectReferenceValue = mirrorBtn.faceImage;
            so.FindProperty("_mirrorBtnText").objectReferenceValue = mirrorBtn.labelText;
            so.FindProperty("_viewAngleBtn").objectReferenceValue = viewBtn.button;
            so.FindProperty("_viewAngleBtnText").objectReferenceValue = viewBtn.labelText;
            so.ApplyModifiedProperties();

            return SaveAndDestroy(card.gameObject, $"{PrefabsDir}/Demo3DCard.prefab");
        }

        private static GameObject BuildHomeCanvasPrefab()
        {
            var canvasObj = CreateCanvasRoot("HomeCanvas");
            var bg = CreateRect("Background", canvasObj.transform);
            Stretch(bg);
            bg.gameObject.AddComponent<Image>().color = DuolingoUITheme.BgDark;

            // Header bar
            var header = CreateRoundedPanel("TopBar", bg, DuolingoUITheme.SurfaceAlt);
            var hrt = header.rectTransform;
            hrt.anchorMin = new Vector2(0, 1);
            hrt.anchorMax = new Vector2(1, 1);
            hrt.pivot = new Vector2(0.5f, 1);
            hrt.sizeDelta = new Vector2(0, 78);

            var logo = CreateTmp("Logo", header.transform, "SignLingo", 30, DuolingoUITheme.Green, FontStyles.Bold, TextAlignmentOptions.Left);
            logo.rectTransform.anchorMin = new Vector2(0, 0);
            logo.rectTransform.anchorMax = new Vector2(0, 1);
            logo.rectTransform.pivot = new Vector2(0, 0.5f);
            logo.rectTransform.anchoredPosition = new Vector2(28, 0);
            logo.rectTransform.sizeDelta = new Vector2(220, 0);

            var statsRow = CreateRect("StatsRow", header.transform);
            statsRow.anchorMin = new Vector2(0.5f, 0.5f);
            statsRow.anchorMax = new Vector2(0.5f, 0.5f);
            statsRow.pivot = new Vector2(0.5f, 0.5f);
            statsRow.sizeDelta = new Vector2(520, 44);
            var hlg = statsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 14;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            var streakTxt = CreateStatPill(statsRow, "StreakPill", DuolingoUITheme.Orange, "STREAK  0");
            var xpTxt = CreateStatPill(statsRow, "XpPill", DuolingoUITheme.Gold, "XP  0");
            var heartsTxt = CreateStatPill(statsRow, "HeartsPill", DuolingoUITheme.Red, "HEARTS  5/5");

            var dictBtn = CreateTactileBtn("DictButton", header.transform, "3D SIGNS", DuolingoUITheme.Blue, DuolingoUITheme.BlueLip, Color.white, 16f, 4f, false);
            var drt = dictBtn.GetComponent<RectTransform>();
            drt.anchorMin = new Vector2(1, 0.5f);
            drt.anchorMax = new Vector2(1, 0.5f);
            drt.pivot = new Vector2(1, 0.5f);
            drt.anchoredPosition = new Vector2(-24, 0);
            drt.sizeDelta = new Vector2(148, 46);

            // Daily Goal strip
            var goalBar = CreateRoundedPanel("DailyGoal", bg, DuolingoUITheme.Surface);
            var grt = goalBar.rectTransform;
            grt.anchorMin = new Vector2(0.5f, 1);
            grt.anchorMax = new Vector2(0.5f, 1);
            grt.pivot = new Vector2(0.5f, 1);
            grt.anchoredPosition = new Vector2(0, -90);
            grt.sizeDelta = new Vector2(680, 46);

            var goalTxt = CreateTmp("GoalTxt", goalBar.transform, "Daily Goal: 0 / 50 XP", 16, DuolingoUITheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Left);
            goalTxt.rectTransform.anchorMin = new Vector2(0, 0);
            goalTxt.rectTransform.anchorMax = new Vector2(0.45f, 1);
            goalTxt.rectTransform.offsetMin = new Vector2(18, 0);
            goalTxt.rectTransform.offsetMax = Vector2.zero;

            var goalTrack = CreateRoundedPanel("GoalTrack", goalBar.transform, DuolingoUITheme.BgDark);
            goalTrack.rectTransform.anchorMin = new Vector2(0.42f, 0.5f);
            goalTrack.rectTransform.anchorMax = new Vector2(0.97f, 0.5f);
            goalTrack.rectTransform.sizeDelta = new Vector2(0, 16);
            var goalFill = CreateRoundedPanel("GoalFill", goalTrack.transform, DuolingoUITheme.Gold);
            Stretch(goalFill.rectTransform);
            goalFill.type = Image.Type.Filled;
            goalFill.fillMethod = Image.FillMethod.Horizontal;
            goalFill.fillAmount = 0f;

            // Scrollable Path
            var scrollGo = CreateRect("PathScroll", bg);
            Stretch(scrollGo, 0, 0, 148, 0);
            var scrollRect = scrollGo.gameObject.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 36f;

            var viewport = CreateRect("Viewport", scrollGo);
            Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            scrollRect.viewport = viewport;

            var content = CreateRect("Content", viewport);
            content.anchorMin = new Vector2(0.5f, 1);
            content.anchorMax = new Vector2(0.5f, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.sizeDelta = new Vector2(760, 1600);
            scrollRect.content = content;

            var audio = canvasObj.AddComponent<DuolingoAudioFX>();
            var ctrl = canvasObj.AddComponent<HomeSceneController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("_audio").objectReferenceValue = audio;
            so.FindProperty("_streakText").objectReferenceValue = streakTxt;
            so.FindProperty("_xpText").objectReferenceValue = xpTxt;
            so.FindProperty("_heartsText").objectReferenceValue = heartsTxt;
            so.FindProperty("_dictionaryButton").objectReferenceValue = dictBtn.button;
            so.FindProperty("_dailyGoalText").objectReferenceValue = goalTxt;
            so.FindProperty("_dailyGoalFill").objectReferenceValue = goalFill;
            so.FindProperty("_pathContent").objectReferenceValue = content;
            so.ApplyModifiedProperties();

            return SaveAndDestroy(canvasObj, $"{PrefabsDir}/HomeCanvas.prefab");
        }

        private static GameObject BuildDictionaryCanvasPrefab()
        {
            var canvasObj = CreateCanvasRoot("DictionaryCanvas");
            var bg = CreateRect("Background", canvasObj.transform);
            Stretch(bg);
            bg.gameObject.AddComponent<Image>().color = DuolingoUITheme.BgDark;

            // Header
            var top = CreateRoundedPanel("DictTop", bg, DuolingoUITheme.SurfaceAlt);
            top.rectTransform.anchorMin = new Vector2(0, 1);
            top.rectTransform.anchorMax = new Vector2(1, 1);
            top.rectTransform.pivot = new Vector2(0.5f, 1);
            top.rectTransform.sizeDelta = new Vector2(0, 74);

            var backBtn = CreateTactileBtn("BackBtn", top.transform, "BACK", DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 16f, 4f, false);
            var brt = backBtn.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(0, 0.5f);
            brt.anchorMax = new Vector2(0, 0.5f);
            brt.pivot = new Vector2(0, 0.5f);
            brt.anchoredPosition = new Vector2(24, 0);
            brt.sizeDelta = new Vector2(110, 44);

            var headerWord = CreateTmp("DictHeader", top.transform, "3D ASL Sign Library", 26, DuolingoUITheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(headerWord.rectTransform, 150, 150, 0, 0);

            // Left: 3D preview slot
            var demoSlot = CreateRect("DemoSlotDict", bg);
            demoSlot.anchorMin = new Vector2(0, 0);
            demoSlot.anchorMax = new Vector2(0.46f, 1);
            demoSlot.offsetMin = new Vector2(36, 32);
            demoSlot.offsetMax = new Vector2(-12, -96);

            // Right: scrollable word grid
            var scrollObj = CreateRect("DictScroll", bg);
            scrollObj.anchorMin = new Vector2(0.48f, 0);
            scrollObj.anchorMax = new Vector2(1, 1);
            scrollObj.offsetMin = new Vector2(8, 32);
            scrollObj.offsetMax = new Vector2(-36, -96);

            var scroll = scrollObj.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.scrollSensitivity = 36f;

            var vp = CreateRect("Viewport", scrollObj);
            Stretch(vp);
            vp.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = vp;

            var gridContent = CreateRect("GridContent", vp);
            gridContent.anchorMin = new Vector2(0, 1);
            gridContent.anchorMax = new Vector2(1, 1);
            gridContent.pivot = new Vector2(0.5f, 1);

            var glg = gridContent.gameObject.AddComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(170, 56);
            glg.spacing = new Vector2(12, 12);
            glg.padding = new RectOffset(6, 6, 6, 6);
            glg.childAlignment = TextAnchor.UpperCenter;
            var csf = gridContent.gameObject.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = gridContent;

            var ctrl = canvasObj.AddComponent<DictionarySceneController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("_backButton").objectReferenceValue = backBtn.button;
            so.FindProperty("_headerWordText").objectReferenceValue = headerWord;
            so.FindProperty("_gridContent").objectReferenceValue = gridContent;
            so.ApplyModifiedProperties();

            return SaveAndDestroy(canvasObj, $"{PrefabsDir}/DictionaryCanvas.prefab");
        }

        private static GameObject BuildLevelCanvasPrefab(GameObject demoCardPrefab)
        {
            var canvasObj = CreateCanvasRoot("LevelCanvas");
            var bg = CreateRect("Background", canvasObj.transform);
            Stretch(bg);
            bg.gameObject.AddComponent<Image>().color = DuolingoUITheme.BgDark;

            // Top bar
            var top = CreateRect("LessonTopBar", bg);
            top.anchorMin = new Vector2(0, 1);
            top.anchorMax = new Vector2(1, 1);
            top.pivot = new Vector2(0.5f, 1);
            top.anchoredPosition = new Vector2(0, -14);
            top.sizeDelta = new Vector2(-60, 50);

            var closeBtn = CreateTactileBtn("CloseBtn", top, "X", DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextMuted, 20f, 4f, false);
            var crt = closeBtn.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0, 0.5f);
            crt.anchorMax = new Vector2(0, 0.5f);
            crt.pivot = new Vector2(0, 0.5f);
            crt.sizeDelta = new Vector2(46, 46);

            var track = CreateRoundedPanel("ProgressTrack", top, DuolingoUITheme.Surface);
            track.rectTransform.anchorMin = new Vector2(0, 0.5f);
            track.rectTransform.anchorMax = new Vector2(1, 0.5f);
            track.rectTransform.offsetMin = new Vector2(68, -11);
            track.rectTransform.offsetMax = new Vector2(-150, 11);
            track.gameObject.AddComponent<RectMask2D>();
            var progFill = CreateRoundedPanel("ProgressFill", track.transform, DuolingoUITheme.Green);
            Stretch(progFill.rectTransform);
            progFill.type = Image.Type.Filled;
            progFill.fillMethod = Image.FillMethod.Horizontal;
            progFill.fillAmount = 0.1f;

            var heartsTxt = CreateTmp("Hearts", top, "HEARTS  5", 18, DuolingoUITheme.Red, FontStyles.Bold, TextAlignmentOptions.Right);
            heartsTxt.rectTransform.anchorMin = new Vector2(1, 0);
            heartsTxt.rectTransform.anchorMax = new Vector2(1, 1);
            heartsTxt.rectTransform.pivot = new Vector2(1, 0.5f);
            heartsTxt.rectTransform.sizeDelta = new Vector2(130, 0);

            // Badge + Prompt + Tip
            var badgeBg = CreateRoundedPanel("TypeBadge", bg, DuolingoUITheme.Blue);
            badgeBg.rectTransform.anchorMin = new Vector2(0.5f, 1);
            badgeBg.rectTransform.anchorMax = new Vector2(0.5f, 1);
            badgeBg.rectTransform.pivot = new Vector2(0.5f, 1);
            badgeBg.rectTransform.anchoredPosition = new Vector2(0, -72);
            badgeBg.rectTransform.sizeDelta = new Vector2(220, 32);
            var badgeText = CreateTmp("BadgeText", badgeBg.transform, "WATCH 3D & CHOOSE", 13, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(badgeText.rectTransform);

            var promptText = CreateTmp("Prompt", bg, "Which ASL sign is this?", 30, DuolingoUITheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Center);
            promptText.rectTransform.anchorMin = new Vector2(0.1f, 1);
            promptText.rectTransform.anchorMax = new Vector2(0.9f, 1);
            promptText.rectTransform.pivot = new Vector2(0.5f, 1);
            promptText.rectTransform.anchoredPosition = new Vector2(0, -108);
            promptText.rectTransform.sizeDelta = new Vector2(0, 44);

            var tipText = CreateTmp("Tip", bg, "", 15, DuolingoUITheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.Center);
            tipText.rectTransform.anchorMin = new Vector2(0.1f, 1);
            tipText.rectTransform.anchorMax = new Vector2(0.9f, 1);
            tipText.rectTransform.pivot = new Vector2(0.5f, 1);
            tipText.rectTransform.anchoredPosition = new Vector2(0, -150);
            tipText.rectTransform.sizeDelta = new Vector2(0, 26);

            // Sequence Row
            var seqRow = CreateRect("SequenceRow", bg);
            seqRow.anchorMin = new Vector2(0.5f, 1);
            seqRow.anchorMax = new Vector2(0.5f, 1);
            seqRow.pivot = new Vector2(0.5f, 1);
            seqRow.anchoredPosition = new Vector2(0, -176);
            seqRow.sizeDelta = new Vector2(560, 44);
            var sHlg = seqRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            sHlg.spacing = 12;
            sHlg.childAlignment = TextAnchor.MiddleCenter;
            sHlg.childControlWidth = false;
            sHlg.childControlHeight = false;

            // MCQ Area
            var mcqArea = CreateRect("McqArea", bg);
            Stretch(mcqArea, 80, 80, 174, 112);

            var demoSlotMcq = CreateRect("DemoSlotMcq", mcqArea);
            demoSlotMcq.anchorMin = new Vector2(0.5f, 0.37f);
            demoSlotMcq.anchorMax = new Vector2(0.5f, 1f);
            demoSlotMcq.pivot = new Vector2(0.5f, 0.5f);
            demoSlotMcq.sizeDelta = new Vector2(400, -4);

            var grid = CreateRect("ChoicesGrid", mcqArea);
            grid.anchorMin = new Vector2(0.5f, 0);
            grid.anchorMax = new Vector2(0.5f, 0.34f);
            grid.pivot = new Vector2(0.5f, 0);
            grid.sizeDelta = new Vector2(680, -4);
            var glg = grid.gameObject.AddComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(326, 62);
            glg.spacing = new Vector2(20, 12);
            glg.childAlignment = TextAnchor.MiddleCenter;

            var mcqViews = new TactileButtonView[4];
            for (int i = 0; i < 4; i++)
            {
                mcqViews[i] = CreateTactileBtn($"Choice_{i}", grid, $"{i + 1}.  Option", DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 21f, 6f, false);
            }

            // Signing Area
            var signArea = CreateRect("SignArea", bg);
            Stretch(signArea, 60, 60, 224, 118);

            var demoSlotSign = CreateRect("DemoSlotSign", signArea);
            demoSlotSign.anchorMin = new Vector2(0, 0);
            demoSlotSign.anchorMax = new Vector2(0.47f, 1);
            demoSlotSign.offsetMin = Vector2.zero;
            demoSlotSign.offsetMax = Vector2.zero;

            var hiddenGuide = CreateRoundedPanel("HiddenGuidePlaceholder", demoSlotSign, DuolingoUITheme.Surface);
            Stretch(hiddenGuide.rectTransform);
            var hTitle = CreateTmp("HT", hiddenGuide.transform, "MEMORY MODE", 26, DuolingoUITheme.Purple, FontStyles.Bold, TextAlignmentOptions.Center);
            hTitle.rectTransform.anchorMin = new Vector2(0.1f, 0.56f);
            hTitle.rectTransform.anchorMax = new Vector2(0.9f, 0.78f);
            hTitle.rectTransform.offsetMin = Vector2.zero;
            hTitle.rectTransform.offsetMax = Vector2.zero;
            var hSub = CreateTmp("HS", hiddenGuide.transform, "The 3D guide is hidden.\nForm the sign from memory!", 17, DuolingoUITheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.Center);
            hSub.rectTransform.anchorMin = new Vector2(0.1f, 0.36f);
            hSub.rectTransform.anchorMax = new Vector2(0.9f, 0.56f);
            hSub.rectTransform.offsetMin = Vector2.zero;
            hSub.rectTransform.offsetMax = Vector2.zero;
            var peekBtn = CreateTactileBtn("PeekBtn", hiddenGuide.transform, "PEEK 3D HINT", DuolingoUITheme.Blue, DuolingoUITheme.BlueLip, Color.white, 17f, 5f, false);
            var prt = peekBtn.GetComponent<RectTransform>();
            prt.anchorMin = new Vector2(0.5f, 0.22f);
            prt.anchorMax = new Vector2(0.5f, 0.22f);
            prt.sizeDelta = new Vector2(210, 50);
            hiddenGuide.gameObject.SetActive(false);

            // Webcam Card + WebcamView + HandSkeletonOverlay2D
            var camCard = CreateRoundedPanel("WebcamCard", signArea, DuolingoUITheme.Surface);
            camCard.rectTransform.anchorMin = new Vector2(0.50f, 0);
            camCard.rectTransform.anchorMax = new Vector2(1f, 1);
            camCard.rectTransform.offsetMin = Vector2.zero;
            camCard.rectTransform.offsetMax = Vector2.zero;

            var webcamSlot = CreateRect("WebcamSlot", camCard.transform);
            Stretch(webcamSlot, 12, 12, 46, 62);
            webcamSlot.gameObject.AddComponent<RectMask2D>();

            var webcamView = CreateRect("WebcamView", webcamSlot);
            Stretch(webcamView);
            webcamView.gameObject.AddComponent<RawImage>();
            webcamView.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.FitInParent;

            var skeletonObj = CreateRect("HandSkeletonOverlay", webcamView);
            Stretch(skeletonObj);
            var skel = skeletonObj.gameObject.AddComponent<HandSkeletonOverlay2D>();
            var skelSo = new SerializedObject(skel);
            skelSo.FindProperty("_overlayContainer").objectReferenceValue = skeletonObj;
            skelSo.ApplyModifiedProperties();

            var detectPillBg = CreateRoundedPanel("DetectPill", camCard.transform, DuolingoUITheme.SurfaceAlt);
            detectPillBg.rectTransform.anchorMin = new Vector2(0.5f, 1);
            detectPillBg.rectTransform.anchorMax = new Vector2(0.5f, 1);
            detectPillBg.rectTransform.pivot = new Vector2(0.5f, 1);
            detectPillBg.rectTransform.anchoredPosition = new Vector2(0, -10);
            detectPillBg.rectTransform.sizeDelta = new Vector2(360, 30);
            var detectPillText = CreateTmp("Txt", detectPillBg.transform, "Show your hand in view", 15, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(detectPillText.rectTransform, 6, 6, 2, 2);

            var holdTrack = CreateRoundedPanel("HoldTrack", camCard.transform, DuolingoUITheme.BgDark);
            holdTrack.rectTransform.anchorMin = new Vector2(0, 0);
            holdTrack.rectTransform.anchorMax = new Vector2(1, 0);
            holdTrack.rectTransform.pivot = new Vector2(0.5f, 0);
            holdTrack.rectTransform.offsetMin = new Vector2(14, 14);
            holdTrack.rectTransform.offsetMax = new Vector2(-14, 50);
            var holdFill = CreateRoundedPanel("HoldFill", holdTrack.transform, DuolingoUITheme.Green);
            Stretch(holdFill.rectTransform);
            holdFill.type = Image.Type.Filled;
            holdFill.fillMethod = Image.FillMethod.Horizontal;
            holdFill.fillAmount = 0f;
            var holdLabel = CreateTmp("HoldLabel", holdTrack.transform, "MATCH SIGN TO FILL", 16, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(holdLabel.rectTransform);

            // Skip Button
            var skipBtn = CreateTactileBtn("SkipBtn", bg, "CAN'T SIGN RIGHT NOW? SKIP", DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextMuted, 15f, 4f, false);
            var skrt = skipBtn.GetComponent<RectTransform>();
            skrt.anchorMin = new Vector2(0.5f, 0);
            skrt.anchorMax = new Vector2(0.5f, 0);
            skrt.pivot = new Vector2(0.5f, 0);
            skrt.anchoredPosition = new Vector2(0, 26);
            skrt.sizeDelta = new Vector2(310, 48);

            // Instantiate Demo3DCard as a nested prefab inside DemoSlotMcq
            var demoCardInst = (GameObject)PrefabUtility.InstantiatePrefab(demoCardPrefab, demoSlotMcq);
            var demoCardUI = demoCardInst.GetComponent<Demo3DCardUI>();

            // Feedback Drawer
            var feedbackDrawer = CreateRect("FeedbackDrawer", bg);
            feedbackDrawer.anchorMin = new Vector2(0, 0);
            feedbackDrawer.anchorMax = new Vector2(1, 0);
            feedbackDrawer.pivot = new Vector2(0.5f, 0);
            feedbackDrawer.sizeDelta = new Vector2(0, 118);
            var feedbackBg = feedbackDrawer.gameObject.AddComponent<Image>();
            feedbackBg.color = DuolingoUITheme.GreenBanner;
            var fbTitle = CreateTmp("Title", feedbackDrawer, "Awesome!", 28, DuolingoUITheme.Green, FontStyles.Bold, TextAlignmentOptions.Left);
            fbTitle.rectTransform.anchorMin = new Vector2(0, 0.5f);
            fbTitle.rectTransform.anchorMax = new Vector2(0.7f, 1);
            fbTitle.rectTransform.offsetMin = new Vector2(48, 0);
            fbTitle.rectTransform.offsetMax = new Vector2(0, -16);
            var fbBody = CreateTmp("Body", feedbackDrawer, "", 18, DuolingoUITheme.TextPrimary, FontStyles.Normal, TextAlignmentOptions.Left);
            fbBody.rectTransform.anchorMin = new Vector2(0, 0);
            fbBody.rectTransform.anchorMax = new Vector2(0.7f, 0.55f);
            fbBody.rectTransform.offsetMin = new Vector2(48, 16);
            fbBody.rectTransform.offsetMax = Vector2.zero;
            var fbContinue = CreateTactileBtn("ContinueBtn", feedbackDrawer, "CONTINUE", DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white, 20f, 6f, false);
            var ctRt = fbContinue.GetComponent<RectTransform>();
            ctRt.anchorMin = new Vector2(1, 0.5f);
            ctRt.anchorMax = new Vector2(1, 0.5f);
            ctRt.pivot = new Vector2(1, 0.5f);
            ctRt.anchoredPosition = new Vector2(-48, 0);
            ctRt.sizeDelta = new Vector2(220, 58);
            feedbackDrawer.gameObject.SetActive(false);

            // Lesson Complete Panel
            var completePanel = CreateRect("LessonCompletePanel", bg);
            Stretch(completePanel);
            completePanel.gameObject.AddComponent<Image>().color = DuolingoUITheme.BgDark;
            var badgeImg = CreateRect("TrophyCircle", completePanel).gameObject.AddComponent<Image>();
            badgeImg.sprite = _circleSprite;
            badgeImg.color = DuolingoUITheme.Gold;
            badgeImg.rectTransform.anchorMin = new Vector2(0.5f, 0.72f);
            badgeImg.rectTransform.anchorMax = new Vector2(0.5f, 0.72f);
            badgeImg.rectTransform.sizeDelta = new Vector2(146, 146);
            var starTxt = CreateTmp("Star", badgeImg.transform, "STAR", 34, DuolingoUITheme.BgDark, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(starTxt.rectTransform);
            var cTitle = CreateTmp("Title", completePanel, "Lesson Complete!", 38, DuolingoUITheme.Gold, FontStyles.Bold, TextAlignmentOptions.Center);
            cTitle.rectTransform.anchorMin = new Vector2(0.1f, 0.50f);
            cTitle.rectTransform.anchorMax = new Vector2(0.9f, 0.60f);
            cTitle.rectTransform.offsetMin = Vector2.zero;
            cTitle.rectTransform.offsetMax = Vector2.zero;

            var statsRow = CreateRect("Stats", completePanel);
            statsRow.anchorMin = new Vector2(0.5f, 0.36f);
            statsRow.anchorMax = new Vector2(0.5f, 0.36f);
            statsRow.sizeDelta = new Vector2(640, 100);
            var stHlg = statsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            stHlg.spacing = 20;
            stHlg.childControlWidth = true;
            stHlg.childControlHeight = true;
            stHlg.childForceExpandWidth = true;
            stHlg.childForceExpandHeight = true;

            var cXp = CreateRewardCard(statsRow, "XP EARNED", DuolingoUITheme.Gold);
            var cAcc = CreateRewardCard(statsRow, "ACCURACY", DuolingoUITheme.Green);
            var cStreak = CreateRewardCard(statsRow, "STREAK", DuolingoUITheme.Orange);
            var cWords = CreateTmp("Words", completePanel, "", 18, DuolingoUITheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.Center);
            cWords.rectTransform.anchorMin = new Vector2(0.1f, 0.22f);
            cWords.rectTransform.anchorMax = new Vector2(0.9f, 0.30f);
            cWords.rectTransform.offsetMin = Vector2.zero;
            cWords.rectTransform.offsetMax = Vector2.zero;

            var btnRow = CreateRect("CompleteButtons", completePanel);
            btnRow.anchorMin = new Vector2(0.5f, 0.12f);
            btnRow.anchorMax = new Vector2(0.5f, 0.12f);
            btnRow.sizeDelta = new Vector2(560, 64);
            var bHlg = btnRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            bHlg.spacing = 20;
            bHlg.childControlWidth = true;
            bHlg.childControlHeight = true;
            bHlg.childForceExpandWidth = true;
            bHlg.childForceExpandHeight = true;

            var homeDoneBtn = CreateTactileBtn("HomeDoneBtn", btnRow, "BACK TO PATH", DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 19f, 6f, false);
            var nextDoneBtn = CreateTactileBtn("NextLevelBtn", btnRow, "NEXT LEVEL", DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white, 19f, 6f, false);
            completePanel.gameObject.SetActive(false);

            // Out of Hearts Modal
            var heartsModal = CreateRect("OutOfHeartsModal", bg);
            Stretch(heartsModal);
            heartsModal.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.72f);
            var hCard = CreateRoundedPanel("Card", heartsModal, DuolingoUITheme.Surface);
            hCard.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            hCard.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            hCard.rectTransform.sizeDelta = new Vector2(460, 290);
            var hmTitle = CreateTmp("T", hCard.transform, "Out of Hearts!", 30, DuolingoUITheme.Red, FontStyles.Bold, TextAlignmentOptions.Center);
            hmTitle.rectTransform.anchorMin = new Vector2(0.08f, 0.68f);
            hmTitle.rectTransform.anchorMax = new Vector2(0.92f, 0.88f);
            hmTitle.rectTransform.offsetMin = Vector2.zero;
            hmTitle.rectTransform.offsetMax = Vector2.zero;
            var hmMsg = CreateTmp("M", hCard.transform, "Take a quick breather or refill your hearts to keep learning ASL!", 17, DuolingoUITheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.Center);
            hmMsg.rectTransform.anchorMin = new Vector2(0.08f, 0.42f);
            hmMsg.rectTransform.anchorMax = new Vector2(0.92f, 0.68f);
            hmMsg.rectTransform.offsetMin = Vector2.zero;
            hmMsg.rectTransform.offsetMax = Vector2.zero;
            var refillBtn = CreateTactileBtn("RefillBtn", hCard.transform, "REFILL HEARTS (FREE)", DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white, 18f, 6f, false);
            refillBtn.GetComponent<RectTransform>().anchorMin = new Vector2(0.5f, 0.25f);
            refillBtn.GetComponent<RectTransform>().anchorMax = new Vector2(0.5f, 0.25f);
            refillBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(300, 54);
            var hmHomeBtn = CreateTactileBtn("HomeBtn", hCard.transform, "BACK TO PATH", DuolingoUITheme.SurfaceAlt, DuolingoUITheme.Border, DuolingoUITheme.TextMuted, 15f, 4f, false);
            hmHomeBtn.GetComponent<RectTransform>().anchorMin = new Vector2(0.5f, 0.09f);
            hmHomeBtn.GetComponent<RectTransform>().anchorMax = new Vector2(0.5f, 0.09f);
            hmHomeBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(200, 40);
            heartsModal.gameObject.SetActive(false);

            // Wire LevelSceneController on root
            var ctrl = canvasObj.AddComponent<LevelSceneController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("_closeButton").objectReferenceValue = closeBtn.button;
            so.FindProperty("_progressFill").objectReferenceValue = progFill;
            so.FindProperty("_heartsText").objectReferenceValue = heartsTxt;
            so.FindProperty("_typeBadgeBg").objectReferenceValue = badgeBg;
            so.FindProperty("_typeBadgeText").objectReferenceValue = badgeText;
            so.FindProperty("_promptText").objectReferenceValue = promptText;
            so.FindProperty("_tipText").objectReferenceValue = tipText;
            so.FindProperty("_sequenceRow").objectReferenceValue = seqRow.gameObject;
            so.FindProperty("_sequenceChipsParent").objectReferenceValue = seqRow;
            so.FindProperty("_mcqArea").objectReferenceValue = mcqArea.gameObject;
            so.FindProperty("_demoSlotMcq").objectReferenceValue = demoSlotMcq;

            var choicesProp = so.FindProperty("_mcqChoices");
            choicesProp.arraySize = 4;
            for (int i = 0; i < 4; i++)
            {
                choicesProp.GetArrayElementAtIndex(i).objectReferenceValue = mcqViews[i];
            }

            so.FindProperty("_signArea").objectReferenceValue = signArea.gameObject;
            so.FindProperty("_demoSlotSign").objectReferenceValue = demoSlotSign;
            so.FindProperty("_hiddenGuidePlaceholder").objectReferenceValue = hiddenGuide.gameObject;
            so.FindProperty("_peekHintButton").objectReferenceValue = peekBtn.button;
            so.FindProperty("_webcamSlot").objectReferenceValue = webcamSlot;
            so.FindProperty("_webcamViewRect").objectReferenceValue = webcamView;
            so.FindProperty("_detectPillBg").objectReferenceValue = detectPillBg;
            so.FindProperty("_detectPillText").objectReferenceValue = detectPillText;
            so.FindProperty("_holdFill").objectReferenceValue = holdFill;
            so.FindProperty("_holdLabel").objectReferenceValue = holdLabel;
            so.FindProperty("_skipButton").objectReferenceValue = skipBtn.button;
            so.FindProperty("_demoCard").objectReferenceValue = demoCardUI;
            so.FindProperty("_feedbackDrawer").objectReferenceValue = feedbackDrawer.gameObject;
            so.FindProperty("_feedbackBg").objectReferenceValue = feedbackBg;
            so.FindProperty("_feedbackTitle").objectReferenceValue = fbTitle;
            so.FindProperty("_feedbackBody").objectReferenceValue = fbBody;
            so.FindProperty("_feedbackContinueBtn").objectReferenceValue = fbContinue;
            so.FindProperty("_completePanel").objectReferenceValue = completePanel.gameObject;
            so.FindProperty("_completeBadge").objectReferenceValue = badgeImg.rectTransform;
            so.FindProperty("_completeTitle").objectReferenceValue = cTitle;
            so.FindProperty("_completeXpText").objectReferenceValue = cXp;
            so.FindProperty("_completeAccText").objectReferenceValue = cAcc;
            so.FindProperty("_completeStreakText").objectReferenceValue = cStreak;
            so.FindProperty("_completeWordsText").objectReferenceValue = cWords;
            so.FindProperty("_completeHomeButton").objectReferenceValue = homeDoneBtn.button;
            so.FindProperty("_completeNextButton").objectReferenceValue = nextDoneBtn.button;
            so.FindProperty("_heartsModal").objectReferenceValue = heartsModal.gameObject;
            so.FindProperty("_refillHeartsButton").objectReferenceValue = refillBtn.button;
            so.FindProperty("_heartsHomeButton").objectReferenceValue = hmHomeBtn.button;
            so.ApplyModifiedProperties();

            return SaveAndDestroy(canvasObj, $"{PrefabsDir}/LevelCanvas.prefab");
        }

        // ------------------------------------------------------------------
        // 4. Separate Scene Builders
        // ------------------------------------------------------------------

        private static void CreateHomeScene(string scenePath, UnitCatalogAsset catalog, GameObject homeCanvasPrefab, GameObject unitBannerPrefab, GameObject lessonNodePrefab)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            CreateCameraAndEventSystem();

            var canvasInst = (GameObject)PrefabUtility.InstantiatePrefab(homeCanvasPrefab);
            var ctrl = canvasInst.GetComponent<HomeSceneController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("_catalog").objectReferenceValue = catalog;
            so.FindProperty("_unitBannerPrefab").objectReferenceValue = unitBannerPrefab.GetComponent<UnitBannerView>();
            so.FindProperty("_lessonNodePrefab").objectReferenceValue = lessonNodePrefab.GetComponent<LessonNodeView>();
            so.ApplyModifiedProperties();

            EditorSceneManager.SaveScene(scene, scenePath);
        }

        private static void CreateDictionaryScene(string scenePath, UnitCatalogAsset catalog, GameObject dictCanvasPrefab, GameObject demoStagePrefab, GameObject tactileBtnPrefab)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            CreateCameraAndEventSystem();

            var stageInst = (GameObject)PrefabUtility.InstantiatePrefab(demoStagePrefab);
            var demoPlayer = stageInst.GetComponent<Hand3DDemoPlayer>();
            var audio = stageInst.GetComponent<DuolingoAudioFX>();
            var dyn = stageInst.AddComponent<DynamicGestureRecognizer>();
            var dso = new SerializedObject(dyn);
            dso.FindProperty("_samplesFileName").stringValue = "curriculum_sign_samples.json";
            dso.FindProperty("_fallbackSamplesFileName").stringValue = "dynamic_sign_samples.json";
            dso.ApplyModifiedProperties();

            var pso = new SerializedObject(demoPlayer);
            pso.FindProperty("_dynamicRecognizer").objectReferenceValue = dyn;
            pso.ApplyModifiedProperties();

            var canvasInst = (GameObject)PrefabUtility.InstantiatePrefab(dictCanvasPrefab);
            var demoSlot = canvasInst.transform.Find("Background/DemoSlotDict");
            var demoCardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabsDir}/Demo3DCard.prefab");
            var demoCardInst = (GameObject)PrefabUtility.InstantiatePrefab(demoCardPrefab, demoSlot);
            var demoCardUI = demoCardInst.GetComponent<Demo3DCardUI>();

            var ctrl = canvasInst.GetComponent<DictionarySceneController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("_catalog").objectReferenceValue = catalog;
            so.FindProperty("_dynamicRecognizer").objectReferenceValue = dyn;
            so.FindProperty("_demoPlayer").objectReferenceValue = demoPlayer;
            so.FindProperty("_audio").objectReferenceValue = audio;
            so.FindProperty("_demoCard").objectReferenceValue = demoCardUI;
            so.FindProperty("_wordButtonPrefab").objectReferenceValue = tactileBtnPrefab.GetComponent<TactileButtonView>();
            so.ApplyModifiedProperties();

            EditorSceneManager.SaveScene(scene, scenePath);
        }

        private static void CreateLevelScene(string scenePath, LessonDataAsset lesson, UnitCatalogAsset catalog, string nextSceneName, GameObject handRigPrefab, GameObject demoStagePrefab, GameObject levelCanvasPrefab)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            CreateCameraAndEventSystem();

            var rigInst = (GameObject)PrefabUtility.InstantiatePrefab(handRigPrefab);
            var handTracker = rigInst.GetComponent<HandTrackerService>();
            var staticRec = rigInst.GetComponent<GestureRecognizer>();
            var dynRec = rigInst.GetComponent<DynamicGestureRecognizer>();

            var stageInst = (GameObject)PrefabUtility.InstantiatePrefab(demoStagePrefab);
            var demoPlayer = stageInst.GetComponent<Hand3DDemoPlayer>();
            var audio = stageInst.GetComponent<DuolingoAudioFX>();
            var pso = new SerializedObject(demoPlayer);
            pso.FindProperty("_dynamicRecognizer").objectReferenceValue = dynRec;
            pso.ApplyModifiedProperties();

            var canvasInst = (GameObject)PrefabUtility.InstantiatePrefab(levelCanvasPrefab);

            // Wire HandTrackerService -> WebcamView RawImage & AspectRatioFitter inside LevelCanvas
            var webcamT = canvasInst.transform.Find("Background/SignArea/WebcamCard/WebcamSlot/WebcamView");
            if (webcamT != null)
            {
                var hso = new SerializedObject(handTracker);
                hso.FindProperty("_webcamRawImage").objectReferenceValue = webcamT.GetComponent<RawImage>();
                hso.FindProperty("_aspectRatioFitter").objectReferenceValue = webcamT.GetComponent<AspectRatioFitter>();
                hso.ApplyModifiedProperties();

                var skel = webcamT.GetComponentInChildren<HandSkeletonOverlay2D>(true);
                if (skel != null)
                {
                    var sso = new SerializedObject(skel);
                    sso.FindProperty("_handTrackerService").objectReferenceValue = handTracker;
                    sso.ApplyModifiedProperties();
                }
            }

            // Wire LevelSceneController
            var ctrl = canvasInst.GetComponent<LevelSceneController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("_lessonData").objectReferenceValue = lesson;
            so.FindProperty("_catalog").objectReferenceValue = catalog;
            so.FindProperty("_nextSceneName").stringValue = nextSceneName;
            so.FindProperty("_handTracker").objectReferenceValue = handTracker;
            so.FindProperty("_staticRecognizer").objectReferenceValue = staticRec;
            so.FindProperty("_dynamicRecognizer").objectReferenceValue = dynRec;
            so.FindProperty("_demoPlayer").objectReferenceValue = demoPlayer;
            so.FindProperty("_audio").objectReferenceValue = audio;
            so.ApplyModifiedProperties();

            EditorSceneManager.SaveScene(scene, scenePath);
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        private static void CreateCameraAndEventSystem()
        {
            var camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            var cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = DuolingoUITheme.BgDark;
            camObj.AddComponent<AudioListener>();

            var esObj = new GameObject("EventSystem");
            esObj.AddComponent<EventSystem>();
            esObj.AddComponent<StandaloneInputModule>();
        }

        private static GameObject CreateCanvasRoot(string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.layer = LayerMask.NameToLayer("UI");
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;
            return go;
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = LayerMask.NameToLayer("UI");
            if (parent != null) go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        private static void Stretch(RectTransform rt, float left = 0, float right = 0, float top = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private static Image CreateRoundedPanel(string name, Transform parent, Color color)
        {
            var rt = CreateRect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = _roundedSprite;
            img.type = Image.Type.Sliced;
            img.color = color;
            return img;
        }

        private static TextMeshProUGUI CreateTmp(string name, Transform parent, string text, float size, Color color, FontStyles style, TextAlignmentOptions align)
        {
            var rt = CreateRect(name, parent);
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.fontStyle = style;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            tmp.enableWordWrapping = true;
            return tmp;
        }

        private static TactileButtonView CreateTactileBtn(string name, Transform parent, string label, Color faceColor, Color lipColor, Color textColor, float fontSize, float lipDepth, bool circular)
        {
            var root = CreateRect(name, parent);
            var btn = root.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;

            Sprite sprite = circular ? _circleSprite : _roundedSprite;
            Image.Type imgType = circular ? Image.Type.Simple : Image.Type.Sliced;

            var lip = CreateRect("Lip", root).gameObject.AddComponent<Image>();
            lip.sprite = sprite;
            lip.type = imgType;
            lip.color = lipColor;
            lip.raycastTarget = false;
            Stretch(lip.rectTransform, 0, 0, lipDepth, 0);

            var face = CreateRect("Face", root).gameObject.AddComponent<Image>();
            face.sprite = sprite;
            face.type = imgType;
            face.color = faceColor;
            Stretch(face.rectTransform, 0, 0, 0, lipDepth);

            btn.targetGraphic = face;
            var lbl = CreateTmp("Label", face.transform, label, fontSize, textColor, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(lbl.rectTransform, 8, 8, 2, 2);

            var view = root.gameObject.AddComponent<TactileButtonView>();
            view.button = btn;
            view.faceImage = face;
            view.lipImage = lip;
            view.labelText = lbl;
            return view;
        }

        private static TextMeshProUGUI CreateStatPill(Transform parent, string name, Color accent, string initial)
        {
            var pill = CreateRoundedPanel(name, parent, DuolingoUITheme.Surface);
            var txt = CreateTmp("Txt", pill.transform, initial, 16, accent, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(txt.rectTransform, 6, 6, 2, 2);
            return txt;
        }

        private static TextMeshProUGUI CreateRewardCard(Transform parent, string title, Color accent)
        {
            var card = CreateRoundedPanel(title, parent, DuolingoUITheme.Surface);
            var header = CreateRoundedPanel("Header", card.transform, accent);
            header.rectTransform.anchorMin = new Vector2(0, 0.62f);
            header.rectTransform.anchorMax = new Vector2(1, 1);
            header.rectTransform.offsetMin = Vector2.zero;
            header.rectTransform.offsetMax = Vector2.zero;
            var ht = CreateTmp("HT", header.transform, title, 14, DuolingoUITheme.BgDark, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(ht.rectTransform);
            var val = CreateTmp("Val", card.transform, "-", 28, accent, FontStyles.Bold, TextAlignmentOptions.Center);
            val.rectTransform.anchorMin = new Vector2(0, 0);
            val.rectTransform.anchorMax = new Vector2(1, 0.62f);
            val.rectTransform.offsetMin = Vector2.zero;
            val.rectTransform.offsetMax = Vector2.zero;
            return val;
        }

        private static GameObject SaveAndDestroy(GameObject obj, string prefabPath)
        {
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(obj, prefabPath);
            Object.DestroyImmediate(obj);
            return prefab;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string folderName = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolder(parent);
            }
            AssetDatabase.CreateFolder(parent, folderName);
        }
    }
}
#endif
