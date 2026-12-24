using System;
using System.Collections.Generic;
using SignLanguageLearner.Hand3D;
using SignLanguageLearner.HandTracking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SignLanguageLearner.Duolingo
{
    public enum AppScreen
    {
        HomePath,
        Lesson,
        Dictionary,
        LessonComplete,
        OutOfHearts
    }

    /// <summary>
    /// Full Duolingo-inspired sign language learning game controller & UI builder ("SignLingo").
    /// Connects the live 3D looping hand guide, MediaPipe webcam tracking, DTW recognition,
    /// hearts, XP, daily streak, 4 exercise modes, and a 3D sign dictionary.
    /// </summary>
    public class DuolingoGameApp : MonoBehaviour
    {
        [Header("Core References")]
        [SerializeField] private Canvas _canvas;
        [SerializeField] private HandTrackerService _handTracker;
        [SerializeField] private GestureRecognizer _staticRecognizer;
        [SerializeField] private DynamicGestureRecognizer _dynamicRecognizer;
        [SerializeField] private Hand3DDemoPlayer _demoPlayer;
        [SerializeField] private RectTransform _webcamViewRect;
        [SerializeField] private DuolingoAudioFX _audio;

        [Header("Gameplay Tuning")]
        [SerializeField, Range(0f, 1f)] private float _passConfidence = 0.28f;
        [SerializeField] private float _holdDurationSeconds = 1.0f;
        [SerializeField] private float _holdDecayRate = 1.25f;

        private readonly PlayerProgressStore _progress = new PlayerProgressStore();
        private List<UnitData> _units;

        // Runtime State
        private AppScreen _screen = AppScreen.HomePath;
        private LessonData _activeLesson;
        private int _exerciseIndex;
        private int _sequenceIndex;
        private int _correctCount;
        private int _attemptCount;
        private int _sessionXp;
        private float _holdProgress;
        private bool _hintPeeking;
        private bool _awaitingContinue;
        private bool _lastFeedbackPositive;
        private string _lastFeedbackTitle = string.Empty;
        private string _lastFeedbackBody = string.Empty;
        private string _selectedDictWord = "hello";
        private float _completeAnimTime;

        // Root UI Screens
        private RectTransform _root;
        private GameObject _homeScreen;
        private GameObject _lessonScreen;
        private GameObject _dictScreen;
        private GameObject _completeScreen;
        private GameObject _heartsModal;

        // Shared 3D Demo Card widgets
        private RectTransform _demoCard;
        private RawImage _demoRawImage;
        private TextMeshProUGUI _demoWordTitle;
        private TextMeshProUGUI _demoBadgeText;
        private Image _demoLoopFill;
        private TextMeshProUGUI _slowBtnText;
        private TextMeshProUGUI _pauseBtnText;
        private TextMeshProUGUI _mirrorBtnText;
        private Image _slowBtnFace;
        private Image _mirrorBtnFace;

        // Home UI widgets
        private TextMeshProUGUI _homeStreakText;
        private TextMeshProUGUI _homeXpText;
        private TextMeshProUGUI _homeHeartsText;
        private TextMeshProUGUI _homeDailyGoalText;
        private Image _homeDailyGoalFill;
        private RectTransform _pathContent;
        private readonly List<RectTransform> _pulsingNodes = new List<RectTransform>();

        // Lesson UI widgets
        private Image _lessonProgressFill;
        private TextMeshProUGUI _lessonHeartsText;
        private TextMeshProUGUI _exerciseTypeBadge;
        private Image _exerciseTypeBadgeBg;
        private TextMeshProUGUI _exercisePromptText;
        private TextMeshProUGUI _exerciseTipText;
        private RectTransform _demoSlotMcq;
        private RectTransform _demoSlotSign;
        private RectTransform _demoSlotDict;
        private GameObject _mcqArea;
        private GameObject _signArea;
        private GameObject _hiddenGuidePlaceholder;
        private RectTransform _webcamSlot;
        private Image _holdFill;
        private TextMeshProUGUI _holdLabel;
        private TextMeshProUGUI _liveDetectPillText;
        private Image _liveDetectPillBg;
        private GameObject _sequenceRow;
        private RectTransform _sequenceChipsParent;
        private GameObject _skipBtnObj;
        private readonly Button[] _mcqButtons = new Button[4];
        private readonly Image[] _mcqFaces = new Image[4];
        private readonly Image[] _mcqLips = new Image[4];
        private readonly TextMeshProUGUI[] _mcqLabels = new TextMeshProUGUI[4];

        // Feedback Drawer
        private RectTransform _feedbackDrawer;
        private Image _feedbackBg;
        private TextMeshProUGUI _feedbackTitle;
        private TextMeshProUGUI _feedbackBody;
        private TextMeshProUGUI _feedbackBtnLabel;
        private Image _feedbackBtnFace;
        private Image _feedbackBtnLip;

        // Dictionary UI
        private RectTransform _dictGridContent;
        private TextMeshProUGUI _dictHeaderWord;
        private readonly Dictionary<string, Image> _dictButtonFaces = new Dictionary<string, Image>();

        // Complete UI
        private RectTransform _completeBadge;
        private TextMeshProUGUI _completeXpText;
        private TextMeshProUGUI _completeAccText;
        private TextMeshProUGUI _completeStreakText;
        private TextMeshProUGUI _completeLessonTitle;
        private TextMeshProUGUI _completeWordsText;

        private void Awake()
        {
            _progress.Load();
            _units = DefaultCurriculum.Build();

            if (_audio == null)
            {
                _audio = GetComponent<DuolingoAudioFX>() ?? gameObject.AddComponent<DuolingoAudioFX>();
            }

            if (_demoPlayer == null)
            {
                _demoPlayer = FindObjectOfType<Hand3DDemoPlayer>();
                if (_demoPlayer == null)
                {
                    var demoObj = new GameObject("Hand3DDemoPlayer");
                    _demoPlayer = demoObj.AddComponent<Hand3DDemoPlayer>();
                }
            }
            if (_dynamicRecognizer != null)
            {
                _demoPlayer.SetRecognizer(_dynamicRecognizer);
            }

            if (_canvas == null)
            {
                _canvas = FindObjectOfType<Canvas>();
            }

            if (_webcamViewRect == null && _canvas != null)
            {
                var found = _canvas.transform.Find("Webcam View");
                if (found != null)
                {
                    _webcamViewRect = found.GetComponent<RectTransform>();
                }
            }

            ConfigureCanvasScaler();
            BuildAllUI();
        }

        private void Start()
        {
            ShowHomePath();
        }

        private void Update()
        {
            // Keep 3D demo loop bar and control labels fresh
            if (_demoPlayer != null && _demoCard != null && _demoCard.gameObject.activeInHierarchy)
            {
                if (_demoLoopFill != null)
                {
                    _demoLoopFill.fillAmount = _demoPlayer.LoopProgress;
                }
                if (_demoRawImage != null && _demoRawImage.texture != _demoPlayer.OutputTexture)
                {
                    _demoRawImage.texture = _demoPlayer.OutputTexture;
                }
            }

            // Gentle pulse on active lesson node on the home path
            if (_screen == AppScreen.HomePath && _pulsingNodes.Count > 0)
            {
                float s = 1f + Mathf.Sin(Time.unscaledTime * 3.8f) * 0.055f;
                for (int i = 0; i < _pulsingNodes.Count; i++)
                {
                    if (_pulsingNodes[i] != null)
                    {
                        _pulsingNodes[i].localScale = new Vector3(s, s, 1f);
                    }
                }
            }

            // Smooth pop animation on lesson complete badge
            if (_screen == AppScreen.LessonComplete && _completeBadge != null)
            {
                _completeAnimTime += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(_completeAnimTime * 2.4f);
                float pop = 1f + Mathf.Sin(t * Mathf.PI) * 0.16f * (1f - t);
                _completeBadge.localScale = Vector3.one * Mathf.Lerp(0.5f, pop, t);
            }

            // Keyboard shortcuts for snappy testing
            if (_awaitingContinue && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space)))
            {
                OnContinueClicked();
                return;
            }

            if (_screen == AppScreen.Lesson && !_awaitingContinue && _activeLesson != null)
            {
                UpdateActiveExercise();
            }
        }

        private void UpdateActiveExercise()
        {
            var ex = _activeLesson.exercises[_exerciseIndex];

            if (ex.type == ExerciseType.MultipleChoice)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1)) SubmitMcqChoice(0);
                else if (Input.GetKeyDown(KeyCode.Alpha2)) SubmitMcqChoice(1);
                else if (Input.GetKeyDown(KeyCode.Alpha3)) SubmitMcqChoice(2);
                else if (Input.GetKeyDown(KeyCode.Alpha4)) SubmitMcqChoice(3);
                return;
            }

            // Camera signing modes: Guided, Unassisted, Sequence
            string target = GetCurrentTargetSign(ex);
            GetBestPrediction(out string predicted, out float confidence);

            bool isMatch = !string.IsNullOrEmpty(target) &&
                           string.Equals(predicted, target, StringComparison.OrdinalIgnoreCase) &&
                           confidence >= _passConfidence;

            if (_liveDetectPillText != null)
            {
                bool hasHand = _handTracker != null && _handTracker.IsHandDetected;
                if (!hasHand)
                {
                    _liveDetectPillText.text = "Show your hand in view";
                    _liveDetectPillBg.color = DuolingoUITheme.SurfaceAlt;
                }
                else if (isMatch)
                {
                    _liveDetectPillText.text = $"MATCH: {DefaultCurriculum.Cap(predicted)} ({confidence:P0})";
                    _liveDetectPillBg.color = DuolingoUITheme.GreenLip;
                }
                else if (predicted != "None")
                {
                    _liveDetectPillText.text = $"Seeing: {DefaultCurriculum.Cap(predicted)} ({confidence:P0})";
                    _liveDetectPillBg.color = new Color32(42, 62, 74, 255);
                }
                else
                {
                    _liveDetectPillText.text = "Tracking hand... hold target sign";
                    _liveDetectPillBg.color = new Color32(42, 62, 74, 255);
                }
            }

            if (isMatch)
            {
                _holdProgress = Mathf.Clamp01(_holdProgress + Time.deltaTime / Mathf.Max(0.15f, _holdDurationSeconds));
            }
            else if (_holdProgress > 0f)
            {
                _holdProgress = Mathf.Clamp01(_holdProgress - Time.deltaTime * _holdDecayRate);
            }

            UpdateHoldBarVisual();

            if (_holdProgress >= 1f)
            {
                OnSignMatched(ex, target);
            }
        }

        private void OnSignMatched(ExerciseData ex, string matchedSign)
        {
            _progress.RecordSignMastery(matchedSign);
            _holdProgress = 0f;
            UpdateHoldBarVisual();

            if (ex.type == ExerciseType.SequenceSign && ex.sequenceSigns != null && _sequenceIndex + 1 < ex.sequenceSigns.Length)
            {
                _sequenceIndex++;
                _audio.PlayStep();
                RebuildSequenceChips(ex);
                string next = ex.sequenceSigns[_sequenceIndex];
                _exercisePromptText.text = $"Next: Sign \"{DefaultCurriculum.Cap(next)}\"";
                _demoPlayer.PlaySign(next);
                _demoWordTitle.text = DefaultCurriculum.Cap(next);
                return;
            }

            _correctCount++;
            _attemptCount++;
            _sessionXp += 10;
            _audio.PlayCorrect();

            ShowFeedbackDrawer(
                true,
                "Awesome! Nailed it!",
                ex.type == ExerciseType.SequenceSign
                    ? "You signed the full sequence smoothly! +10 XP"
                    : $"Great form on \"{DefaultCurriculum.Cap(matchedSign)}\"! +10 XP",
                "CONTINUE");
        }

        private void SubmitMcqChoice(int index)
        {
            if (_awaitingContinue || _activeLesson == null)
            {
                return;
            }

            var ex = _activeLesson.exercises[_exerciseIndex];
            _attemptCount++;

            bool isCorrect = index == ex.correctChoiceIndex;
            if (isCorrect)
            {
                _correctCount++;
                _sessionXp += 5;
                _progress.RecordSignMastery(ex.targetSign);
                _audio.PlayCorrect();

                _mcqFaces[index].color = DuolingoUITheme.Green;
                _mcqLips[index].color = DuolingoUITheme.GreenLip;
                _mcqLabels[index].color = Color.white;

                ShowFeedbackDrawer(true, "Correct!", $"That 3D animation was \"{DefaultCurriculum.Cap(ex.targetSign)}\"! +5 XP", "CONTINUE");
            }
            else
            {
                _progress.LoseHeart();
                UpdateHeaderStats();
                _audio.PlayWrong();

                _mcqFaces[index].color = DuolingoUITheme.Red;
                _mcqLips[index].color = DuolingoUITheme.RedLip;
                _mcqLabels[index].color = Color.white;

                if (ex.correctChoiceIndex >= 0 && ex.correctChoiceIndex < 4)
                {
                    _mcqFaces[ex.correctChoiceIndex].color = DuolingoUITheme.Green;
                    _mcqLips[ex.correctChoiceIndex].color = DuolingoUITheme.GreenLip;
                    _mcqLabels[ex.correctChoiceIndex].color = Color.white;
                }

                ShowFeedbackDrawer(false, "Not quite", $"Correct answer: \"{DefaultCurriculum.Cap(ex.targetSign)}\". Watch the loop once more!", "GOT IT");
            }
        }

        private void OnSkipExerciseClicked()
        {
            if (_awaitingContinue || _activeLesson == null)
            {
                return;
            }

            _audio.PlayTap();
            _attemptCount++;
            var ex = _activeLesson.exercises[_exerciseIndex];
            _holdProgress = 0f;
            UpdateHoldBarVisual();
            ShowFeedbackDrawer(true, "Skipped for now", $"We'll review \"{DefaultCurriculum.Cap(GetCurrentTargetSign(ex))}\" later!", "CONTINUE");
        }

        private void OnContinueClicked()
        {
            _audio.PlayTap();
            HideFeedbackDrawer();

            if (_progress.Data.hearts <= 0)
            {
                ShowOutOfHearts();
                return;
            }

            _exerciseIndex++;
            if (_exerciseIndex >= _activeLesson.exercises.Count)
            {
                FinishLesson();
                return;
            }

            LoadCurrentExercise();
        }

        private void FinishLesson()
        {
            int totalXp = _activeLesson.xpReward + _sessionXp;
            _progress.MarkLessonCompleted(_activeLesson.id, totalXp);
            _handTracker?.PauseCamera();
            _dynamicRecognizer?.SetActiveLabels(null);

            _screen = AppScreen.LessonComplete;
            SetActiveScreen(_completeScreen);
            _demoCard.gameObject.SetActive(false);
            _completeAnimTime = 0f;

            int accuracy = _attemptCount > 0 ? Mathf.RoundToInt(100f * _correctCount / _attemptCount) : 100;
            _completeLessonTitle.text = $"{_activeLesson.title} Complete!";
            _completeXpText.text = $"+{totalXp} XP";
            _completeAccText.text = $"{accuracy}%";
            _completeStreakText.text = $"{_progress.Data.streak} day";
            _completeWordsText.text = "Signs practiced: " + string.Join("  •  ", Array.ConvertAll(_activeLesson.focusSigns, DefaultCurriculum.Cap));

            _audio.PlayComplete();
        }

        private void ShowHomePath()
        {
            _screen = AppScreen.HomePath;
            _awaitingContinue = false;
            HideFeedbackDrawer();
            SetActiveScreen(_homeScreen);
            _demoCard.gameObject.SetActive(false);
            _handTracker?.PauseCamera();
            _dynamicRecognizer?.SetActiveLabels(null);
            UpdateHeaderStats();
            RebuildPathNodes();
        }

        private void ShowDictionary()
        {
            _audio.PlayTap();
            _screen = AppScreen.Dictionary;
            HideFeedbackDrawer();
            SetActiveScreen(_dictScreen);
            _handTracker?.PauseCamera();
            AttachDemoCardTo(_demoSlotDict, true);
            SelectDictionaryWord(_selectedDictWord);
        }

        private void ShowOutOfHearts()
        {
            _screen = AppScreen.OutOfHearts;
            _handTracker?.PauseCamera();
            _heartsModal.SetActive(true);
        }

        private void StartLesson(LessonData lesson)
        {
            if (_progress.Data.hearts <= 0)
            {
                _audio.PlayWrong();
                ShowOutOfHearts();
                return;
            }

            _audio.PlayTap();
            _activeLesson = lesson;
            _exerciseIndex = 0;
            _sequenceIndex = 0;
            _correctCount = 0;
            _attemptCount = 0;
            _sessionXp = 0;
            _holdProgress = 0f;
            _hintPeeking = false;
            _awaitingContinue = false;

            _screen = AppScreen.Lesson;
            SetActiveScreen(_lessonScreen);
            HideFeedbackDrawer();
            UpdateHeaderStats();

            // Scope DTW recognition to only the active lesson's focus signs for high accuracy & speed
            _dynamicRecognizer?.SetActiveLabels(lesson.focusSigns);

            LoadCurrentExercise();
        }

        private void LoadCurrentExercise()
        {
            var ex = _activeLesson.exercises[_exerciseIndex];
            _sequenceIndex = 0;
            _holdProgress = 0f;
            _hintPeeking = false;
            _awaitingContinue = false;
            UpdateHoldBarVisual();

            float progress = (float)_exerciseIndex / Mathf.Max(1, _activeLesson.exercises.Count);
            _lessonProgressFill.fillAmount = Mathf.Max(0.06f, progress);
            _exercisePromptText.text = ex.prompt;
            _exerciseTipText.text = ex.tip;

            if (ex.type == ExerciseType.MultipleChoice)
            {
                _handTracker?.PauseCamera();
                _exerciseTypeBadge.text = "WATCH 3D & CHOOSE";
                _exerciseTypeBadgeBg.color = DuolingoUITheme.Blue;

                _mcqArea.SetActive(true);
                _signArea.SetActive(false);
                _sequenceRow.SetActive(false);
                _skipBtnObj.SetActive(false);

                AttachDemoCardTo(_demoSlotMcq, false);
                _demoPlayer.PlaySign(ex.targetSign);
                _demoWordTitle.text = "???";
                _demoBadgeText.text = _demoPlayer.IsPlayingFallback ? "HINT POSE" : "3D LOOP";

                for (int i = 0; i < 4; i++)
                {
                    _mcqLabels[i].text = $"{i + 1}.  {ex.choices[i]}";
                    _mcqFaces[i].color = DuolingoUITheme.Surface;
                    _mcqLips[i].color = DuolingoUITheme.Border;
                    _mcqLabels[i].color = DuolingoUITheme.TextPrimary;
                }
            }
            else
            {
                _handTracker?.ResumeCamera();
                _mcqArea.SetActive(false);
                _signArea.SetActive(true);
                _skipBtnObj.SetActive(true);

                // Reparent existing live Webcam View + skeleton overlay into the right card
                if (_webcamViewRect != null && _webcamSlot != null)
                {
                    _webcamViewRect.SetParent(_webcamSlot, false);
                    DuolingoUITheme.Stretch(_webcamViewRect, 0, 0, 0, 0);
                    _webcamViewRect.gameObject.SetActive(true);
                }

                string target = GetCurrentTargetSign(ex);
                _demoPlayer.PlaySign(target);
                _demoWordTitle.text = DefaultCurriculum.Cap(target);
                _demoBadgeText.text = _demoPlayer.IsPlayingFallback ? "HINT POSE" : "3D GUIDE";

                if (ex.type == ExerciseType.GuidedSign)
                {
                    _exerciseTypeBadge.text = "GUIDED SIGN";
                    _exerciseTypeBadgeBg.color = DuolingoUITheme.Green;
                    _sequenceRow.SetActive(false);
                    _hiddenGuidePlaceholder.SetActive(false);
                    AttachDemoCardTo(_demoSlotSign, true);
                }
                else if (ex.type == ExerciseType.UnassistedSign)
                {
                    _exerciseTypeBadge.text = "FROM MEMORY";
                    _exerciseTypeBadgeBg.color = DuolingoUITheme.Purple;
                    _sequenceRow.SetActive(false);
                    _demoCard.gameObject.SetActive(false);
                    _hiddenGuidePlaceholder.SetActive(true);
                }
                else if (ex.type == ExerciseType.SequenceSign)
                {
                    _exerciseTypeBadge.text = "SIGN SEQUENCE";
                    _exerciseTypeBadgeBg.color = DuolingoUITheme.Orange;
                    _sequenceRow.SetActive(true);
                    _hiddenGuidePlaceholder.SetActive(false);
                    AttachDemoCardTo(_demoSlotSign, true);
                    RebuildSequenceChips(ex);
                    _exercisePromptText.text = $"Step 1: Sign \"{DefaultCurriculum.Cap(target)}\"";
                }
            }
        }

        private void OnPeekHintClicked()
        {
            _audio.PlayTap();
            _hintPeeking = !_hintPeeking;
            if (_hintPeeking)
            {
                _hiddenGuidePlaceholder.SetActive(false);
                AttachDemoCardTo(_demoSlotSign, true);
            }
            else
            {
                _demoCard.gameObject.SetActive(false);
                _hiddenGuidePlaceholder.SetActive(true);
            }
        }

        private void AttachDemoCardTo(RectTransform slot, bool showWordTitle)
        {
            if (_demoCard == null || slot == null) return;
            _demoCard.SetParent(slot, false);
            DuolingoUITheme.Stretch(_demoCard, 0, 0, 0, 0);
            _demoCard.gameObject.SetActive(true);
            _demoWordTitle.gameObject.SetActive(showWordTitle);
            RefreshDemoControlVisuals();
        }

        private void RefreshDemoControlVisuals()
        {
            if (_demoPlayer == null) return;
            _slowBtnText.text = _demoPlayer.IsSlowMotion ? "0.5x ON" : "0.5x SLOW";
            _slowBtnFace.color = _demoPlayer.IsSlowMotion ? DuolingoUITheme.Gold : DuolingoUITheme.SurfaceAlt;
            _slowBtnText.color = _demoPlayer.IsSlowMotion ? DuolingoUITheme.BgDark : DuolingoUITheme.TextPrimary;

            _pauseBtnText.text = _demoPlayer.IsPaused ? "PLAY" : "PAUSE";

            _mirrorBtnText.text = _demoPlayer.IsMirrored ? "MIRROR: ON" : "MIRROR: OFF";
            _mirrorBtnFace.color = _demoPlayer.IsMirrored ? DuolingoUITheme.Blue : DuolingoUITheme.SurfaceAlt;
        }

        private void ShowFeedbackDrawer(bool positive, string title, string body, string buttonLabel)
        {
            _awaitingContinue = true;
            _lastFeedbackPositive = positive;
            _lastFeedbackTitle = title;
            _lastFeedbackBody = body;

            _feedbackDrawer.gameObject.SetActive(true);
            _feedbackBg.color = positive ? DuolingoUITheme.GreenBanner : DuolingoUITheme.RedBanner;
            _feedbackTitle.text = title;
            _feedbackTitle.color = positive ? DuolingoUITheme.Green : DuolingoUITheme.Red;
            _feedbackBody.text = body;
            _feedbackBtnLabel.text = buttonLabel;
            _feedbackBtnFace.color = positive ? DuolingoUITheme.Green : DuolingoUITheme.Red;
            _feedbackBtnLip.color = positive ? DuolingoUITheme.GreenLip : DuolingoUITheme.RedLip;
        }

        private void HideFeedbackDrawer()
        {
            _awaitingContinue = false;
            if (_feedbackDrawer != null)
            {
                _feedbackDrawer.gameObject.SetActive(false);
            }
        }

        private void UpdateHoldBarVisual()
        {
            if (_holdFill != null)
            {
                _holdFill.fillAmount = _holdProgress;
            }
            if (_holdLabel != null)
            {
                _holdLabel.text = _holdProgress > 0.02f
                    ? $"HOLD IT... {Mathf.RoundToInt(_holdProgress * 100f)}%"
                    : "MATCH SIGN TO FILL";
            }
        }

        private void UpdateHeaderStats()
        {
            var d = _progress.Data;
            if (_homeStreakText != null) _homeStreakText.text = $"STREAK  {d.streak}";
            if (_homeXpText != null) _homeXpText.text = $"XP  {d.xp}";
            if (_homeHeartsText != null) _homeHeartsText.text = $"HEARTS  {d.hearts}/{d.maxHearts}";
            if (_lessonHeartsText != null) _lessonHeartsText.text = $"HEARTS  {d.hearts}";
            if (_homeDailyGoalText != null) _homeDailyGoalText.text = $"Daily Goal: {d.dailyXp} / {d.dailyXpGoal} XP";
            if (_homeDailyGoalFill != null) _homeDailyGoalFill.fillAmount = Mathf.Clamp01((float)d.dailyXp / Mathf.Max(1, d.dailyXpGoal));
        }

        private void SetActiveScreen(GameObject target)
        {
            _homeScreen.SetActive(target == _homeScreen);
            _lessonScreen.SetActive(target == _lessonScreen);
            _dictScreen.SetActive(target == _dictScreen);
            _completeScreen.SetActive(target == _completeScreen);
            _heartsModal.SetActive(false);
        }

        private string GetCurrentTargetSign(ExerciseData ex)
        {
            if (ex.type == ExerciseType.SequenceSign && ex.sequenceSigns != null && ex.sequenceSigns.Length > 0)
            {
                return ex.sequenceSigns[Mathf.Clamp(_sequenceIndex, 0, ex.sequenceSigns.Length - 1)];
            }
            return ex.targetSign;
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

        private void RebuildSequenceChips(ExerciseData ex)
        {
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

        private void SelectDictionaryWord(string word)
        {
            _selectedDictWord = word;
            _demoPlayer.PlaySign(word);
            _demoWordTitle.text = DefaultCurriculum.Cap(word);
            _demoBadgeText.text = _demoPlayer.IsPlayingFallback ? "HINT POSE" : "3D LOOP";
            if (_dictHeaderWord != null)
            {
                _dictHeaderWord.text = $"Sign: {DefaultCurriculum.Cap(word)}";
            }

            foreach (var kv in _dictButtonFaces)
            {
                kv.Value.color = string.Equals(kv.Key, word, StringComparison.OrdinalIgnoreCase)
                    ? DuolingoUITheme.Blue
                    : DuolingoUITheme.Surface;
            }
        }

        // ------------------------------------------------------------------
        // Procedural Duolingo UI Construction
        // ------------------------------------------------------------------

        private void ConfigureCanvasScaler()
        {
            if (_canvas == null) return;
            var scaler = _canvas.GetComponent<CanvasScaler>();
            if (scaler != null)
            {
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1280, 720);
                scaler.matchWidthOrHeight = 0.5f;
            }
        }

        private void BuildAllUI()
        {
            var oldRoot = _canvas.transform.Find("SignLingo_Root");
            if (oldRoot != null)
            {
                Destroy(oldRoot.gameObject);
            }

            _root = DuolingoUITheme.CreateRect("SignLingo_Root", _canvas.transform);
            DuolingoUITheme.Stretch(_root);

            var bg = _root.gameObject.AddComponent<Image>();
            bg.color = DuolingoUITheme.BgDark;

            BuildHomeScreen();
            BuildLessonScreen();
            BuildDictionaryScreen();
            BuildCompleteScreen();
            BuildHeartsModal();
            BuildSharedDemoCard();

            // Put Webcam View temporarily safe inside root until a signing lesson opens
            if (_webcamViewRect != null)
            {
                _webcamViewRect.SetParent(_root, false);
                _webcamViewRect.gameObject.SetActive(false);
            }
        }

        private void BuildHomeScreen()
        {
            _homeScreen = DuolingoUITheme.CreateRect("HomePathScreen", _root).gameObject;
            DuolingoUITheme.Stretch(_homeScreen.GetComponent<RectTransform>());

            // Header bar
            var header = DuolingoUITheme.CreateRoundedPanel("TopBar", _homeScreen.transform, DuolingoUITheme.SurfaceAlt);
            var hrt = header.rectTransform;
            hrt.anchorMin = new Vector2(0, 1);
            hrt.anchorMax = new Vector2(1, 1);
            hrt.pivot = new Vector2(0.5f, 1);
            hrt.sizeDelta = new Vector2(0, 78);
            hrt.anchoredPosition = Vector2.zero;

            var logo = DuolingoUITheme.CreateText("Logo", header.transform, "SignLingo", 30, DuolingoUITheme.Green, FontStyles.Bold, TextAlignmentOptions.Left);
            logo.rectTransform.anchorMin = new Vector2(0, 0);
            logo.rectTransform.anchorMax = new Vector2(0, 1);
            logo.rectTransform.pivot = new Vector2(0, 0.5f);
            logo.rectTransform.anchoredPosition = new Vector2(28, 0);
            logo.rectTransform.sizeDelta = new Vector2(220, 0);

            // Stats pills
            var statsRow = DuolingoUITheme.CreateRect("StatsRow", header.transform);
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

            _homeStreakText = CreateStatPill(statsRow, "StreakPill", DuolingoUITheme.Orange, "STREAK  0");
            _homeXpText = CreateStatPill(statsRow, "XpPill", DuolingoUITheme.Gold, "XP  0");
            _homeHeartsText = CreateStatPill(statsRow, "HeartsPill", DuolingoUITheme.Red, "HEARTS  5/5");

            // 3D Dictionary button in header right
            var dictBtn = DuolingoUITheme.CreateTactileButton(
                "DictButton", header.transform, "3D SIGNS",
                DuolingoUITheme.Blue, DuolingoUITheme.BlueLip, Color.white, 16,
                ShowDictionary, out _, out _, out _, 4f);
            var drt = dictBtn.GetComponent<RectTransform>();
            drt.anchorMin = new Vector2(1, 0.5f);
            drt.anchorMax = new Vector2(1, 0.5f);
            drt.pivot = new Vector2(1, 0.5f);
            drt.anchoredPosition = new Vector2(-24, 0);
            drt.sizeDelta = new Vector2(148, 46);

            // Daily Goal strip
            var goalBar = DuolingoUITheme.CreateRoundedPanel("DailyGoal", _homeScreen.transform, DuolingoUITheme.Surface);
            var grt = goalBar.rectTransform;
            grt.anchorMin = new Vector2(0.5f, 1);
            grt.anchorMax = new Vector2(0.5f, 1);
            grt.pivot = new Vector2(0.5f, 1);
            grt.anchoredPosition = new Vector2(0, -90);
            grt.sizeDelta = new Vector2(680, 46);

            _homeDailyGoalText = DuolingoUITheme.CreateText("GoalTxt", goalBar.transform, "Daily Goal: 0 / 50 XP", 16, DuolingoUITheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Left);
            _homeDailyGoalText.rectTransform.anchorMin = new Vector2(0, 0);
            _homeDailyGoalText.rectTransform.anchorMax = new Vector2(0.45f, 1);
            _homeDailyGoalText.rectTransform.offsetMin = new Vector2(18, 0);
            _homeDailyGoalText.rectTransform.offsetMax = Vector2.zero;

            var goalTrack = DuolingoUITheme.CreateRoundedPanel("GoalTrack", goalBar.transform, DuolingoUITheme.BgDark);
            goalTrack.rectTransform.anchorMin = new Vector2(0.42f, 0.5f);
            goalTrack.rectTransform.anchorMax = new Vector2(0.97f, 0.5f);
            goalTrack.rectTransform.sizeDelta = new Vector2(0, 16);

            var goalFill = DuolingoUITheme.CreateRoundedPanel("GoalFill", goalTrack.transform, DuolingoUITheme.Gold);
            DuolingoUITheme.Stretch(goalFill.rectTransform);
            goalFill.type = Image.Type.Filled;
            goalFill.fillMethod = Image.FillMethod.Horizontal;
            goalFill.fillAmount = 0f;
            _homeDailyGoalFill = goalFill;

            // Scrollable Duolingo Path
            var scrollGo = DuolingoUITheme.CreateRect("PathScroll", _homeScreen.transform);
            DuolingoUITheme.Stretch(scrollGo, 0, 0, 148, 0);
            var scrollRect = scrollGo.gameObject.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 36f;

            var viewport = DuolingoUITheme.CreateRect("Viewport", scrollGo);
            DuolingoUITheme.Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            scrollRect.viewport = viewport;

            _pathContent = DuolingoUITheme.CreateRect("Content", viewport);
            _pathContent.anchorMin = new Vector2(0.5f, 1);
            _pathContent.anchorMax = new Vector2(0.5f, 1);
            _pathContent.pivot = new Vector2(0.5f, 1);
            _pathContent.sizeDelta = new Vector2(760, 1600);
            scrollRect.content = _pathContent;
        }

        private TextMeshProUGUI CreateStatPill(Transform parent, string name, Color accent, string initial)
        {
            var pill = DuolingoUITheme.CreateRoundedPanel(name, parent, DuolingoUITheme.Surface);
            var txt = DuolingoUITheme.CreateText("Txt", pill.transform, initial, 16, accent, FontStyles.Bold, TextAlignmentOptions.Center);
            DuolingoUITheme.Stretch(txt.rectTransform, 6, 6, 2, 2);
            return txt;
        }

        private void RebuildPathNodes()
        {
            _pulsingNodes.Clear();
            for (int i = _pathContent.childCount - 1; i >= 0; i--)
            {
                Destroy(_pathContent.GetChild(i).gameObject);
            }

            float y = -20f;
            bool foundFirstIncomplete = false;
            int nodeCounter = 0;

            for (int u = 0; u < _units.Count; u++)
            {
                var unit = _units[u];

                // Unit banner card
                var banner = DuolingoUITheme.CreateRoundedPanel($"UnitBanner_{u}", _pathContent, unit.accentColor);
                var brt = banner.rectTransform;
                brt.anchorMin = new Vector2(0.5f, 1);
                brt.anchorMax = new Vector2(0.5f, 1);
                brt.pivot = new Vector2(0.5f, 1);
                brt.anchoredPosition = new Vector2(0, y);
                brt.sizeDelta = new Vector2(680, 84);

                var uLabel = DuolingoUITheme.CreateText("UnitLabel", banner.transform, unit.title, 14, new Color(1, 1, 1, 0.85f), FontStyles.Bold);
                uLabel.rectTransform.anchorMin = new Vector2(0, 0.5f);
                uLabel.rectTransform.anchorMax = new Vector2(1, 1);
                uLabel.rectTransform.offsetMin = new Vector2(24, 0);
                uLabel.rectTransform.offsetMax = new Vector2(-24, -10);

                var uDesc = DuolingoUITheme.CreateText("UnitDesc", banner.transform, unit.description, 24, Color.white, FontStyles.Bold);
                uDesc.rectTransform.anchorMin = new Vector2(0, 0);
                uDesc.rectTransform.anchorMax = new Vector2(1, 0.6f);
                uDesc.rectTransform.offsetMin = new Vector2(24, 10);
                uDesc.rectTransform.offsetMax = Vector2.zero;

                y -= 118f;

                // Winding staggered circular lesson nodes
                float[] offsets = { -95f, 95f };
                for (int l = 0; l < unit.lessons.Count; l++)
                {
                    var lesson = unit.lessons[l];
                    bool completed = _progress.IsLessonCompleted(lesson.id);
                    bool isCurrent = !completed && !foundFirstIncomplete;
                    if (isCurrent) foundFirstIncomplete = true;
                    // Allow playing all lessons so learner can jump anywhere for practice, while highlighting next!
                    Color face = completed ? DuolingoUITheme.Gold : (isCurrent ? unit.accentColor : DuolingoUITheme.Surface);
                    Color lip = completed ? DuolingoUITheme.GoldLip : (isCurrent ? unit.accentLipColor : DuolingoUITheme.Border);
                    Color textCol = (completed || isCurrent) ? Color.white : DuolingoUITheme.TextMuted;

                    float xOffset = offsets[nodeCounter % offsets.Length];
                    nodeCounter++;

                    var nodeBtn = DuolingoUITheme.CreateTactileButton(
                        $"LessonNode_{lesson.id}",
                        _pathContent,
                        completed ? "DONE" : (isCurrent ? "START" : $"{u + 1}.{l + 1}"),
                        face, lip, textCol, 18,
                        () => StartLesson(lesson),
                        out _, out _, out _, 9f, circular: true);

                    var nrt = nodeBtn.GetComponent<RectTransform>();
                    nrt.anchorMin = new Vector2(0.5f, 1);
                    nrt.anchorMax = new Vector2(0.5f, 1);
                    nrt.pivot = new Vector2(0.5f, 0.5f);
                    nrt.anchoredPosition = new Vector2(xOffset, y - 42f);
                    nrt.sizeDelta = new Vector2(102, 102);

                    if (isCurrent)
                    {
                        _pulsingNodes.Add(nrt);
                    }

                    // Side caption label
                    bool labelOnRight = xOffset <= 0;
                    var capPanel = DuolingoUITheme.CreateRoundedPanel($"Caption_{lesson.id}", _pathContent, DuolingoUITheme.Surface);
                    var crt = capPanel.rectTransform;
                    crt.anchorMin = new Vector2(0.5f, 1);
                    crt.anchorMax = new Vector2(0.5f, 1);
                    crt.pivot = new Vector2(labelOnRight ? 0 : 1, 0.5f);
                    crt.anchoredPosition = new Vector2(xOffset + (labelOnRight ? 68 : -68), y - 42f);
                    crt.sizeDelta = new Vector2(230, 62);

                    var capTitle = DuolingoUITheme.CreateText("T", capPanel.transform, lesson.title, 18, DuolingoUITheme.TextPrimary, FontStyles.Bold);
                    capTitle.rectTransform.anchorMin = new Vector2(0, 0.45f);
                    capTitle.rectTransform.anchorMax = new Vector2(1, 1);
                    capTitle.rectTransform.offsetMin = new Vector2(14, 0);
                    capTitle.rectTransform.offsetMax = new Vector2(-10, -6);

                    var capSub = DuolingoUITheme.CreateText("S", capPanel.transform, lesson.subtitle, 13, DuolingoUITheme.TextMuted);
                    capSub.rectTransform.anchorMin = new Vector2(0, 0);
                    capSub.rectTransform.anchorMax = new Vector2(1, 0.52f);
                    capSub.rectTransform.offsetMin = new Vector2(14, 6);
                    capSub.rectTransform.offsetMax = new Vector2(-10, 0);

                    y -= 130f;
                }

                y -= 24f;
            }

            _pathContent.sizeDelta = new Vector2(760, Mathf.Abs(y) + 80f);
        }

        private void BuildLessonScreen()
        {
            _lessonScreen = DuolingoUITheme.CreateRect("LessonScreen", _root).gameObject;
            DuolingoUITheme.Stretch(_lessonScreen.GetComponent<RectTransform>());

            // Top bar: Close X, Progress Bar, Hearts
            var top = DuolingoUITheme.CreateRect("LessonTopBar", _lessonScreen.transform);
            top.anchorMin = new Vector2(0, 1);
            top.anchorMax = new Vector2(1, 1);
            top.pivot = new Vector2(0.5f, 1);
            top.anchoredPosition = new Vector2(0, -14);
            top.sizeDelta = new Vector2(-60, 50);

            var closeBtn = DuolingoUITheme.CreateTactileButton("CloseBtn", top, "X", DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextMuted, 20, ShowHomePath, out _, out _, out _, 4f);
            var crt = closeBtn.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0, 0.5f);
            crt.anchorMax = new Vector2(0, 0.5f);
            crt.pivot = new Vector2(0, 0.5f);
            crt.sizeDelta = new Vector2(46, 46);

            var track = DuolingoUITheme.CreateRoundedPanel("ProgressTrack", top, DuolingoUITheme.Surface);
            track.rectTransform.anchorMin = new Vector2(0, 0.5f);
            track.rectTransform.anchorMax = new Vector2(1, 0.5f);
            track.rectTransform.offsetMin = new Vector2(68, -11);
            track.rectTransform.offsetMax = new Vector2(-150, 11);
            track.gameObject.AddComponent<RectMask2D>();

            var fill = DuolingoUITheme.CreateRoundedPanel("ProgressFill", track.transform, DuolingoUITheme.Green);
            DuolingoUITheme.Stretch(fill.rectTransform);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillAmount = 0.1f;
            _lessonProgressFill = fill;

            _lessonHeartsText = DuolingoUITheme.CreateText("Hearts", top, "HEARTS  5", 18, DuolingoUITheme.Red, FontStyles.Bold, TextAlignmentOptions.Right);
            _lessonHeartsText.rectTransform.anchorMin = new Vector2(1, 0);
            _lessonHeartsText.rectTransform.anchorMax = new Vector2(1, 1);
            _lessonHeartsText.rectTransform.pivot = new Vector2(1, 0.5f);
            _lessonHeartsText.rectTransform.sizeDelta = new Vector2(130, 0);

            // Badge + Prompt + Tip
            _exerciseTypeBadgeBg = DuolingoUITheme.CreateRoundedPanel("Badge", _lessonScreen.transform, DuolingoUITheme.Blue);
            var brt = _exerciseTypeBadgeBg.rectTransform;
            brt.anchorMin = new Vector2(0.5f, 1);
            brt.anchorMax = new Vector2(0.5f, 1);
            brt.pivot = new Vector2(0.5f, 1);
            brt.anchoredPosition = new Vector2(0, -72);
            brt.sizeDelta = new Vector2(220, 32);
            _exerciseTypeBadge = DuolingoUITheme.CreateText("BadgeText", _exerciseTypeBadgeBg.transform, "WATCH 3D & CHOOSE", 13, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            DuolingoUITheme.Stretch(_exerciseTypeBadge.rectTransform);

            _exercisePromptText = DuolingoUITheme.CreateText("Prompt", _lessonScreen.transform, "Which ASL sign is this?", 30, DuolingoUITheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Center);
            _exercisePromptText.rectTransform.anchorMin = new Vector2(0.1f, 1);
            _exercisePromptText.rectTransform.anchorMax = new Vector2(0.9f, 1);
            _exercisePromptText.rectTransform.pivot = new Vector2(0.5f, 1);
            _exercisePromptText.rectTransform.anchoredPosition = new Vector2(0, -108);
            _exercisePromptText.rectTransform.sizeDelta = new Vector2(0, 44);

            _exerciseTipText = DuolingoUITheme.CreateText("Tip", _lessonScreen.transform, "", 15, DuolingoUITheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.Center);
            _exerciseTipText.rectTransform.anchorMin = new Vector2(0.1f, 1);
            _exerciseTipText.rectTransform.anchorMax = new Vector2(0.9f, 1);
            _exerciseTipText.rectTransform.pivot = new Vector2(0.5f, 1);
            _exerciseTipText.rectTransform.anchoredPosition = new Vector2(0, -150);
            _exerciseTipText.rectTransform.sizeDelta = new Vector2(0, 26);

            // Sequence chips row
            _sequenceRow = DuolingoUITheme.CreateRect("SequenceRow", _lessonScreen.transform).gameObject;
            var srt = _sequenceRow.GetComponent<RectTransform>();
            srt.anchorMin = new Vector2(0.5f, 1);
            srt.anchorMax = new Vector2(0.5f, 1);
            srt.pivot = new Vector2(0.5f, 1);
            srt.anchoredPosition = new Vector2(0, -176);
            srt.sizeDelta = new Vector2(560, 44);
            _sequenceChipsParent = srt;
            var sHlg = _sequenceRow.AddComponent<HorizontalLayoutGroup>();
            sHlg.spacing = 12;
            sHlg.childAlignment = TextAnchor.MiddleCenter;
            sHlg.childControlWidth = false;
            sHlg.childControlHeight = false;

            // --- MCQ AREA ---
            _mcqArea = DuolingoUITheme.CreateRect("McqArea", _lessonScreen.transform).gameObject;
            DuolingoUITheme.Stretch(_mcqArea.GetComponent<RectTransform>(), 80, 80, 174, 112);

            _demoSlotMcq = DuolingoUITheme.CreateRect("DemoSlotMcq", _mcqArea.transform);
            _demoSlotMcq.anchorMin = new Vector2(0.5f, 0.37f);
            _demoSlotMcq.anchorMax = new Vector2(0.5f, 1f);
            _demoSlotMcq.pivot = new Vector2(0.5f, 0.5f);
            _demoSlotMcq.sizeDelta = new Vector2(400, -4);

            var grid = DuolingoUITheme.CreateRect("ChoicesGrid", _mcqArea.transform);
            grid.anchorMin = new Vector2(0.5f, 0);
            grid.anchorMax = new Vector2(0.5f, 0.34f);
            grid.pivot = new Vector2(0.5f, 0);
            grid.sizeDelta = new Vector2(680, -4);
            var glg = grid.gameObject.AddComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(326, 62);
            glg.spacing = new Vector2(20, 12);
            glg.childAlignment = TextAnchor.MiddleCenter;

            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                _mcqButtons[i] = DuolingoUITheme.CreateTactileButton(
                    $"Choice_{i}", grid, $"Choice {i + 1}",
                    DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 21,
                    () => SubmitMcqChoice(idx),
                    out _mcqLabels[i], out _mcqFaces[i], out _mcqLips[i], 6f);
            }

            // --- SIGNING AREA (Guided / Unassisted / Sequence) ---
            _signArea = DuolingoUITheme.CreateRect("SignArea", _lessonScreen.transform).gameObject;
            DuolingoUITheme.Stretch(_signArea.GetComponent<RectTransform>(), 60, 60, 224, 118);

            // Left: 3D guide slot (or hidden memory placeholder)
            _demoSlotSign = DuolingoUITheme.CreateRect("DemoSlotSign", _signArea.transform);
            _demoSlotSign.anchorMin = new Vector2(0, 0);
            _demoSlotSign.anchorMax = new Vector2(0.47f, 1);
            _demoSlotSign.offsetMin = Vector2.zero;
            _demoSlotSign.offsetMax = Vector2.zero;

            _hiddenGuidePlaceholder = DuolingoUITheme.CreateRoundedPanel("HiddenGuide", _demoSlotSign, DuolingoUITheme.Surface).gameObject;
            DuolingoUITheme.Stretch(_hiddenGuidePlaceholder.GetComponent<RectTransform>());
            var hTitle = DuolingoUITheme.CreateText("HT", _hiddenGuidePlaceholder.transform, "MEMORY MODE", 26, DuolingoUITheme.Purple, FontStyles.Bold, TextAlignmentOptions.Center);
            hTitle.rectTransform.anchorMin = new Vector2(0.1f, 0.56f);
            hTitle.rectTransform.anchorMax = new Vector2(0.9f, 0.78f);
            var hSub = DuolingoUITheme.CreateText("HS", _hiddenGuidePlaceholder.transform, "The 3D guide is hidden.\nForm the sign from memory!", 17, DuolingoUITheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.Center);
            hSub.rectTransform.anchorMin = new Vector2(0.1f, 0.36f);
            hSub.rectTransform.anchorMax = new Vector2(0.9f, 0.56f);
            var peekBtn = DuolingoUITheme.CreateTactileButton("PeekBtn", _hiddenGuidePlaceholder.transform, "PEEK 3D HINT", DuolingoUITheme.Blue, DuolingoUITheme.BlueLip, Color.white, 17, OnPeekHintClicked, out _, out _, out _, 5f);
            var prt = peekBtn.GetComponent<RectTransform>();
            prt.anchorMin = new Vector2(0.5f, 0.22f);
            prt.anchorMax = new Vector2(0.5f, 0.22f);
            prt.sizeDelta = new Vector2(210, 50);

            // Right: Live webcam card + hold meter
            var camCard = DuolingoUITheme.CreateRoundedPanel("WebcamCard", _signArea.transform, DuolingoUITheme.Surface);
            camCard.rectTransform.anchorMin = new Vector2(0.50f, 0);
            camCard.rectTransform.anchorMax = new Vector2(1f, 1);
            camCard.rectTransform.offsetMin = Vector2.zero;
            camCard.rectTransform.offsetMax = Vector2.zero;

            _webcamSlot = DuolingoUITheme.CreateRect("WebcamSlot", camCard.transform);
            DuolingoUITheme.Stretch(_webcamSlot, 12, 12, 46, 62);
            _webcamSlot.gameObject.AddComponent<RectMask2D>();

            _liveDetectPillBg = DuolingoUITheme.CreateRoundedPanel("DetectPill", camCard.transform, DuolingoUITheme.SurfaceAlt);
            _liveDetectPillBg.rectTransform.anchorMin = new Vector2(0.5f, 1);
            _liveDetectPillBg.rectTransform.anchorMax = new Vector2(0.5f, 1);
            _liveDetectPillBg.rectTransform.pivot = new Vector2(0.5f, 1);
            _liveDetectPillBg.rectTransform.anchoredPosition = new Vector2(0, -10);
            _liveDetectPillBg.rectTransform.sizeDelta = new Vector2(360, 30);
            _liveDetectPillText = DuolingoUITheme.CreateText("Txt", _liveDetectPillBg.transform, "Show your hand in view", 15, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            DuolingoUITheme.Stretch(_liveDetectPillText.rectTransform, 6, 6, 2, 2);

            var holdTrack = DuolingoUITheme.CreateRoundedPanel("HoldTrack", camCard.transform, DuolingoUITheme.BgDark);
            holdTrack.rectTransform.anchorMin = new Vector2(0, 0);
            holdTrack.rectTransform.anchorMax = new Vector2(1, 0);
            holdTrack.rectTransform.pivot = new Vector2(0.5f, 0);
            holdTrack.rectTransform.offsetMin = new Vector2(14, 14);
            holdTrack.rectTransform.offsetMax = new Vector2(-14, 50);

            _holdFill = DuolingoUITheme.CreateRoundedPanel("HoldFill", holdTrack.transform, DuolingoUITheme.Green);
            DuolingoUITheme.Stretch(_holdFill.rectTransform);
            _holdFill.type = Image.Type.Filled;
            _holdFill.fillMethod = Image.FillMethod.Horizontal;
            _holdFill.fillAmount = 0f;

            _holdLabel = DuolingoUITheme.CreateText("HoldLabel", holdTrack.transform, "MATCH SIGN TO FILL", 16, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            DuolingoUITheme.Stretch(_holdLabel.rectTransform);

            // Bottom footer bar (Skip button)
            var skipBtn = DuolingoUITheme.CreateTactileButton(
                "SkipBtn", _lessonScreen.transform, "CAN'T SIGN RIGHT NOW? SKIP",
                DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextMuted, 15,
                OnSkipExerciseClicked, out _, out _, out _, 4f);
            _skipBtnObj = skipBtn.gameObject;
            var skrt = skipBtn.GetComponent<RectTransform>();
            skrt.anchorMin = new Vector2(0.5f, 0);
            skrt.anchorMax = new Vector2(0.5f, 0);
            skrt.pivot = new Vector2(0.5f, 0);
            skrt.anchoredPosition = new Vector2(0, 26);
            skrt.sizeDelta = new Vector2(310, 48);

            // --- DUOLINGO FEEDBACK DRAWER ---
            _feedbackDrawer = DuolingoUITheme.CreateRect("FeedbackDrawer", _lessonScreen.transform);
            _feedbackDrawer.anchorMin = new Vector2(0, 0);
            _feedbackDrawer.anchorMax = new Vector2(1, 0);
            _feedbackDrawer.pivot = new Vector2(0.5f, 0);
            _feedbackDrawer.sizeDelta = new Vector2(0, 118);
            _feedbackBg = _feedbackDrawer.gameObject.AddComponent<Image>();
            _feedbackBg.color = DuolingoUITheme.GreenBanner;

            _feedbackTitle = DuolingoUITheme.CreateText("Title", _feedbackDrawer, "Awesome!", 28, DuolingoUITheme.Green, FontStyles.Bold);
            _feedbackTitle.rectTransform.anchorMin = new Vector2(0, 0.5f);
            _feedbackTitle.rectTransform.anchorMax = new Vector2(0.7f, 1);
            _feedbackTitle.rectTransform.offsetMin = new Vector2(48, 0);
            _feedbackTitle.rectTransform.offsetMax = new Vector2(0, -16);

            _feedbackBody = DuolingoUITheme.CreateText("Body", _feedbackDrawer, "", 18, DuolingoUITheme.TextPrimary);
            _feedbackBody.rectTransform.anchorMin = new Vector2(0, 0);
            _feedbackBody.rectTransform.anchorMax = new Vector2(0.7f, 0.55f);
            _feedbackBody.rectTransform.offsetMin = new Vector2(48, 16);
            _feedbackBody.rectTransform.offsetMax = Vector2.zero;

            var contBtn = DuolingoUITheme.CreateTactileButton(
                "ContinueBtn", _feedbackDrawer, "CONTINUE",
                DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white, 20,
                OnContinueClicked, out _feedbackBtnLabel, out _feedbackBtnFace, out _feedbackBtnLip, 6f);
            var ctRt = contBtn.GetComponent<RectTransform>();
            ctRt.anchorMin = new Vector2(1, 0.5f);
            ctRt.anchorMax = new Vector2(1, 0.5f);
            ctRt.pivot = new Vector2(1, 0.5f);
            ctRt.anchoredPosition = new Vector2(-48, 0);
            ctRt.sizeDelta = new Vector2(220, 58);

            _feedbackDrawer.gameObject.SetActive(false);
        }

        private void BuildSharedDemoCard()
        {
            var card = DuolingoUITheme.CreateRoundedPanel("Demo3DCard", _root, DuolingoUITheme.Surface);
            _demoCard = card.rectTransform;

            // Live 3D RenderTexture RawImage (aspect-locked 1:1 so the hand is never squished)
            var previewContainer = DuolingoUITheme.CreateRect("PreviewContainer", _demoCard);
            DuolingoUITheme.Stretch(previewContainer, 10, 10, 40, 58);
            previewContainer.gameObject.AddComponent<Image>().color = new Color(0.08f, 0.14f, 0.18f, 1f);
            previewContainer.gameObject.AddComponent<RectMask2D>();

            var rawRect = DuolingoUITheme.CreateRect("Hand3DPreview", previewContainer);
            DuolingoUITheme.Stretch(rawRect);
            var arf = rawRect.gameObject.AddComponent<AspectRatioFitter>();
            arf.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            arf.aspectRatio = 1f;
            _demoRawImage = rawRect.gameObject.AddComponent<RawImage>();
            _demoRawImage.texture = _demoPlayer.OutputTexture;
            var drag = previewContainer.gameObject.AddComponent<Hand3DDragOrbit>();
            drag.Initialize(_demoPlayer);

            // Word title top-left
            _demoWordTitle = DuolingoUITheme.CreateText("WordTitle", _demoCard, "Hello", 22, Color.white, FontStyles.Bold);
            _demoWordTitle.rectTransform.anchorMin = new Vector2(0, 1);
            _demoWordTitle.rectTransform.anchorMax = new Vector2(0.68f, 1);
            _demoWordTitle.rectTransform.pivot = new Vector2(0, 1);
            _demoWordTitle.rectTransform.offsetMin = new Vector2(16, -38);
            _demoWordTitle.rectTransform.offsetMax = new Vector2(0, -8);

            // Badge top-right
            var badge = DuolingoUITheme.CreateRoundedPanel("LoopBadge", _demoCard, DuolingoUITheme.Blue);
            badge.rectTransform.anchorMin = new Vector2(1, 1);
            badge.rectTransform.anchorMax = new Vector2(1, 1);
            badge.rectTransform.pivot = new Vector2(1, 1);
            badge.rectTransform.anchoredPosition = new Vector2(-12, -9);
            badge.rectTransform.sizeDelta = new Vector2(104, 26);
            _demoBadgeText = DuolingoUITheme.CreateText("Txt", badge.transform, "3D LOOP", 12, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            DuolingoUITheme.Stretch(_demoBadgeText.rectTransform);

            // Subtle drag hint
            var hint = DuolingoUITheme.CreateText("DragHint", _demoCard, "Drag to rotate 3D", 12, new Color(1, 1, 1, 0.55f), FontStyles.Italic, TextAlignmentOptions.Right);
            hint.rectTransform.anchorMin = new Vector2(0.5f, 0);
            hint.rectTransform.anchorMax = new Vector2(1, 0);
            hint.rectTransform.pivot = new Vector2(1, 0);
            hint.rectTransform.anchoredPosition = new Vector2(-16, 60);
            hint.rectTransform.sizeDelta = new Vector2(160, 20);

            // Loop progress bar
            var loopTrack = DuolingoUITheme.CreateRoundedPanel("LoopTrack", _demoCard, DuolingoUITheme.BgDark);
            loopTrack.rectTransform.anchorMin = new Vector2(0, 0);
            loopTrack.rectTransform.anchorMax = new Vector2(1, 0);
            loopTrack.rectTransform.offsetMin = new Vector2(14, 48);
            loopTrack.rectTransform.offsetMax = new Vector2(-14, 54);

            _demoLoopFill = DuolingoUITheme.CreateRoundedPanel("LoopFill", loopTrack.transform, DuolingoUITheme.Blue);
            DuolingoUITheme.Stretch(_demoLoopFill.rectTransform);
            _demoLoopFill.type = Image.Type.Filled;
            _demoLoopFill.fillMethod = Image.FillMethod.Horizontal;
            _demoLoopFill.fillAmount = 0f;

            // Control pills row (Slow-Mo, Pause, Mirror)
            var controls = DuolingoUITheme.CreateRect("Controls", _demoCard);
            controls.anchorMin = new Vector2(0, 0);
            controls.anchorMax = new Vector2(1, 0);
            controls.offsetMin = new Vector2(12, 8);
            controls.offsetMax = new Vector2(-12, 42);
            var hlg = controls.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            DuolingoUITheme.CreateTactileButton("SlowBtn", controls, "0.5x SLOW", DuolingoUITheme.SurfaceAlt, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 12,
                () => { _audio.PlayTap(); _demoPlayer.ToggleSlowMotion(); RefreshDemoControlVisuals(); },
                out _slowBtnText, out _slowBtnFace, out _, 3f);

            DuolingoUITheme.CreateTactileButton("PauseBtn", controls, "PAUSE", DuolingoUITheme.SurfaceAlt, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 12,
                () => { _audio.PlayTap(); _demoPlayer.TogglePause(); RefreshDemoControlVisuals(); },
                out _pauseBtnText, out _, out _, 3f);

            DuolingoUITheme.CreateTactileButton("MirrorBtn", controls, "MIRROR: ON", DuolingoUITheme.Blue, DuolingoUITheme.BlueLip, Color.white, 12,
                () => { _audio.PlayTap(); _demoPlayer.ToggleMirror(); RefreshDemoControlVisuals(); },
                out _mirrorBtnText, out _mirrorBtnFace, out _, 3f);

            _demoCard.gameObject.SetActive(false);
        }

        private void BuildDictionaryScreen()
        {
            _dictScreen = DuolingoUITheme.CreateRect("DictionaryScreen", _root).gameObject;
            DuolingoUITheme.Stretch(_dictScreen.GetComponent<RectTransform>());

            // Header
            var top = DuolingoUITheme.CreateRoundedPanel("DictTop", _dictScreen.transform, DuolingoUITheme.SurfaceAlt);
            top.rectTransform.anchorMin = new Vector2(0, 1);
            top.rectTransform.anchorMax = new Vector2(1, 1);
            top.rectTransform.pivot = new Vector2(0.5f, 1);
            top.rectTransform.sizeDelta = new Vector2(0, 74);

            var backBtn = DuolingoUITheme.CreateTactileButton("BackBtn", top.transform, "BACK", DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 16, ShowHomePath, out _, out _, out _, 4f);
            var brt = backBtn.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(0, 0.5f);
            brt.anchorMax = new Vector2(0, 0.5f);
            brt.pivot = new Vector2(0, 0.5f);
            brt.anchoredPosition = new Vector2(24, 0);
            brt.sizeDelta = new Vector2(110, 44);

            _dictHeaderWord = DuolingoUITheme.CreateText("DictHeader", top.transform, "3D ASL Sign Library", 26, DuolingoUITheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Center);
            DuolingoUITheme.Stretch(_dictHeaderWord.rectTransform, 150, 150, 0, 0);

            // Left: 3D preview slot
            _demoSlotDict = DuolingoUITheme.CreateRect("DemoSlotDict", _dictScreen.transform);
            _demoSlotDict.anchorMin = new Vector2(0, 0);
            _demoSlotDict.anchorMax = new Vector2(0.46f, 1);
            _demoSlotDict.offsetMin = new Vector2(36, 32);
            _demoSlotDict.offsetMax = new Vector2(-12, -96);

            // Right: scrollable word grid
            var scrollObj = DuolingoUITheme.CreateRect("DictScroll", _dictScreen.transform);
            scrollObj.anchorMin = new Vector2(0.48f, 0);
            scrollObj.anchorMax = new Vector2(1, 1);
            scrollObj.offsetMin = new Vector2(8, 32);
            scrollObj.offsetMax = new Vector2(-36, -96);

            var scroll = scrollObj.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.scrollSensitivity = 36f;

            var vp = DuolingoUITheme.CreateRect("Viewport", scrollObj);
            DuolingoUITheme.Stretch(vp);
            vp.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = vp;

            _dictGridContent = DuolingoUITheme.CreateRect("GridContent", vp);
            _dictGridContent.anchorMin = new Vector2(0, 1);
            _dictGridContent.anchorMax = new Vector2(1, 1);
            _dictGridContent.pivot = new Vector2(0.5f, 1);

            var glg = _dictGridContent.gameObject.AddComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(170, 56);
            glg.spacing = new Vector2(12, 12);
            glg.padding = new RectOffset(6, 6, 6, 6);
            glg.childAlignment = TextAnchor.UpperCenter;

            var csf = _dictGridContent.gameObject.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = _dictGridContent;

            _dictButtonFaces.Clear();
            var allWords = new List<string>();
            foreach (var u in _units)
            {
                foreach (var l in u.lessons)
                {
                    foreach (var w in l.focusSigns)
                    {
                        if (!allWords.Contains(w)) allWords.Add(w);
                    }
                }
            }

            foreach (var word in allWords)
            {
                string captured = word;
                DuolingoUITheme.CreateTactileButton(
                    $"Word_{captured}", _dictGridContent, DefaultCurriculum.Cap(captured),
                    DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary, 17,
                    () => { _audio.PlayTap(); SelectDictionaryWord(captured); },
                    out _, out var face, out _, 5f);
                _dictButtonFaces[captured] = face;
            }
        }

        private void BuildCompleteScreen()
        {
            _completeScreen = DuolingoUITheme.CreateRect("LessonCompleteScreen", _root).gameObject;
            DuolingoUITheme.Stretch(_completeScreen.GetComponent<RectTransform>());

            var badgeImg = DuolingoUITheme.CreateRect("TrophyCircle", _completeScreen.transform).gameObject.AddComponent<Image>();
            badgeImg.sprite = DuolingoUITheme.CircleSprite;
            badgeImg.color = DuolingoUITheme.Gold;
            _completeBadge = badgeImg.rectTransform;
            _completeBadge.anchorMin = new Vector2(0.5f, 0.72f);
            _completeBadge.anchorMax = new Vector2(0.5f, 0.72f);
            _completeBadge.sizeDelta = new Vector2(146, 146);

            var starTxt = DuolingoUITheme.CreateText("Star", badgeImg.transform, "STAR", 34, DuolingoUITheme.BgDark, FontStyles.Bold, TextAlignmentOptions.Center);
            DuolingoUITheme.Stretch(starTxt.rectTransform);

            _completeLessonTitle = DuolingoUITheme.CreateText("Title", _completeScreen.transform, "Lesson Complete!", 38, DuolingoUITheme.Gold, FontStyles.Bold, TextAlignmentOptions.Center);
            _completeLessonTitle.rectTransform.anchorMin = new Vector2(0.1f, 0.50f);
            _completeLessonTitle.rectTransform.anchorMax = new Vector2(0.9f, 0.60f);

            var statsRow = DuolingoUITheme.CreateRect("Stats", _completeScreen.transform);
            statsRow.anchorMin = new Vector2(0.5f, 0.36f);
            statsRow.anchorMax = new Vector2(0.5f, 0.36f);
            statsRow.sizeDelta = new Vector2(640, 100);
            var hlg = statsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 20;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            _completeXpText = CreateRewardCard(statsRow, "XP EARNED", DuolingoUITheme.Gold);
            _completeAccText = CreateRewardCard(statsRow, "ACCURACY", DuolingoUITheme.Green);
            _completeStreakText = CreateRewardCard(statsRow, "STREAK", DuolingoUITheme.Orange);

            _completeWordsText = DuolingoUITheme.CreateText("Words", _completeScreen.transform, "", 18, DuolingoUITheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.Center);
            _completeWordsText.rectTransform.anchorMin = new Vector2(0.1f, 0.22f);
            _completeWordsText.rectTransform.anchorMax = new Vector2(0.9f, 0.30f);

            var doneBtn = DuolingoUITheme.CreateTactileButton("DoneBtn", _completeScreen.transform, "CONTINUE TO PATH", DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white, 22, ShowHomePath, out _, out _, out _, 7f);
            var drt = doneBtn.GetComponent<RectTransform>();
            drt.anchorMin = new Vector2(0.5f, 0.12f);
            drt.anchorMax = new Vector2(0.5f, 0.12f);
            drt.sizeDelta = new Vector2(320, 64);
        }

        private TextMeshProUGUI CreateRewardCard(Transform parent, string title, Color accent)
        {
            var card = DuolingoUITheme.CreateRoundedPanel(title, parent, DuolingoUITheme.Surface);
            var header = DuolingoUITheme.CreateRoundedPanel("H", card.transform, accent);
            header.rectTransform.anchorMin = new Vector2(0, 0.62f);
            header.rectTransform.anchorMax = new Vector2(1, 1);
            header.rectTransform.offsetMin = Vector2.zero;
            header.rectTransform.offsetMax = Vector2.zero;

            var ht = DuolingoUITheme.CreateText("HT", header.transform, title, 14, DuolingoUITheme.BgDark, FontStyles.Bold, TextAlignmentOptions.Center);
            DuolingoUITheme.Stretch(ht.rectTransform);

            var val = DuolingoUITheme.CreateText("Val", card.transform, "-", 28, accent, FontStyles.Bold, TextAlignmentOptions.Center);
            val.rectTransform.anchorMin = new Vector2(0, 0);
            val.rectTransform.anchorMax = new Vector2(1, 0.62f);
            return val;
        }

        private void BuildHeartsModal()
        {
            _heartsModal = DuolingoUITheme.CreateRect("OutOfHeartsModal", _root).gameObject;
            DuolingoUITheme.Stretch(_heartsModal.GetComponent<RectTransform>());
            var dim = _heartsModal.AddComponent<Image>();
            dim.color = new Color(0, 0, 0, 0.72f);

            var card = DuolingoUITheme.CreateRoundedPanel("Card", _heartsModal.transform, DuolingoUITheme.Surface);
            card.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            card.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            card.rectTransform.sizeDelta = new Vector2(460, 290);

            var title = DuolingoUITheme.CreateText("T", card.transform, "Out of Hearts!", 30, DuolingoUITheme.Red, FontStyles.Bold, TextAlignmentOptions.Center);
            title.rectTransform.anchorMin = new Vector2(0.08f, 0.68f);
            title.rectTransform.anchorMax = new Vector2(0.92f, 0.88f);

            var msg = DuolingoUITheme.CreateText("M", card.transform, "Take a quick breather or refill your hearts to keep learning ASL!", 17, DuolingoUITheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.Center);
            msg.rectTransform.anchorMin = new Vector2(0.08f, 0.42f);
            msg.rectTransform.anchorMax = new Vector2(0.92f, 0.68f);

            var refillBtn = DuolingoUITheme.CreateTactileButton("RefillBtn", card.transform, "REFILL HEARTS (FREE)", DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white, 18,
                () =>
                {
                    _audio.PlayCorrect();
                    _progress.RefillHearts();
                    UpdateHeaderStats();
                    _heartsModal.SetActive(false);
                    if (_activeLesson != null) StartLesson(_activeLesson);
                    else ShowHomePath();
                }, out _, out _, out _, 6f);
            var rrt = refillBtn.GetComponent<RectTransform>();
            rrt.anchorMin = new Vector2(0.5f, 0.25f);
            rrt.anchorMax = new Vector2(0.5f, 0.25f);
            rrt.sizeDelta = new Vector2(300, 54);

            var homeBtn = DuolingoUITheme.CreateTactileButton("HomeBtn", card.transform, "BACK TO PATH", DuolingoUITheme.SurfaceAlt, DuolingoUITheme.Border, DuolingoUITheme.TextMuted, 15, ShowHomePath, out _, out _, out _, 4f);
            var hrt = homeBtn.GetComponent<RectTransform>();
            hrt.anchorMin = new Vector2(0.5f, 0.09f);
            hrt.anchorMax = new Vector2(0.5f, 0.09f);
            hrt.sizeDelta = new Vector2(200, 40);

            _heartsModal.SetActive(false);
        }
    }
}
