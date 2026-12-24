using System;
using System.Collections.Generic;
using SignLanguageLearner.HandTracking;
using UnityEngine;

namespace SignLanguageLearner.Gameplay
{
    /// <summary>
    /// Core game loop for the sign language learner: manages levels, target sign prompts,
    /// hold-to-confirm timer, score, streak, XP, and level-scoped recognition filtering.
    /// </summary>
    public class SignGameManager : MonoBehaviour
    {
        [Header("Recognizers")]
        [SerializeField] private GestureRecognizer _staticRecognizer;
        [SerializeField] private DynamicGestureRecognizer _dynamicRecognizer;

        [Header("Levels")]
        [SerializeField] private List<SignLevelData> _levels = new List<SignLevelData>
        {
            new SignLevelData
            {
                levelName = "Level 1: Basics",
                targetSigns = new List<string> { "hello", "yes", "no", "thank you", "please" },
                xpRewardPerSign = 25,
                pointsPerSign = 100
            },
            new SignLevelData
            {
                levelName = "Level 2: Common Words",
                targetSigns = new List<string> { "help", "go", "who", "what", "good" },
                xpRewardPerSign = 35,
                pointsPerSign = 150
            }
        };

        [Header("Gameplay Settings")]
        [SerializeField, Range(0f, 1f)] private float _passConfidence = 0.35f;
        [SerializeField] private float _holdDurationSeconds = 1.2f;
        [SerializeField] private float _holdDecayRate = 1.5f;

        public int CurrentLevelIndex { get; private set; }
        public int CurrentSignIndex { get; private set; }
        public string CurrentTargetSign { get; private set; } = string.Empty;
        public string CurrentLevelName => IsAllLevelsComplete ? "All Levels Complete!" : _levels[CurrentLevelIndex].levelName;
        public int TotalSignsInLevel => IsAllLevelsComplete ? 0 : _levels[CurrentLevelIndex].targetSigns.Count;

        public float HoldProgress { get; private set; }
        public int Score { get; private set; }
        public int Streak { get; private set; }
        public int BestStreak { get; private set; }
        public int Xp { get; private set; }
        public bool IsAllLevelsComplete { get; private set; }

        public string LastDetectedSign { get; private set; } = "None";
        public float LastDetectedConfidence { get; private set; }

        public event Action<string> OnTargetSignChanged;
        public event Action<float> OnHoldProgressChanged;
        public event Action<string> OnSignCompleted;
        public event Action<int> OnLevelCompleted;
        public event Action OnStatsChanged;

        private void Start()
        {
            StartLevel(0);
        }

        private void Update()
        {
            if (IsAllLevelsComplete || string.IsNullOrEmpty(CurrentTargetSign))
            {
                return;
            }

            GetBestPrediction(out string predictedSign, out float confidence);
            LastDetectedSign = predictedSign;
            LastDetectedConfidence = confidence;

            bool isMatch = string.Equals(predictedSign, CurrentTargetSign, StringComparison.OrdinalIgnoreCase)
                           && confidence >= _passConfidence;

            if (isMatch)
            {
                HoldProgress = Mathf.Clamp01(HoldProgress + Time.deltaTime / Mathf.Max(0.1f, _holdDurationSeconds));
            }
            else if (HoldProgress > 0f)
            {
                HoldProgress = Mathf.Clamp01(HoldProgress - Time.deltaTime * _holdDecayRate);
            }

            OnHoldProgressChanged?.Invoke(HoldProgress);

            if (HoldProgress >= 1f)
            {
                CompleteCurrentSign();
            }
        }

        public void StartLevel(int levelIndex)
        {
            if (_levels == null || _levels.Count == 0)
            {
                IsAllLevelsComplete = true;
                CurrentTargetSign = string.Empty;
                return;
            }

            CurrentLevelIndex = Mathf.Clamp(levelIndex, 0, _levels.Count - 1);
            CurrentSignIndex = 0;
            IsAllLevelsComplete = false;
            HoldProgress = 0f;

            var level = _levels[CurrentLevelIndex];
            // Scope dynamic recognition to only the active level's signs for much higher accuracy
            _dynamicRecognizer?.SetActiveLabels(level.targetSigns);

            SetCurrentTargetSign();
        }

        public void SkipCurrentSign()
        {
            if (IsAllLevelsComplete)
            {
                return;
            }

            Streak = 0;
            HoldProgress = 0f;
            OnStatsChanged?.Invoke();
            AdvanceToNextSign();
        }

        public void RestartGame()
        {
            Score = 0;
            Streak = 0;
            Xp = 0;
            OnStatsChanged?.Invoke();
            StartLevel(0);
        }

        private void CompleteCurrentSign()
        {
            var level = _levels[CurrentLevelIndex];
            Streak++;
            if (Streak > BestStreak)
            {
                BestStreak = Streak;
            }

            Score += level.pointsPerSign + (Streak - 1) * 20;
            Xp += level.xpRewardPerSign;
            HoldProgress = 0f;

            OnSignCompleted?.Invoke(CurrentTargetSign);
            OnStatsChanged?.Invoke();

            AdvanceToNextSign();
        }

        private void AdvanceToNextSign()
        {
            var level = _levels[CurrentLevelIndex];
            CurrentSignIndex++;

            if (CurrentSignIndex >= level.targetSigns.Count)
            {
                OnLevelCompleted?.Invoke(CurrentLevelIndex);
                if (CurrentLevelIndex + 1 < _levels.Count)
                {
                    StartLevel(CurrentLevelIndex + 1);
                }
                else
                {
                    IsAllLevelsComplete = true;
                    CurrentTargetSign = string.Empty;
                    _dynamicRecognizer?.SetActiveLabels(null);
                    OnTargetSignChanged?.Invoke(CurrentTargetSign);
                }
                return;
            }

            SetCurrentTargetSign();
        }

        private void SetCurrentTargetSign()
        {
            var level = _levels[CurrentLevelIndex];
            if (level.targetSigns == null || level.targetSigns.Count == 0)
            {
                CurrentTargetSign = string.Empty;
            }
            else
            {
                CurrentTargetSign = level.targetSigns[CurrentSignIndex];
            }

            HoldProgress = 0f;
            OnTargetSignChanged?.Invoke(CurrentTargetSign);
            OnHoldProgressChanged?.Invoke(HoldProgress);
        }

        private void GetBestPrediction(out string bestSign, out float bestConf)
        {
            bestSign = "None";
            bestConf = 0f;

            if (_staticRecognizer != null && _staticRecognizer.PredictedSign != "None" && _staticRecognizer.Confidence > bestConf)
            {
                bestSign = _staticRecognizer.PredictedSign;
                bestConf = _staticRecognizer.Confidence;
            }

            if (_dynamicRecognizer != null && _dynamicRecognizer.PredictedDynamicSign != "None" && _dynamicRecognizer.DynamicConfidence > bestConf)
            {
                bestSign = _dynamicRecognizer.PredictedDynamicSign;
                bestConf = _dynamicRecognizer.DynamicConfidence;
            }
        }
    }
}
