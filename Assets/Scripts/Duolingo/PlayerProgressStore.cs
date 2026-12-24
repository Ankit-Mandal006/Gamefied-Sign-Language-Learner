using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SignLanguageLearner.Duolingo
{
    [Serializable]
    public class SignMasteryEntry
    {
        public string label;
        public int successes;
    }

    [Serializable]
    public class PlayerProgressData
    {
        public int xp;
        public int dailyXp;
        public int dailyXpGoal = 50;
        public int streak;
        public int bestStreak;
        public int hearts = 5;
        public int maxHearts = 5;
        public string lastPlayDate = string.Empty;
        public List<string> completedLessonIds = new List<string>();
        public List<SignMasteryEntry> mastery = new List<SignMasteryEntry>();
    }

    /// <summary>
    /// Persists Duolingo-style learner progress (XP, hearts, streak, daily goal, completed lessons) to local JSON.
    /// </summary>
    public class PlayerProgressStore
    {
        private const string FileName = "duolingo_progress.json";
        public PlayerProgressData Data { get; private set; } = new PlayerProgressData();

        private string SavePath => Path.Combine(Application.persistentDataPath, FileName);

        public void Load()
        {
            if (!File.Exists(SavePath))
            {
                Data = new PlayerProgressData();
                RefreshDailyCounters();
                return;
            }

            try
            {
                string json = File.ReadAllText(SavePath);
                Data = JsonUtility.FromJson<PlayerProgressData>(json) ?? new PlayerProgressData();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PlayerProgressStore] Could not load progress: {ex.Message}");
                Data = new PlayerProgressData();
            }

            if (Data.maxHearts <= 0) Data.maxHearts = 5;
            if (Data.dailyXpGoal <= 0) Data.dailyXpGoal = 50;
            if (Data.completedLessonIds == null) Data.completedLessonIds = new List<string>();
            if (Data.mastery == null) Data.mastery = new List<SignMasteryEntry>();
            RefreshDailyCounters();
        }

        public void Save()
        {
            try
            {
                string json = JsonUtility.ToJson(Data, true);
                File.WriteAllText(SavePath, json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PlayerProgressStore] Could not save progress: {ex.Message}");
            }
        }

        public bool IsLessonCompleted(string lessonId)
        {
            return Data.completedLessonIds.Contains(lessonId);
        }

        public void MarkLessonCompleted(string lessonId, int earnedXp)
        {
            RefreshDailyCounters();

            if (!Data.completedLessonIds.Contains(lessonId))
            {
                Data.completedLessonIds.Add(lessonId);
            }

            Data.xp += earnedXp;
            Data.dailyXp += earnedXp;

            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (Data.lastPlayDate != today)
            {
                string yesterday = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");
                Data.streak = Data.lastPlayDate == yesterday ? Data.streak + 1 : 1;
                Data.lastPlayDate = today;
            }
            else if (Data.streak <= 0)
            {
                Data.streak = 1;
            }

            if (Data.streak > Data.bestStreak)
            {
                Data.bestStreak = Data.streak;
            }

            Save();
        }

        public void LoseHeart()
        {
            Data.hearts = Mathf.Max(0, Data.hearts - 1);
            Save();
        }

        public void RefillHearts()
        {
            Data.hearts = Data.maxHearts;
            Save();
        }

        public void RecordSignMastery(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return;
            string key = label.Trim().ToLowerInvariant();
            var entry = Data.mastery.Find(m => m.label == key);
            if (entry == null)
            {
                Data.mastery.Add(new SignMasteryEntry { label = key, successes = 1 });
            }
            else
            {
                entry.successes++;
            }
            Save();
        }

        public int GetMasteryCount(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return 0;
            string key = label.Trim().ToLowerInvariant();
            var entry = Data.mastery.Find(m => m.label == key);
            return entry != null ? entry.successes : 0;
        }

        private void RefreshDailyCounters()
        {
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            string yesterday = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");

            if (Data.lastPlayDate != today)
            {
                Data.dailyXp = 0;
                if (!string.IsNullOrEmpty(Data.lastPlayDate) && Data.lastPlayDate != yesterday)
                {
                    Data.streak = 0;
                }
            }
        }
    }
}
