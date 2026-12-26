using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SignLanguageLearner.HandTracking
{
    /// <summary>
    /// Simple in-Editor / Play-Mode keyframe recorder.
    /// Type a sign label, press K (or click "Capture Frame") for each pose (1..5 frames),
    /// then click "Save Sign" to write keyframe_signs.json and immediately reload KeyframeSignRecognizer.
    /// </summary>
    public class KeyframeSignRecorder : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private HandTrackerService _handTrackerService;
        [SerializeField] private KeyframeSignRecognizer _recognizer;

        [Header("Recorder Settings")]
        [SerializeField] private string _signLabel = "hello";
        [SerializeField] private string _fileName = "keyframe_signs.json";
        [SerializeField] private KeyCode _captureKey = KeyCode.K;
        [SerializeField] private bool _showOverlay = true;

        private KeyframeSignDatabase _database = new KeyframeSignDatabase();
        private readonly List<SignKeyframe> _draftFrames = new List<SignKeyframe>();
        private string _status = "Ready";

        private string FilePath => Path.Combine(Application.persistentDataPath, _fileName);

        private void Awake()
        {
            LoadDatabase();
        }

        private void Update()
        {
            if (Input.GetKeyDown(_captureKey))
            {
                CaptureKeyframe();
            }
        }

        public void CaptureKeyframe()
        {
            if (_handTrackerService == null || !_handTrackerService.IsHandDetected)
            {
                _status = "No hand detected.";
                return;
            }

            var frame = SignKeyframeCapture.FromTracker(_handTrackerService);
            int hc = frame.handCount;
            _draftFrames.Add(frame);

            _status = $"Captured Frame {_draftFrames.Count} ({hc}H) for '{_signLabel}'";
        }

        public void SaveDraftSign()
        {
            if (_draftFrames.Count == 0)
            {
                _status = "Capture at least 1 frame first.";
                return;
            }

            string clean = string.IsNullOrWhiteSpace(_signLabel) ? "unnamed" : _signLabel.Trim().ToLowerInvariant();
            _database.signs.RemoveAll(s => string.Equals(s.label, clean, StringComparison.OrdinalIgnoreCase));
            _database.signs.Add(new KeyframeSignDefinition
            {
                label = clean,
                keyframes = new List<SignKeyframe>(_draftFrames)
            });

            SaveDatabase();
            _draftFrames.Clear();
            _recognizer?.ReloadSigns();
            _status = $"Saved '{clean}' ({_database.signs.Count} total signs)";
        }

        public void DiscardDraft()
        {
            _draftFrames.Clear();
            _status = "Draft cleared.";
        }

        private void LoadDatabase()
        {
            if (!File.Exists(FilePath))
            {
                _database = new KeyframeSignDatabase();
                return;
            }

            try
            {
                string json = File.ReadAllText(FilePath);
                _database = JsonUtility.FromJson<KeyframeSignDatabase>(json) ?? new KeyframeSignDatabase();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[KeyframeSignRecorder] Load failed: {ex.Message}");
                _database = new KeyframeSignDatabase();
            }
        }

        private void SaveDatabase()
        {
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(_database, true));
            }
            catch (Exception ex)
            {
                Debug.LogError($"[KeyframeSignRecorder] Save failed: {ex.Message}");
            }
        }

        private void OnGUI()
        {
            if (!_showOverlay) return;

            GUILayout.BeginArea(new Rect(14, 14, 330, 235), GUI.skin.box);
            GUILayout.Label("<b>Keyframe Sign Recorder (1-5 Frames)</b>");

            if (_recognizer != null)
            {
                GUILayout.Label($"Predicted: {_recognizer.PredictedSign} ({_recognizer.Confidence:P0})");
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Sign:", GUILayout.Width(40));
            _signLabel = GUILayout.TextField(_signLabel);
            GUILayout.EndHorizontal();

            GUILayout.Label($"Draft frames: {_draftFrames.Count}  |  Saved signs: {_database.signs.Count}");

            if (GUILayout.Button($"Capture Keyframe ({_captureKey})"))
            {
                CaptureKeyframe();
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Save Sign"))
            {
                SaveDraftSign();
            }
            if (GUILayout.Button("Discard Draft"))
            {
                DiscardDraft();
            }
            GUILayout.EndHorizontal();

            GUILayout.Label($"Status: {_status}");
            GUILayout.EndArea();
        }
    }
}
