using System.Collections.Generic;
using UnityEngine;

namespace SignLanguageLearner.Duolingo
{
    /// <summary>
    /// Editable ScriptableObject representing a single playable ASL level/lesson scene.
    /// </summary>
    [CreateAssetMenu(fileName = "LessonData", menuName = "SignLingo/Lesson Data Asset")]
    public class LessonDataAsset : ScriptableObject
    {
        [Header("Scene & Unit")]
        public string id = "u0_l1";
        public string sceneName = "Level01_SayHello";
        public int unitIndex;
        public string unitTitle = "UNIT 1";
        public string unitDescription = "Greetings & Basics";
        public Color accentColor = new Color(0.345f, 0.800f, 0.008f);
        public Color accentLipColor = new Color(0.275f, 0.639f, 0.008f);

        [Header("Lesson Details")]
        public string title = "Say Hello";
        public string subtitle = "Hello, Yes, No";
        public int xpReward = 25;
        public string[] focusSigns = new[] { "hello", "yes", "no" };

        [Header("Exercises")]
        public List<ExerciseData> exercises = new List<ExerciseData>();

        public LessonData ToRuntimeData()
        {
            return new LessonData
            {
                id = id,
                unitIndex = unitIndex,
                title = title,
                subtitle = subtitle,
                xpReward = xpReward,
                focusSigns = focusSigns != null ? (string[])focusSigns.Clone() : new string[0],
                exercises = exercises != null ? new List<ExerciseData>(exercises) : new List<ExerciseData>()
            };
        }
    }

    /// <summary>
    /// Ordered catalog of all LessonDataAssets shown on HomeScene and DictionaryScene.
    /// </summary>
    [CreateAssetMenu(fileName = "SignLingoCatalog", menuName = "SignLingo/Curriculum Catalog")]
    public class UnitCatalogAsset : ScriptableObject
    {
        public string homeSceneName = "HomeScene";
        public string dictionarySceneName = "DictionaryScene";
        public string trainerSceneName = "TrainerScene";
        public List<LessonDataAsset> lessons = new List<LessonDataAsset>();

        public List<string> GetAllUniqueWords()
        {
            var words = new List<string>();
            if (lessons == null) return words;

            for (int i = 0; i < lessons.Count; i++)
            {
                var lesson = lessons[i];
                if (lesson == null || lesson.focusSigns == null) continue;
                for (int w = 0; w < lesson.focusSigns.Length; w++)
                {
                    string word = lesson.focusSigns[w];
                    if (!string.IsNullOrWhiteSpace(word) && !words.Contains(word))
                    {
                        words.Add(word);
                    }
                }
            }

            return words;
        }
    }
}
