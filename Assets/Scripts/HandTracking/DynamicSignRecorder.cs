using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SignLanguageLearner.HandTracking
{
    /// <summary>
    /// Developer/tester tool to record movement-based (dynamic) sign sequences
    /// to JSON and immediately reload DynamicGestureRecognizer.
    /// </summary>
    public class DynamicSignRecorder : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private HandTrackerService _handTrackerService;
        [SerializeField] private DynamicGestureRecognizer _dynamicRecognizer;

        [Header("Recorder Settings")]
        [SerializeField] private string _signLabel = "Hello";
        [SerializeField] private string _samplesFileName = "dynamic_sign_samples.json";
        [SerializeField] private KeyCode _toggleRecordKey = KeyCode.M;
        [SerializeField] private int _maxFramesPerRecording = 45;
        [SerializeField] private bool _showDebugOverlay = false;

        private DynamicSignDatabase _database = new DynamicSignDatabase();
        private readonly List<DynamicSignFrame> _currentFrames = new List<DynamicSignFrame>();
        private bool _isRecording;
        private string _statusMessage = "Ready";

        private string SamplesFilePath => Path.Combine(Application.persistentDataPath, _samplesFileName);

        private void Awake()
        {
            LoadDatabase();
        }

        private void Update()
        {
            if (Input.GetKeyDown(_toggleRecordKey))
            {
                if (_isRecording)
                {
                    StopAndSaveRecording();
                }
                else
                {
                    StartRecording();
                }
            }

            if (_isRecording && _handTrackerService != null && _handTrackerService.IsHandDetected)
            {
                var normalized = new Vector3[21];
                HandLandmarkNormalizer.Normalize(_handTrackerService.AllNormalizedLandmarks[0], normalized);
                _currentFrames.Add(new DynamicSignFrame { hand0Landmarks = normalized });

                if (_currentFrames.Count >= _maxFramesPerRecording)
                {
                    StopAndSaveRecording();
                }
            }
        }

        public void StartRecording()
        {
            _currentFrames.Clear();
            _isRecording = true;
            _statusMessage = "Recording motion...";
        }

        public void StopAndSaveRecording()
        {
            _isRecording = false;
            if (_currentFrames.Count < 5)
            {
                _statusMessage = "Too few frames recorded (<5).";
                _currentFrames.Clear();
                return;
            }

            string cleanLabel = string.IsNullOrWhiteSpace(_signLabel) ? "Unnamed" : _signLabel.Trim();
            _database.samples.Add(new DynamicSignSample
            {
                label = cleanLabel,
                frames = new List<DynamicSignFrame>(_currentFrames)
            });

            SaveDatabase();
            _dynamicRecognizer?.ReloadSamples();
            _statusMessage = $"Saved '{cleanLabel}' ({_currentFrames.Count} frames, Total: {_database.samples.Count})";
            _currentFrames.Clear();
        }

        private void LoadDatabase()
        {
            string path = SamplesFilePath;
            if (!File.Exists(path))
            {
                _database = new DynamicSignDatabase();
                return;
            }

            try
            {
                string json = File.ReadAllText(path);
                _database = JsonUtility.FromJson<DynamicSignDatabase>(json) ?? new DynamicSignDatabase();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[DynamicSignRecorder] Failed to load {path}: {ex.Message}");
                _database = new DynamicSignDatabase();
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
                Debug.LogError($"[DynamicSignRecorder] Failed to save {path}: {ex.Message}");
            }
        }

        private void OnGUI()
        {
            if (!_showDebugOverlay)
            {
                return;
            }

            GUILayout.BeginArea(new Rect(12, 224, 320, 190), GUI.skin.box);
            GUILayout.Label("<b>Dynamic (Motion) Sign Recorder</b>");

            if (_dynamicRecognizer != null)
            {
                GUILayout.Label($"Dynamic: {_dynamicRecognizer.PredictedDynamicSign} ({_dynamicRecognizer.DynamicConfidence:P0})");
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Label:", GUILayout.Width(45));
            _signLabel = GUILayout.TextField(_signLabel);
            GUILayout.EndHorizontal();

            string btnText = _isRecording
                ? $"Stop & Save ({_toggleRecordKey}) [{_currentFrames.Count}]"
                : $"Start Recording ({_toggleRecordKey})";

            if (GUILayout.Button(btnText))
            {
                if (_isRecording)
                {
                    StopAndSaveRecording();
                }
                else
                {
                    StartRecording();
                }
            }

            if (GUILayout.Button("Clear Dynamic Samples"))
            {
                _database.samples.Clear();
                SaveDatabase();
                _dynamicRecognizer?.ReloadSamples();
                _statusMessage = "Cleared dynamic samples.";
            }

            GUILayout.Label($"Status: {_statusMessage}");
            GUILayout.EndArea();
        }
    }
}
