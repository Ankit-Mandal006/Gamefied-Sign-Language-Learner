using System;
using System.IO;
using UnityEngine;

namespace SignLanguageLearner.HandTracking
{
    /// <summary>
    /// Developer/tester tool to record labeled normalized hand-landmark samples to JSON
    /// and immediately reload GestureRecognizer for live testing.
    /// </summary>
    public class SignSampleRecorder : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private HandTrackerService _handTrackerService;
        [SerializeField] private GestureRecognizer _gestureRecognizer;

        [Header("Recorder Settings")]
        [SerializeField] private string _signLabel = "A";
        [SerializeField] private string _samplesFileName = "sign_samples.json";
        [SerializeField] private KeyCode _recordKey = KeyCode.Space;
        [SerializeField] private bool _showDebugOverlay = false;

        private SignSampleDatabase _database = new SignSampleDatabase();
        private string _statusMessage = "Ready";

        private string SamplesFilePath => Path.Combine(Application.persistentDataPath, _samplesFileName);

        private void Awake()
        {
            LoadDatabase();
        }

        private void Update()
        {
            if (Input.GetKeyDown(_recordKey))
            {
                RecordCurrentHandSample();
            }
        }

        /// <summary>
        /// Captures the current normalized hand landmarks under _signLabel, saves to JSON, and reloads GestureRecognizer.
        /// </summary>
        public void RecordCurrentHandSample()
        {
            if (_handTrackerService == null || !_handTrackerService.IsHandDetected)
            {
                _statusMessage = "No hand detected to record.";
                return;
            }

            string cleanLabel = string.IsNullOrWhiteSpace(_signLabel) ? "Unnamed" : _signLabel.Trim();
            int handCount = Mathf.Clamp(_handTrackerService.DetectedHandCount, 1, 2);

            var hand0 = new Vector3[21];
            HandLandmarkNormalizer.Normalize(_handTrackerService.AllNormalizedLandmarks[0], hand0);

            Vector3[] hand1 = null;
            if (handCount >= 2)
            {
                hand1 = new Vector3[21];
                HandLandmarkNormalizer.Normalize(_handTrackerService.AllNormalizedLandmarks[1], hand1);
            }

            _database.samples.Add(new SignSample
            {
                label = cleanLabel,
                handCount = handCount,
                hand0Landmarks = hand0,
                hand1Landmarks = hand1
            });

            SaveDatabase();
            _gestureRecognizer?.ReloadSamples();
            _statusMessage = $"Recorded '{cleanLabel}' ({handCount}H, Total: {_database.samples.Count})";
        }

        private void LoadDatabase()
        {
            string path = SamplesFilePath;
            if (!File.Exists(path))
            {
                _database = new SignSampleDatabase();
                return;
            }

            try
            {
                string json = File.ReadAllText(path);
                _database = JsonUtility.FromJson<SignSampleDatabase>(json) ?? new SignSampleDatabase();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SignSampleRecorder] Failed to load {path}: {ex.Message}");
                _database = new SignSampleDatabase();
            }
        }

        private void SaveDatabase()
        {
            string path = SamplesFilePath;
            try
            {
                string json = JsonUtility.ToJson(_database, true);
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SignSampleRecorder] Failed to save {path}: {ex.Message}");
            }
        }

        private void OnGUI()
        {
            if (!_showDebugOverlay)
            {
                return;
            }

            GUILayout.BeginArea(new Rect(12, 12, 320, 200), GUI.skin.box);
            GUILayout.Label("<b>Sign Sample Recorder & Recognizer</b>");

            if (_gestureRecognizer != null)
            {
                GUILayout.Label($"Predicted: {_gestureRecognizer.PredictedSign} ({_gestureRecognizer.Confidence:P0})");
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Label:", GUILayout.Width(45));
            _signLabel = GUILayout.TextField(_signLabel);
            GUILayout.EndHorizontal();

            if (GUILayout.Button($"Record Sample ({_recordKey})"))
            {
                RecordCurrentHandSample();
            }

            if (GUILayout.Button("Clear All Samples"))
            {
                _database.samples.Clear();
                SaveDatabase();
                _gestureRecognizer?.ReloadSamples();
                _statusMessage = "Cleared all samples.";
            }

            GUILayout.Label($"Status: {_statusMessage}");
            GUILayout.EndArea();
        }
    }
}
