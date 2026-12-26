#if UNITY_EDITOR
using System.Collections.Generic;
using SignLanguageLearner.Duolingo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SignLanguageLearner.EditorTools
{
    public static class SignTrainingSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/TrainerScene.unity";
        private const string HomePrefab = "Assets/Prefabs/SignLingo/HomeCanvas.prefab";

        [MenuItem("Tools/SignLingo/Create or Update Training Scene")]
        public static void CreateTrainingScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            CreateSceneAsset();
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(s => s.path == ScenePath))
                scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AddHomeButton();
            AssetDatabase.SaveAssets();
            Debug.Log("[SignLingo] Training scene and Home navigation are ready.");
        }

        public static void CreateSceneAsset()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("Sign Training Studio");
            var controller = root.AddComponent<SignTrainingScene>();
            var so = new SerializedObject(controller);
            so.FindProperty("_catalog").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<UnitCatalogAsset>("Assets/Data/Levels/SignLingoCatalog.asset");
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        public static void AddHomeButton()
        {
            var root = PrefabUtility.LoadPrefabContents(HomePrefab);
            try
            {
                var header = root.transform.Find("Background/TopBar");
                if (header == null || header.Find("TrainerButton") != null) return;
                var dict = header.Find("DictButton");
                if (dict == null) return;
                var clone = Object.Instantiate(dict.gameObject, header, false);
                clone.name = "TrainerButton";
                var rect = clone.GetComponent<RectTransform>();
                rect.anchoredPosition = new Vector2(-184, 0);
                rect.sizeDelta = new Vector2(148, 46);
                var view = clone.GetComponent<TactileButtonView>();
                view.SetStyle("TRAIN", DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white);
                var so = new SerializedObject(root.GetComponent<HomeSceneController>());
                so.FindProperty("_trainerButton").objectReferenceValue = view.button;
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, HomePrefab);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
#endif
