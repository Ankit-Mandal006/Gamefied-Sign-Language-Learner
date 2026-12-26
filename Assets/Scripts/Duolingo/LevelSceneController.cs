using System;
using System.Collections.Generic;
using SignLanguageLearner.Hand3D;
using SignLanguageLearner.HandTracking;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SignLanguageLearner.Duolingo
{
    /// <summary>
    /// Runs a single dedicated level scene (e.g. Level01_SayHello.unity) using editable Prefabs.
    /// Open any level scene in Unity to tweak its LessonDataAsset, UI layout, colors, or thresholds directly.
    /// </summary>
    public class LevelSceneController : MonoBehaviour
    {
        [Header("Level Configuration")]
        [SerializeField] private LessonDataAsset _lessonData;
        [SerializeField] private UnitCatalogAsset _catalog;
        [SerializeField] private string _nextSceneName;

        [Header("Tracking & 3D Services")]
        [SerializeField] private HandTrackerService _handTracker;
        [SerializeField] private KeyframeSignRecognizer _keyframeRecognizer;
        [SerializeField] private GestureRecognizer _staticRecognizer;
        [SerializeField] private DynamicGestureRecognizer _dynamicRecognizer;
        [SerializeField] private Hand3DDemoPlayer _demoPlayer;
        [SerializeField] private DuolingoAudioFX _audio;

        [Header("Gameplay Tuning")]
        [SerializeField, Range(0f, 1f)] private float _passConfidence = 0.45f;
        [SerializeField] private float _holdDurationSeconds = 0.9f;
        [SerializeField] private float _holdDecayRate = 1.25f;

        [Header("Header & Prompt UI (Editable in Prefab)")]
        [SerializeField] private Button _closeButton;
        [SerializeField] private Image _progressFill;
        [SerializeField] private TextMeshProUGUI _heartsText;
        [SerializeField] private Image _typeBadgeBg;
        [SerializeField] private TextMeshProUGUI _typeBadgeText;
        [SerializeField] private TextMeshProUGUI _promptText;
        [SerializeField] private TextMeshProUGUI _tipText;

        [Header("Sequence UI")]
        [SerializeField] private GameObject _sequenceRow;
        [SerializeField] private RectTransform _sequenceChipsParent;

        [Header("MCQ UI")]
        [SerializeField] private GameObject _mcqArea;
        [SerializeField] private RectTransform _demoSlotMcq;
        [SerializeField] private TactileButtonView[] _mcqChoices = new TactileButtonView[4];

        [Header("Signing UI")]
        [SerializeField] private GameObject _signArea;
        [SerializeField] private RectTransform _demoSlotSign;
        [SerializeField] private GameObject _hiddenGuidePlaceholder;
        [SerializeField] private Button _peekHintButton;
        [SerializeField] private RectTransform _webcamSlot;
        [SerializeField] private RectTransform _webcamViewRect;
        [SerializeField] private Image _detectPillBg;
        [SerializeField] private TextMeshProUGUI _detectPillText;
        [SerializeField] private Image _holdFill;
        [SerializeField] private TextMeshProUGUI _holdLabel;
        [SerializeField] private Button _skipButton;

        [Header("Shared 3D Demo Card")]
        [SerializeField] private Demo3DCardUI _demoCard;

        [Header("Feedback Drawer")]
        [SerializeField] private GameObject _feedbackDrawer;
        [SerializeField] private Image _feedbackBg;
        [SerializeField] private TextMeshProUGUI _feedbackTitle;
        [SerializeField] private TextMeshProUGUI _feedbackBody;
        [SerializeField] private TactileButtonView _feedbackContinueBtn;

        [Header("Lesson Complete Overlay")]
        [SerializeField] private GameObject _completePanel;
        [SerializeField] private RectTransform _completeBadge;
        [SerializeField] private TextMeshProUGUI _completeTitle;
        [SerializeField] private TextMeshProUGUI _completeXpText;
        [SerializeField] private TextMeshProUGUI _completeAccText;
        [SerializeField] private TextMeshProUGUI _completeStreakText;
        [SerializeField] private TextMeshProUGUI _completeWordsText;
        [SerializeField] private Button _completeHomeButton;
        [SerializeField] private Button _completeNextButton;

        [Header("Out of Hearts Modal")]
        [SerializeField] private GameObject _heartsModal;
        [SerializeField] private Button _refillHeartsButton;
        [SerializeField] private Button _heartsHomeButton;

        private readonly PlayerProgressStore _progress = new PlayerProgressStore();
        private LessonData _runtimeLesson;
        private int _exerciseIndex;
        private int _sequenceIndex;
        private int _correctCount;
        private int _attemptCount;
        private int _sessionXp;
        private float _holdProgress;
        private bool _hintPeeking;
        private bool _awaitingContinue;
        private bool _isComplete;
        private float _completeAnimTime;
        private string _recognitionTarget;
        private readonly List<string> _automatedLabels = new List<string>();

        private void Awake()
        {
            _progress.Load();

            if (_keyframeRecognizer == null && _handTracker != null)
            {
                _keyframeRecognizer = _handTracker.gameObject.GetComponent<KeyframeSignRecognizer>()
                    ?? _handTracker.gameObject.AddComponent<KeyframeSignRecognizer>();
            }
            if (_keyframeRecognizer != null) _keyframeRecognizer.BindTracker(_handTracker);

            if (_audio == null)
            {
                _audio = GetComponent<DuolingoAudioFX>() ?? gameObject.AddComponent<DuolingoAudioFX>();
            }

            if (_demoPlayer != null)
            {
                if (_dynamicRecognizer != null) _demoPlayer.SetRecognizer(_dynamicRecognizer);
                if (_keyframeRecognizer != null) _demoPlayer.SetKeyframeRecognizer(_keyframeRecognizer);
            }

            if (_demoCard != null)
            {
                _demoCard.BindServices(_demoPlayer, _audio);
            }

            WireButtons();
        }

        private void Start()
        {
            if (_lessonData == null)
            {
                Debug.LogError("[LevelSceneController] No LessonDataAsset assigned on this level scene!");
                return;
            }

            _runtimeLesson = _lessonData.ToRuntimeData();

            if (_progress.Data.hearts <= 0)
            {
                ShowOutOfHearts();
                return;
            }

            StartLesson();
        }

        private void Update()
        {
            if (_isComplete && _completeBadge != null)
            {
                _completeAnimTime += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(_completeAnimTime * 2.4f);
                float pop = 1f + Mathf.Sin(t * Mathf.PI) * 0.16f * (1f - t);
                _completeBadge.localScale = Vector3.one * Mathf.Lerp(0.5f, pop, t);
                return;
            }

            if (_awaitingContinue && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space)))
            {
                OnContinueClicked();
                return;
            }

            if (_runtimeLesson == null || _awaitingContinue || _isComplete) return;
            if (_heartsModal != null && _heartsModal.activeSelf) return;

            UpdateActiveExercise();
        }

        public void ReturnToHome()
        {
            if (_audio != null) _audio.PlayTap();
            _handTracker?.PauseCamera();
            string homeScene = _catalog != null && !string.IsNullOrWhiteSpace(_catalog.homeSceneName)
                ? _catalog.homeSceneName
                : "HomeScene";
            SceneManager.LoadScene(homeScene);
        }

        public void LoadNextLevel()
        {
            if (_audio != null) _audio.PlayTap();
            _handTracker?.PauseCamera();
            if (!string.IsNullOrWhiteSpace(_nextSceneName))
            {
                SceneManager.LoadScene(_nextSceneName);
            }
            else
            {
                ReturnToHome();
            }
        }

        private void StartLesson()
        {
            _exerciseIndex = 0;
            _sequenceIndex = 0;
            _correctCount = 0;
            _attemptCount = 0;
            _sessionXp = 0;
            _holdProgress = 0f;
            _hintPeeking = false;
            _awaitingContinue = false;
            _isComplete = false;

            if (_completePanel != null) _completePanel.SetActive(false);
            if (_heartsModal != null) _heartsModal.SetActive(false);
            HideFeedbackDrawer();
            UpdateHeartsUI();

            _recognitionTarget = null;
            _keyframeRecognizer?.SetActiveLabels(Array.Empty<string>());
            // Automated samples are only eligible for words without a manual recording.
            _automatedLabels.Clear();
            if (_runtimeLesson.focusSigns != null)
            {
                foreach (string word in _runtimeLesson.focusSigns)
                    if (!string.IsNullOrWhiteSpace(word) && !HasManualSign(word))
                        _automatedLabels.Add(word);
            }
            SetAutomatedRecognition(false);
            LoadCurrentExercise();
        }

        private void UpdateActiveExercise()
        {
            if (_exerciseIndex >= _runtimeLesson.exercises.Count) return;
            var ex = _runtimeLesson.exercises[_exerciseIndex];

            if (ex.type == ExerciseType.MultipleChoice)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1)) SubmitMcqChoice(0);
                else if (Input.GetKeyDown(KeyCode.Alpha2)) SubmitMcqChoice(1);
                else if (Input.GetKeyDown(KeyCode.Alpha3)) SubmitMcqChoice(2);
                else if (Input.GetKeyDown(KeyCode.Alpha4)) SubmitMcqChoice(3);
                return;
            }

            string target = GetCurrentTargetSign(ex);
            if (!string.Equals(_recognitionTarget, target, StringComparison.OrdinalIgnoreCase))
            {
                _recognitionTarget = target;
                _keyframeRecognizer?.SetActiveLabels(HasManualSign(target)
                    ? new[] { target } : Array.Empty<string>());
                SetAutomatedRecognition(!HasManualSign(target));
                _holdProgress = 0f;
            }
            GetBestPrediction(target, out string predicted, out float confidence);

            bool isMatch = !string.IsNullOrEmpty(target) &&
                           string.Equals(predicted, target, StringComparison.OrdinalIgnoreCase) &&
                           confidence >= _passConfidence;

            if (_detectPillText != null && _detectPillBg != null)
            {
                int detectedHands = _handTracker != null ? _handTracker.DetectedHandCount : 0;
                int requiredHands = GetRequiredHands(target);

                if (detectedHands == 0)
                {
                    _detectPillText.text = requiredHands >= 2 ? "Show BOTH hands in view" : "Show your hand in view";
                    _detectPillBg.color = DuolingoUITheme.SurfaceAlt;
                }
                else if (requiredHands >= 2 && detectedHands < 2)
                {
                    _detectPillText.text = $"Show BOTH hands ({detectedHands}/2 visible)";
                    _detectPillBg.color = DuolingoUITheme.Orange;
                }
                else if (isMatch)
                {
                    _detectPillText.text = $"MATCH: {DefaultCurriculum.Cap(predicted)} ({confidence:P0})";
                    _detectPillBg.color = DuolingoUITheme.GreenLip;
                }
                else if (_keyframeRecognizer != null && _keyframeRecognizer.HasSign(target) && _keyframeRecognizer.GetCurrentStep(target) > 0)
                {
                    int curStep = _keyframeRecognizer.GetCurrentStep(target);
                    int totSteps = _keyframeRecognizer.GetTotalSteps(target);
                    float left = _keyframeRecognizer.GetStepTimeRemaining(target);
                    _detectPillText.text = $"Step {curStep}/{totSteps} locked! Next frame ({left:F1}s)";
                    _detectPillBg.color = DuolingoUITheme.Orange;
                }
                else if (predicted != "None")
                {
                    _detectPillText.text = $"Seeing: {DefaultCurriculum.Cap(predicted)} ({confidence:P0})";
                    _detectPillBg.color = new Color32(42, 62, 74, 255);
                }
                else
                {
                    _detectPillText.text = requiredHands >= 2 ? "Tracking 2 hands... hold target sign" : "Tracking hand... hold target sign";
                    _detectPillBg.color = new Color32(42, 62, 74, 255);
                }
            }

            if (isMatch)
            {
                // A completed manual sequence already includes every timed checkpoint.
                bool completedSequence = HasManualSign(target) && _keyframeRecognizer.GetTotalSteps(target) > 1;
                _holdProgress = completedSequence ? 1f :
                    Mathf.Clamp01(_holdProgress + Time.deltaTime / Mathf.Max(0.15f, _holdDurationSeconds));
            }
            else if (_holdProgress > 0f)
            {
                _holdProgress = Mathf.Clamp01(_holdProgress - Time.deltaTime * _holdDecayRate);
            }

            UpdateHoldBar();

            if (_holdProgress >= 1f)
            {
                OnSignMatched(ex, target);
            }
        }

        private void LoadCurrentExercise()
        {
            var ex = _runtimeLesson.exercises[_exerciseIndex];
            _recognitionTarget = null;
            SetAutomatedRecognition(false);
            _sequenceIndex = 0;
            _holdProgress = 0f;
            _hintPeeking = false;
            _awaitingContinue = false;
            UpdateHoldBar();

            if (_progressFill != null)
            {
                float p = (float)_exerciseIndex / Mathf.Max(1, _runtimeLesson.exercises.Count);
                _progressFill.fillAmount = Mathf.Max(0.06f, p);
            }

            if (_promptText != null) _promptText.text = ex.prompt;
            if (_tipText != null) _tipText.text = ex.tip;

            if (ex.type == ExerciseType.MultipleChoice)
            {
                _handTracker?.PauseCamera();
                if (_typeBadgeText != null) _typeBadgeText.text = "WATCH 3D & CHOOSE";
                if (_typeBadgeBg != null) _typeBadgeBg.color = DuolingoUITheme.Blue;

                if (_mcqArea != null) _mcqArea.SetActive(true);
                if (_signArea != null) _signArea.SetActive(false);
                if (_sequenceRow != null) _sequenceRow.SetActive(false);
                if (_skipButton != null) _skipButton.gameObject.SetActive(false);

                AttachDemoCardTo(_demoSlotMcq);
                if (_demoCard != null) _demoCard.ShowSign(ex.targetSign, false, "3D LOOP");

                for (int i = 0; i < _mcqChoices.Length; i++)
                {
                    if (_mcqChoices[i] == null) continue;
                    string choiceText = (ex.choices != null && i < ex.choices.Length) ? ex.choices[i] : "";
                    _mcqChoices[i].SetStyle($"{i + 1}.  {choiceText}", DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary);
                }
            }
            else
            {
                if (_webcamViewRect != null && _webcamSlot != null)
                {
                    _webcamViewRect.SetParent(_webcamSlot, false);
                    DuolingoUITheme.Stretch(_webcamViewRect);
                    _webcamViewRect.gameObject.SetActive(true);

                    if (_handTracker != null)
                    {
                        _handTracker.BindDisplay(
                            _webcamViewRect.GetComponent<RawImage>(),
                            _webcamViewRect.GetComponent<AspectRatioFitter>());
                    }
                }

                _handTracker?.ResumeCamera();
                if (_mcqArea != null) _mcqArea.SetActive(false);
                if (_signArea != null) _signArea.SetActive(true);
                if (_skipButton != null) _skipButton.gameObject.SetActive(true);

                string target = GetCurrentTargetSign(ex);
                if (ex.type == ExerciseType.GuidedSign)
                {
                    if (_typeBadgeText != null) _typeBadgeText.text = "GUIDED SIGN";
                    if (_typeBadgeBg != null) _typeBadgeBg.color = DuolingoUITheme.Green;
                    if (_sequenceRow != null) _sequenceRow.SetActive(false);
                    if (_hiddenGuidePlaceholder != null) _hiddenGuidePlaceholder.SetActive(false);
                    AttachDemoCardTo(_demoSlotSign);
                    if (_demoCard != null) _demoCard.ShowSign(target, true, "3D GUIDE");
                }
                else if (ex.type == ExerciseType.UnassistedSign)
                {
                    if (_typeBadgeText != null) _typeBadgeText.text = "FROM MEMORY";
                    if (_typeBadgeBg != null) _typeBadgeBg.color = DuolingoUITheme.Purple;
                    if (_sequenceRow != null) _sequenceRow.SetActive(false);
                    if (_demoCard != null)
                    {
                        _demoCard.gameObject.SetActive(false);
                        _demoPlayer?.PlaySign(target);
                    }
                    if (_hiddenGuidePlaceholder != null) _hiddenGuidePlaceholder.SetActive(true);
                }
                else if (ex.type == ExerciseType.SequenceSign)
                {
                    if (_typeBadgeText != null) _typeBadgeText.text = "SIGN SEQUENCE";
                    if (_typeBadgeBg != null) _typeBadgeBg.color = DuolingoUITheme.Orange;
                    if (_sequenceRow != null) _sequenceRow.SetActive(true);
                    if (_hiddenGuidePlaceholder != null) _hiddenGuidePlaceholder.SetActive(false);
                    AttachDemoCardTo(_demoSlotSign);
                    if (_demoCard != null) _demoCard.ShowSign(target, true, "3D GUIDE");
                    RebuildSequenceChips(ex);
                    if (_promptText != null) _promptText.text = $"Step 1: Sign \"{DefaultCurriculum.Cap(target)}\"";
                }
            }
        }

        private void SubmitMcqChoice(int index)
        {
            if (_awaitingContinue || _runtimeLesson == null) return;
            var ex = _runtimeLesson.exercises[_exerciseIndex];
            _attemptCount++;

            if (index == ex.correctChoiceIndex)
            {
                _correctCount++;
                _sessionXp += 5;
                _progress.RecordSignMastery(ex.targetSign);
                if (_audio != null) _audio.PlayCorrect();

                if (index >= 0 && index < _mcqChoices.Length && _mcqChoices[index] != null)
                {
                    _mcqChoices[index].SetStyle(_mcqChoices[index].labelText.text, DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white);
                }

                ShowFeedbackDrawer(true, "Correct!", $"That 3D animation was \"{DefaultCurriculum.Cap(ex.targetSign)}\"! +5 XP", "CONTINUE");
            }
            else
            {
                _progress.LoseHeart();
                UpdateHeartsUI();
                if (_audio != null) _audio.PlayWrong();

                if (index >= 0 && index < _mcqChoices.Length && _mcqChoices[index] != null)
                {
                    _mcqChoices[index].SetStyle(_mcqChoices[index].labelText.text, DuolingoUITheme.Red, DuolingoUITheme.RedLip, Color.white);
                }

                if (ex.correctChoiceIndex >= 0 && ex.correctChoiceIndex < _mcqChoices.Length && _mcqChoices[ex.correctChoiceIndex] != null)
                {
                    var right = _mcqChoices[ex.correctChoiceIndex];
                    right.SetStyle(right.labelText.text, DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white);
                }

                ShowFeedbackDrawer(false, "Not quite", $"Correct answer: \"{DefaultCurriculum.Cap(ex.targetSign)}\". Watch the loop once more!", "GOT IT");
            }
        }

        private void OnSignMatched(ExerciseData ex, string matchedSign)
        {
            _progress.RecordSignMastery(matchedSign);
            _holdProgress = 0f;
            UpdateHoldBar();

            if (ex.type == ExerciseType.SequenceSign && ex.sequenceSigns != null && _sequenceIndex + 1 < ex.sequenceSigns.Length)
            {
                _sequenceIndex++;
                if (_audio != null) _audio.PlayStep();
                RebuildSequenceChips(ex);
                string next = ex.sequenceSigns[_sequenceIndex];
                if (_promptText != null) _promptText.text = $"Next: Sign \"{DefaultCurriculum.Cap(next)}\"";
                if (_demoCard != null) _demoCard.ShowSign(next, true, "3D GUIDE");
                return;
            }

            _correctCount++;
            _attemptCount++;
            _sessionXp += 10;
            if (_audio != null) _audio.PlayCorrect();

            ShowFeedbackDrawer(
                true,
                "Awesome! Nailed it!",
                ex.type == ExerciseType.SequenceSign
                    ? "You signed the full sequence smoothly! +10 XP"
                    : $"Great form on \"{DefaultCurriculum.Cap(matchedSign)}\"! +10 XP",
                "CONTINUE");
        }

        private void OnSkipClicked()
        {
            if (_awaitingContinue || _runtimeLesson == null) return;
            if (_audio != null) _audio.PlayTap();
            _attemptCount++;
            var ex = _runtimeLesson.exercises[_exerciseIndex];
            _holdProgress = 0f;
            UpdateHoldBar();
            ShowFeedbackDrawer(true, "Skipped for now", $"We'll review \"{DefaultCurriculum.Cap(GetCurrentTargetSign(ex))}\" later!", "CONTINUE");
        }

        private void OnPeekClicked()
        {
            if (_audio != null) _audio.PlayTap();
            _hintPeeking = !_hintPeeking;
            if (_hintPeeking)
            {
                if (_hiddenGuidePlaceholder != null) _hiddenGuidePlaceholder.SetActive(false);
                AttachDemoCardTo(_demoSlotSign);
                var ex = _runtimeLesson.exercises[_exerciseIndex];
                if (_demoCard != null) _demoCard.ShowSign(GetCurrentTargetSign(ex), true, "3D HINT");
            }
            else
            {
                if (_demoCard != null) _demoCard.gameObject.SetActive(false);
                if (_hiddenGuidePlaceholder != null) _hiddenGuidePlaceholder.SetActive(true);
            }
        }

        private void OnContinueClicked()
        {
            if (_audio != null) _audio.PlayTap();
            HideFeedbackDrawer();

            if (_progress.Data.hearts <= 0)
            {
                ShowOutOfHearts();
                return;
            }

            _exerciseIndex++;
            if (_exerciseIndex >= _runtimeLesson.exercises.Count)
            {
                FinishLesson();
                return;
            }

            LoadCurrentExercise();
        }

        private void FinishLesson()
        {
            _isComplete = true;
            _completeAnimTime = 0f;
            int totalXp = _runtimeLesson.xpReward + _sessionXp;
            _progress.MarkLessonCompleted(_runtimeLesson.id, totalXp);
            _handTracker?.PauseCamera();
            _dynamicRecognizer?.SetActiveLabels(null);

            if (_progressFill != null) _progressFill.fillAmount = 1f;
            if (_demoCard != null) _demoCard.gameObject.SetActive(false);
            if (_mcqArea != null) _mcqArea.SetActive(false);
            if (_signArea != null) _signArea.SetActive(false);
            if (_skipButton != null) _skipButton.gameObject.SetActive(false);
            if (_completePanel != null) _completePanel.SetActive(true);

            int accuracy = _attemptCount > 0 ? Mathf.RoundToInt(100f * _correctCount / _attemptCount) : 100;
            if (_completeTitle != null) _completeTitle.text = $"{_runtimeLesson.title} Complete!";
            if (_completeXpText != null) _completeXpText.text = $"+{totalXp} XP";
            if (_completeAccText != null) _completeAccText.text = $"{accuracy}%";
            if (_completeStreakText != null) _completeStreakText.text = $"{_progress.Data.streak} day";
            if (_completeWordsText != null)
            {
                _completeWordsText.text = "Signs practiced: " + string.Join("  •  ", Array.ConvertAll(_runtimeLesson.focusSigns, DefaultCurriculum.Cap));
            }
            if (_completeNextButton != null)
            {
                _completeNextButton.gameObject.SetActive(!string.IsNullOrWhiteSpace(_nextSceneName));
            }

            if (_audio != null) _audio.PlayComplete();
        }

        private void ShowOutOfHearts()
        {
            _handTracker?.PauseCamera();
            if (_heartsModal != null) _heartsModal.SetActive(true);
        }

        private void ShowFeedbackDrawer(bool positive, string title, string body, string buttonLabel)
        {
            _awaitingContinue = true;
            if (_feedbackDrawer != null) _feedbackDrawer.SetActive(true);
            if (_feedbackBg != null) _feedbackBg.color = positive ? DuolingoUITheme.GreenBanner : DuolingoUITheme.RedBanner;
            if (_feedbackTitle != null)
            {
                _feedbackTitle.text = title;
                _feedbackTitle.color = positive ? DuolingoUITheme.Green : DuolingoUITheme.Red;
            }
            if (_feedbackBody != null) _feedbackBody.text = body;
            if (_feedbackContinueBtn != null)
            {
                _feedbackContinueBtn.SetStyle(
                    buttonLabel,
                    positive ? DuolingoUITheme.Green : DuolingoUITheme.Red,
                    positive ? DuolingoUITheme.GreenLip : DuolingoUITheme.RedLip,
                    Color.white);
            }
        }

        private void HideFeedbackDrawer()
        {
            _awaitingContinue = false;
            if (_feedbackDrawer != null) _feedbackDrawer.SetActive(false);
        }

        private void AttachDemoCardTo(RectTransform slot)
        {
            if (_demoCard == null || slot == null) return;
            var rt = _demoCard.GetComponent<RectTransform>();
            rt.SetParent(slot, false);
            DuolingoUITheme.Stretch(rt);
            _demoCard.gameObject.SetActive(true);
        }

        private void UpdateHoldBar()
        {
            if (_holdFill != null) _holdFill.fillAmount = _holdProgress;
            if (_holdLabel != null)
            {
                _holdLabel.text = _holdProgress > 0.02f
                    ? $"HOLD IT... {Mathf.RoundToInt(_holdProgress * 100f)}%"
                    : "MATCH SIGN TO FILL";
            }
        }

        private void UpdateHeartsUI()
        {
            if (_heartsText != null) _heartsText.text = $"HEARTS  {_progress.Data.hearts}";
        }

        private string GetCurrentTargetSign(ExerciseData ex)
        {
            if (ex.type == ExerciseType.SequenceSign && ex.sequenceSigns != null && ex.sequenceSigns.Length > 0)
            {
                return ex.sequenceSigns[Mathf.Clamp(_sequenceIndex, 0, ex.sequenceSigns.Length - 1)];
            }
            return ex.targetSign;
        }

        private bool HasManualSign(string sign) => _keyframeRecognizer != null && _keyframeRecognizer.HasSign(sign);

        private void SetAutomatedRecognition(bool enabled)
        {
            if (_staticRecognizer != null)
            {
                _staticRecognizer.SetActiveLabels(_automatedLabels);
                _staticRecognizer.enabled = enabled;
            }
            if (_dynamicRecognizer != null)
            {
                _dynamicRecognizer.SetActiveLabels(_automatedLabels);
                _dynamicRecognizer.enabled = enabled;
            }
        }

        private int GetRequiredHands(string sign)
        {
            if (HasManualSign(sign) && _keyframeRecognizer.TryGetKeyframes(sign, out var frames))
            {
                int step = Mathf.Clamp(_keyframeRecognizer.GetCurrentStep(sign), 0, frames.Count - 1);
                return Mathf.Clamp(frames[step].handCount, 1, 2);
            }
            return _dynamicRecognizer != null ? _dynamicRecognizer.GetHandCountForSign(sign) : 1;
        }

        private void GetBestPrediction(string target, out string bestSign, out float bestConf)
        {
            bestSign = "None";
            bestConf = 0f;

            if (HasManualSign(target))
            {
                // Never accept an automated prediction for a manually trained target.
                if (string.Equals(_keyframeRecognizer.PredictedSign, target, StringComparison.OrdinalIgnoreCase))
                {
                    bestSign = _keyframeRecognizer.PredictedSign;
                    bestConf = _keyframeRecognizer.Confidence;
                }
                return;
            }

            if (_staticRecognizer != null && _staticRecognizer.PredictedSign != "None" &&
                !HasManualSign(_staticRecognizer.PredictedSign) && _staticRecognizer.Confidence > bestConf)
            {
                bestSign = _staticRecognizer.PredictedSign;
                bestConf = _staticRecognizer.Confidence;
            }

            if (_dynamicRecognizer != null && _dynamicRecognizer.PredictedDynamicSign != "None" &&
                !HasManualSign(_dynamicRecognizer.PredictedDynamicSign) && _dynamicRecognizer.DynamicConfidence > bestConf)
            {
                bestSign = _dynamicRecognizer.PredictedDynamicSign;
                bestConf = _dynamicRecognizer.DynamicConfidence;
            }
        }

        private void RebuildSequenceChips(ExerciseData ex)
        {
            if (_sequenceChipsParent == null) return;
            for (int i = _sequenceChipsParent.childCount - 1; i >= 0; i--)
            {
                Destroy(_sequenceChipsParent.GetChild(i).gameObject);
            }

            if (ex.sequenceSigns == null) return;
            for (int i = 0; i < ex.sequenceSigns.Length; i++)
            {
                bool done = i < _sequenceIndex;
                bool active = i == _sequenceIndex;
                Color bg = done ? DuolingoUITheme.Green : (active ? DuolingoUITheme.Orange : DuolingoUITheme.Surface);
                Color fg = (done || active) ? Color.white : DuolingoUITheme.TextMuted;
                string prefix = done ? "DONE  " : (active ? "NOW  " : "");

                var chip = DuolingoUITheme.CreateRoundedPanel($"Chip_{i}", _sequenceChipsParent, bg);
                var le = chip.gameObject.AddComponent<LayoutElement>();
                le.preferredWidth = 170f;
                le.preferredHeight = 40f;

                var txt = DuolingoUITheme.CreateText("Txt", chip.transform, $"{prefix}{DefaultCurriculum.Cap(ex.sequenceSigns[i])}", 16, fg, FontStyles.Bold, TextAlignmentOptions.Center);
                DuolingoUITheme.Stretch(txt.rectTransform, 6, 6, 2, 2);
            }
        }

        private void WireButtons()
        {
            if (_closeButton != null) _closeButton.onClick.AddListener(ReturnToHome);
            if (_skipButton != null) _skipButton.onClick.AddListener(OnSkipClicked);
            if (_peekHintButton != null) _peekHintButton.onClick.AddListener(OnPeekClicked);
            if (_feedbackContinueBtn != null && _feedbackContinueBtn.button != null)
            {
                _feedbackContinueBtn.button.onClick.AddListener(OnContinueClicked);
            }
            if (_completeHomeButton != null) _completeHomeButton.onClick.AddListener(ReturnToHome);
            if (_completeNextButton != null) _completeNextButton.onClick.AddListener(LoadNextLevel);
            if (_heartsHomeButton != null) _heartsHomeButton.onClick.AddListener(ReturnToHome);
            if (_refillHeartsButton != null)
            {
                _refillHeartsButton.onClick.AddListener(() =>
                {
                    if (_audio != null) _audio.PlayCorrect();
                    _progress.RefillHearts();
                    UpdateHeartsUI();
                    if (_heartsModal != null) _heartsModal.SetActive(false);
                    StartLesson();
                });
            }

            for (int i = 0; i < _mcqChoices.Length; i++)
            {
                int idx = i;
                if (_mcqChoices[i] != null && _mcqChoices[i].button != null)
                {
                    _mcqChoices[i].button.onClick.AddListener(() => SubmitMcqChoice(idx));
                }
            }
        }
    }
}
