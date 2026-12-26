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
    /// Dedicated Sign Training scene controller (TrainerScene.unity).
    /// Lets you pick any curriculum word (or type a custom one), capture 1-5 keyframes (1H or 2H),
    /// preview the locked-front 3D robot hand animation live, save to keyframe_signs.json,
    /// live-test the 1.0s step sequence, and export directly into Assets/StreamingAssets for builds.
    /// </summary>
    public class TrainerSceneController : MonoBehaviour
    {
        [Header("Data & Services")]
        [SerializeField] private UnitCatalogAsset _catalog;
        [SerializeField] private HandTrackerService _handTracker;
        [SerializeField] private KeyframeSignRecognizer _keyframeRecognizer;
        [SerializeField] private DynamicGestureRecognizer _dynamicRecognizer;
        [SerializeField] private Hand3DDemoPlayer _demoPlayer;
        [SerializeField] private DuolingoAudioFX _audio;

        [Header("Header UI")]
        [SerializeField] private Button _backButton;
        [SerializeField] private TextMeshProUGUI _headerWordText;
        [SerializeField] private TextMeshProUGUI _trainedCountText;

        [Header("Webcam & 3D Preview")]
        [SerializeField] private RectTransform _webcamViewRect;
        [SerializeField] private Demo3DCardUI _demoCard;
        [SerializeField] private TextMeshProUGUI _liveTestPillText;
        [SerializeField] private Image _liveTestPillBg;
        [SerializeField] private Image _stepTimerFill;

        [Header("Controls & Timeline")]
        [SerializeField] private TMP_InputField _customWordInput;
        [SerializeField] private Button _useCustomWordButton;
        [SerializeField] private RectTransform _frameChipsParent;
        [SerializeField] private Button _captureButton;
        [SerializeField] private Button _undoButton;
        [SerializeField] private Button _clearDraftButton;
        [SerializeField] private Button _saveButton;
        [SerializeField] private Button _deleteButton;
        [SerializeField] private Button _exportButton;
        [SerializeField] private TextMeshProUGUI _statusText;

        [Header("Word List")]
        [SerializeField] private RectTransform _wordGridContent;
        [SerializeField] private TactileButtonView _wordButtonPrefab;

        [Header("Settings")]
        [SerializeField] private int _maxFramesPerSign = 5;
        [SerializeField] private KeyCode _captureKey = KeyCode.K;
        [SerializeField] private KeyCode _saveKey = KeyCode.Return;

        private readonly List<SignKeyframe> _draftFrames = new List<SignKeyframe>();
        private readonly Dictionary<string, TactileButtonView> _wordButtons = new Dictionary<string, TactileButtonView>(StringComparer.OrdinalIgnoreCase);
        private string _selectedWord = "hello";
        private string _lastStatus = "Select a word, form Frame 1, and press K to capture.";

        private void Awake()
        {
            if (_audio == null)
            {
                _audio = GetComponent<DuolingoAudioFX>() ?? gameObject.AddComponent<DuolingoAudioFX>();
            }

            if (_demoPlayer != null)
            {
                _demoPlayer.SetRecognizer(_dynamicRecognizer);
                _demoPlayer.SetKeyframeRecognizer(_keyframeRecognizer);
            }

            if (_demoCard != null)
            {
                _demoCard.BindServices(_demoPlayer, _audio);
            }

            WireButtons();
        }

        private void Start()
        {
            if (_handTracker != null && _webcamViewRect != null)
            {
                _handTracker.BindDisplay(
                    _webcamViewRect.GetComponent<RawImage>(),
                    _webcamViewRect.GetComponent<AspectRatioFitter>());
                _handTracker.ResumeCamera();
            }

            BuildWordList();
            SelectWord(_selectedWord);
            RefreshCounts();
            SetStatus(_lastStatus);
        }

        private void Update()
        {
            // Ignore keyboard shortcuts while typing a custom sign name
            bool typing = _customWordInput != null && _customWordInput.isFocused;
            if (!typing)
            {
                if (Input.GetKeyDown(_captureKey))
                {
                    CaptureFrame();
                }
                else if (Input.GetKeyDown(_saveKey) && _draftFrames.Count > 0)
                {
                    SaveCurrentSign();
                }
            }

            UpdateLiveTestUI();
        }

        public void BackToHome()
        {
            if (_audio != null) _audio.PlayTap();
            _handTracker?.PauseCamera();
            string homeScene = _catalog != null && !string.IsNullOrWhiteSpace(_catalog.homeSceneName)
                ? _catalog.homeSceneName
                : "HomeScene";
            SceneManager.LoadScene(homeScene);
        }

        public void SelectWord(string word)
        {
            if (string.IsNullOrWhiteSpace(word)) return;
            _selectedWord = word.Trim().ToLowerInvariant();
            _draftFrames.Clear();

            if (_headerWordText != null)
            {
                _headerWordText.text = $"Train: {DefaultCurriculum.Cap(_selectedWord)}";
            }

            // Scope live test to the currently selected word so you get crisp instant feedback
            _keyframeRecognizer?.SetActiveLabels(new[] { _selectedWord });

            if (_keyframeRecognizer != null && _keyframeRecognizer.TryGetKeyframes(_selectedWord, out var saved))
            {
                _draftFrames.AddRange(saved);
                _demoCard?.ShowSign(_selectedWord, true, "SAVED");
                SetStatus($"Loaded '{_selectedWord}' ({saved.Count} saved frames). Press K to append or Clear to re-record.");
            }
            else
            {
                _demoCard?.ShowSign(_selectedWord, true, "REF 3D");
                SetStatus($"'{_selectedWord}' not trained yet. Form Frame 1 and press K (1–{_maxFramesPerSign} frames).");
            }

            RebuildFrameChips();
            RefreshWordButtonStyles();
        }

        public void CaptureFrame()
        {
            if (_handTracker == null || !_handTracker.IsHandDetected)
            {
                if (_audio != null) _audio.PlayWrong();
                SetStatus("No hand detected! Hold your hand clearly inside the webcam view.");
                return;
            }

            if (_draftFrames.Count >= _maxFramesPerSign)
            {
                if (_audio != null) _audio.PlayWrong();
                SetStatus($"Max {_maxFramesPerSign} frames reached. Click Save Sign or Undo Last.");
                return;
            }

            var frame = SignKeyframeCapture.FromTracker(_handTracker);
            int hc = frame.handCount;
            _draftFrames.Add(frame);

            if (_audio != null) _audio.PlayStep();
            _demoPlayer?.PlayKeyframes(_selectedWord, _draftFrames);
            RebuildFrameChips();
            SetStatus($"Captured Frame {_draftFrames.Count}/{_maxFramesPerSign} ({hc}H) for '{_selectedWord}'. Press Enter or Save Sign when done.");
        }

        public void UndoLastFrame()
        {
            if (_draftFrames.Count == 0) return;
            _draftFrames.RemoveAt(_draftFrames.Count - 1);
            if (_audio != null) _audio.PlayTap();
            if (_draftFrames.Count > 0)
            {
                _demoPlayer?.PlayKeyframes(_selectedWord, _draftFrames);
            }
            else
            {
                _demoCard?.ShowSign(_selectedWord, true, "REF 3D");
            }
            RebuildFrameChips();
            SetStatus($"Removed last frame. Draft now has {_draftFrames.Count} frame(s).");
        }

        public void ClearDraft()
        {
            _draftFrames.Clear();
            if (_audio != null) _audio.PlayTap();
            _demoCard?.ShowSign(_selectedWord, true, "REF 3D");
            RebuildFrameChips();
            SetStatus("Draft cleared. Capture Frame 1 with K.");
        }

        public void SaveCurrentSign()
        {
            if (_draftFrames.Count == 0)
            {
                if (_audio != null) _audio.PlayWrong();
                SetStatus("Capture at least 1 frame before saving.");
                return;
            }

            if (_keyframeRecognizer == null)
            {
                SetStatus("KeyframeSignRecognizer reference is missing.");
                return;
            }

            _keyframeRecognizer.UpsertSignAndSave(_selectedWord, _draftFrames);
            _keyframeRecognizer.SetActiveLabels(new[] { _selectedWord });
            _demoCard?.ShowSign(_selectedWord, true, "SAVED");

            if (_audio != null) _audio.PlayCorrect();
            RefreshCounts();
            RefreshWordButtonStyles();
            SetStatus($"Saved '{_selectedWord}' with {_draftFrames.Count} frame(s)! Test it live on the webcam right now.");
        }

        public void DeleteCurrentSign()
        {
            if (_keyframeRecognizer == null) return;
            if (_keyframeRecognizer.DeleteSignAndSave(_selectedWord))
            {
                _draftFrames.Clear();
                if (_audio != null) _audio.PlayTap();
                _demoCard?.ShowSign(_selectedWord, true, "REF 3D");
                RebuildFrameChips();
                RefreshCounts();
                RefreshWordButtonStyles();
                SetStatus($"Deleted saved keyframes for '{_selectedWord}'.");
            }
            else
            {
                SetStatus($"No saved sign found for '{_selectedWord}'.");
            }
        }

        public void ExportToStreamingAssets()
        {
            if (_keyframeRecognizer == null) return;
            if (_keyframeRecognizer.ExportToStreamingAssets(out string outPath))
            {
                if (_audio != null) _audio.PlayCorrect();
                SetStatus($"Exported to StreamingAssets: {outPath}");
            }
            else
            {
                if (_audio != null) _audio.PlayWrong();
                SetStatus("Export failed. Check Console for details.");
            }
        }

        private void OnUseCustomWordClicked()
        {
            if (_customWordInput == null) return;
            string custom = _customWordInput.text;
            if (string.IsNullOrWhiteSpace(custom)) return;
            if (_audio != null) _audio.PlayTap();
            SelectWord(custom);
        }

        private void UpdateLiveTestUI()
        {
            if (_liveTestPillText == null || _liveTestPillBg == null || _keyframeRecognizer == null) return;

            bool isTrained = _keyframeRecognizer.HasSign(_selectedWord);
            if (!isTrained)
            {
                _liveTestPillText.text = "Not saved yet — capture frames & Save";
                _liveTestPillBg.color = DuolingoUITheme.SurfaceAlt;
                if (_stepTimerFill != null) _stepTimerFill.fillAmount = 0f;
                return;
            }

            int total = _keyframeRecognizer.GetTotalSteps(_selectedWord);
            int step = _keyframeRecognizer.GetCurrentStep(_selectedWord);
            float remaining = _keyframeRecognizer.GetStepTimeRemaining(_selectedWord);
            bool matchedNow = string.Equals(_keyframeRecognizer.PredictedSign, _selectedWord, StringComparison.OrdinalIgnoreCase);

            if (matchedNow)
            {
                _liveTestPillText.text = $"PASS! '{DefaultCurriculum.Cap(_selectedWord)}' ({_keyframeRecognizer.Confidence:P0})";
                _liveTestPillBg.color = DuolingoUITheme.GreenLip;
                if (_stepTimerFill != null) _stepTimerFill.fillAmount = 1f;
            }
            else if (step > 0 && remaining > 0f)
            {
                _liveTestPillText.text = $"Step {step}/{total} locked — do Frame {step + 1} ({remaining:F1}s)";
                _liveTestPillBg.color = DuolingoUITheme.Orange;
                if (_stepTimerFill != null) _stepTimerFill.fillAmount = Mathf.Clamp01(remaining / Mathf.Max(0.1f, _keyframeRecognizer.StepTimeoutSeconds));
            }
            else
            {
                _liveTestPillText.text = $"Ready to test: Do Frame 1 of {total}";
                _liveTestPillBg.color = new Color32(36, 56, 68, 255);
                if (_stepTimerFill != null) _stepTimerFill.fillAmount = 0f;
            }
        }

        private void RebuildFrameChips()
        {
            if (_frameChipsParent == null) return;
            for (int i = _frameChipsParent.childCount - 1; i >= 0; i--)
            {
                Destroy(_frameChipsParent.GetChild(i).gameObject);
            }

            for (int i = 0; i < _maxFramesPerSign; i++)
            {
                bool filled = i < _draftFrames.Count;
                Color bg = filled ? (_draftFrames[i].handCount >= 2 ? DuolingoUITheme.Orange : DuolingoUITheme.Green) : DuolingoUITheme.SurfaceAlt;
                Color fg = filled ? Color.white : DuolingoUITheme.TextMuted;
                string label = filled ? $"F{i + 1}  ({_draftFrames[i].handCount}H)" : $"F{i + 1}";

                var chip = DuolingoUITheme.CreateRoundedPanel($"FrameChip_{i}", _frameChipsParent, bg);
                var le = chip.gameObject.AddComponent<LayoutElement>();
                le.preferredWidth = 86f;
                le.preferredHeight = 36f;

                var txt = DuolingoUITheme.CreateText("Txt", chip.transform, label, 14, fg, FontStyles.Bold, TextAlignmentOptions.Center);
                DuolingoUITheme.Stretch(txt.rectTransform, 4, 4, 2, 2);
            }
        }

        private void BuildWordList()
        {
            _wordButtons.Clear();
            if (_wordGridContent == null || _wordButtonPrefab == null) return;

            for (int i = _wordGridContent.childCount - 1; i >= 0; i--)
            {
                Destroy(_wordGridContent.GetChild(i).gameObject);
            }

            List<string> words = _catalog != null
                ? _catalog.GetAllUniqueWords()
                : (_dynamicRecognizer != null ? _dynamicRecognizer.GetAvailableLabels() : new List<string>());

            for (int i = 0; i < words.Count; i++)
            {
                string word = words[i].Trim().ToLowerInvariant();
                var btn = Instantiate(_wordButtonPrefab, _wordGridContent, false);
                btn.name = $"TrainWord_{word}";
                string captured = word;
                btn.button.onClick.AddListener(() =>
                {
                    if (_audio != null) _audio.PlayTap();
                    SelectWord(captured);
                });
                _wordButtons[word] = btn;
            }

            RefreshWordButtonStyles();
        }

        private void RefreshWordButtonStyles()
        {
            foreach (var kv in _wordButtons)
            {
                bool active = string.Equals(kv.Key, _selectedWord, StringComparison.OrdinalIgnoreCase);
                bool trained = _keyframeRecognizer != null && _keyframeRecognizer.HasSign(kv.Key);
                int steps = trained ? _keyframeRecognizer.GetTotalSteps(kv.Key) : 0;
                string label = trained
                    ? $"{DefaultCurriculum.Cap(kv.Key)} ({steps}F)"
                    : DefaultCurriculum.Cap(kv.Key);

                Color face = active
                    ? DuolingoUITheme.Blue
                    : (trained ? DuolingoUITheme.GreenLip : DuolingoUITheme.Surface);
                Color lip = active
                    ? DuolingoUITheme.BlueLip
                    : (trained ? new Color(0.18f, 0.42f, 0.02f) : DuolingoUITheme.Border);
                Color fg = (active || trained) ? Color.white : DuolingoUITheme.TextPrimary;

                kv.Value.SetStyle(label, face, lip, fg);
            }
        }

        private void RefreshCounts()
        {
            if (_trainedCountText != null && _keyframeRecognizer != null)
            {
                _trainedCountText.text = $"Trained: {_keyframeRecognizer.SignCount}";
            }
        }

        private void SetStatus(string msg)
        {
            _lastStatus = msg;
            if (_statusText != null) _statusText.text = msg;
        }

        private void WireButtons()
        {
            if (_backButton != null) _backButton.onClick.AddListener(BackToHome);
            if (_useCustomWordButton != null) _useCustomWordButton.onClick.AddListener(OnUseCustomWordClicked);
            if (_captureButton != null) _captureButton.onClick.AddListener(CaptureFrame);
            if (_undoButton != null) _undoButton.onClick.AddListener(UndoLastFrame);
            if (_clearDraftButton != null) _clearDraftButton.onClick.AddListener(ClearDraft);
            if (_saveButton != null) _saveButton.onClick.AddListener(SaveCurrentSign);
            if (_deleteButton != null) _deleteButton.onClick.AddListener(DeleteCurrentSign);
            if (_exportButton != null) _exportButton.onClick.AddListener(ExportToStreamingAssets);
        }
    }
}
