using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SignLanguageLearner.HandTracking
{
    [Serializable]
    public class SignKeyframe
    {
        public int handCount = 1;
        public Vector3[] hand0Landmarks;
        public Vector3[] hand1Landmarks;
        // Optional camera-space positions preserve movement and the relation between hands.
        // Older recordings remain readable and use pose-only matching.
        public bool hasSpatialData;
        public Vector3 wrist0;
        public Vector3 wrist1;
        public float handScale;
    }

    public static class SignKeyframeCapture
    {
        public static SignKeyframe FromTracker(HandTrackerService tracker)
        {
            if (tracker == null || !tracker.IsHandDetected) return null;
            int count = Mathf.Clamp(tracker.DetectedHandCount, 1, 2);
            var raw = tracker.AllNormalizedLandmarks;
            var frame = new SignKeyframe
            {
                handCount = count,
                hand0Landmarks = new Vector3[21],
                hand1Landmarks = count == 2 ? new Vector3[21] : null,
                hasSpatialData = true,
                wrist0 = raw[0][0],
                wrist1 = count == 2 ? raw[1][0] : Vector3.zero,
                handScale = Mathf.Max(0.01f, Vector3.Distance(raw[0][0], raw[0][9]))
            };
            HandLandmarkNormalizer.Normalize(raw[0], frame.hand0Landmarks);
            if (count == 2)
            {
                HandLandmarkNormalizer.Normalize(raw[1], frame.hand1Landmarks);
                // Use a common scale independent of MediaPipe's hand ordering.
                frame.handScale = Mathf.Max(0.01f, 0.5f *
                    (Vector3.Distance(raw[0][0], raw[0][9]) + Vector3.Distance(raw[1][0], raw[1][9])));
            }
            return frame;
        }
    }

    [Serializable]
    public class KeyframeSignDefinition
    {
        public string label;
        public List<SignKeyframe> keyframes = new List<SignKeyframe>();
    }

    [Serializable]
    public class KeyframeSignDatabase
    {
        public List<KeyframeSignDefinition> signs = new List<KeyframeSignDefinition>();
    }

    /// <summary>
    /// Checkpoint-based dynamic sign recognizer.
    /// Each sign consists of 1..N manually recorded keyframes (e.g. 2-5 poses).
    /// When the player performs Frame 1, they have _stepTimeoutSeconds (default 1.0s)
    /// to reach Frame 2 (ignoring any in-between transition poses), and so on until complete.
    /// Supports both 1-hand and 2-hand keyframes.
    /// </summary>
    public class KeyframeSignRecognizer : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private HandTrackerService _handTrackerService;

        [Header("Settings")]
        [SerializeField] private string _fileName = "keyframe_signs.json";
        [SerializeField, Range(0f, 1f)] private float _matchConfidenceThreshold = 0.50f;
        [SerializeField] private float _distanceSensitivity = 2.4f;
        [SerializeField] private float _stepTimeoutSeconds = 1.0f;
        [SerializeField] private float _completedHoldSeconds = 0.6f;
        [SerializeField] private float _poseDwellSeconds = 0.08f;
        [SerializeField] private float _spatialTolerance = 0.65f;
        [SerializeField] private bool _allowMirroredHands = true;

        /// <summary>
        /// Label of the sign whose full keyframe sequence was just completed, or "None".
        /// </summary>
        public string PredictedSign { get; private set; } = "None";

        /// <summary>
        /// Confidence of the most recently matched keyframe (0..1).
        /// </summary>
        public float Confidence { get; private set; }

        /// <summary>
        /// Number of loaded sign definitions.
        /// </summary>
        public int SignCount => _database.signs.Count;

        public string SaveFilePath => Path.Combine(Application.persistentDataPath, _fileName);

        private KeyframeSignDatabase _database = new KeyframeSignDatabase();
        private readonly Dictionary<string, int> _stepBySign = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _deadlineBySign = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _activeFilter;
        private readonly Dictionary<string, float> _poseSince = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _latched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly Vector3[] _liveHand0 = new Vector3[21];
        private readonly Vector3[] _liveHand1 = new Vector3[21];
        private float _lastCompletedTime = -999f;

        private void Awake()
        {
            ReloadSigns();
        }

        public void BindTracker(HandTrackerService tracker)
        {
            _handTrackerService = tracker;
        }

        public void SetActiveLabels(IEnumerable<string> labels)
        {
            if (labels == null)
            {
                _activeFilter = null;
            }
            else
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l in labels)
                {
                    if (!string.IsNullOrWhiteSpace(l)) set.Add(l.Trim());
                }
                _activeFilter = set;
            }

            _stepBySign.Clear();
            _deadlineBySign.Clear();
            _poseSince.Clear();
            _latched.Clear();
            PredictedSign = "None";
            Confidence = 0f;
        }

        /// <summary>
        /// Duration (seconds) allowed between consecutive keyframes.
        /// </summary>
        public float StepTimeoutSeconds => _stepTimeoutSeconds;

        public bool HasSign(string label)
        {
            return TryGetKeyframes(label, out var kfs) && kfs.Count > 0;
        }

        public bool TryGetKeyframes(string label, out List<SignKeyframe> keyframes)
        {
            keyframes = null;
            if (string.IsNullOrWhiteSpace(label)) return false;
            string clean = label.Trim();
            for (int i = 0; i < _database.signs.Count; i++)
            {
                var def = _database.signs[i];
                if (def != null && string.Equals(def.label, clean, StringComparison.OrdinalIgnoreCase))
                {
                    keyframes = def.keyframes;
                    return keyframes != null && keyframes.Count > 0;
                }
            }
            return false;
        }

        public float GetStepTimeRemaining(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return 0f;
            string key = label.Trim();
            if (GetCurrentStep(key) > GetSequenceStep(key)) key = MirrorKey(key);
            if (_deadlineBySign.TryGetValue(key, out float deadline))
            {
                return Mathf.Max(0f, deadline - Time.unscaledTime);
            }
            return 0f;
        }

        public int GetCurrentStep(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return 0;
            string key = label.Trim();
            return Mathf.Max(GetSequenceStep(key), GetSequenceStep(MirrorKey(key)));
        }

        private static string MirrorKey(string label) => "\u001fmirror:" + label;

        private int GetSequenceStep(string key) => _stepBySign.TryGetValue(key, out int step) ? step : 0;

        public void UpsertSignAndSave(string label, List<SignKeyframe> keyframes)
        {
            if (string.IsNullOrWhiteSpace(label) || keyframes == null || keyframes.Count == 0) return;
            string clean = label.Trim().ToLowerInvariant();
            _database.signs.RemoveAll(s => string.Equals(s.label, clean, StringComparison.OrdinalIgnoreCase));
            _database.signs.Add(new KeyframeSignDefinition
            {
                label = clean,
                keyframes = new List<SignKeyframe>(keyframes)
            });
            SaveDatabase(SaveFilePath);
            _stepBySign.Clear();
            _deadlineBySign.Clear();
            _poseSince.Clear();
            _latched.Clear();
        }

        public bool DeleteSignAndSave(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return false;
            string clean = label.Trim().ToLowerInvariant();
            int removed = _database.signs.RemoveAll(s => string.Equals(s.label, clean, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                SaveDatabase(SaveFilePath);
                _stepBySign.Clear();
                _deadlineBySign.Clear();
                _poseSince.Clear();
                _latched.Clear();
                return true;
            }
            return false;
        }

        public bool ExportToStreamingAssets(out string outPath)
        {
            outPath = Path.Combine(Application.streamingAssetsPath, _fileName);
            try
            {
                if (!Directory.Exists(Application.streamingAssetsPath))
                {
                    Directory.CreateDirectory(Application.streamingAssetsPath);
                }
                SaveDatabase(outPath);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[KeyframeSignRecognizer] Export failed: {ex.Message}");
                return false;
            }
        }

        private void SaveDatabase(string path)
        {
            try
            {
                File.WriteAllText(path, JsonUtility.ToJson(_database, true));
            }
            catch (Exception ex)
            {
                Debug.LogError($"[KeyframeSignRecognizer] Save failed at {path}: {ex.Message}");
            }
        }

        public int GetTotalSteps(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return 0;
            for (int i = 0; i < _database.signs.Count; i++)
            {
                if (string.Equals(_database.signs[i].label, label.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return _database.signs[i].keyframes != null ? _database.signs[i].keyframes.Count : 0;
                }
            }
            return 0;
        }

        private void Update()
        {
            if (Time.unscaledTime - _lastCompletedTime > _completedHoldSeconds)
            {
                PredictedSign = "None";
                Confidence = 0f;
            }

            if (_handTrackerService == null || !_handTrackerService.IsHandDetected || _database.signs.Count == 0)
            {
                _poseSince.Clear();
                _latched.Clear();
                if (GetTotalSteps(PredictedSign) == 1)
                {
                    PredictedSign = "None";
                    Confidence = 0f;
                }
                return;
            }

            int liveHands = Mathf.Clamp(_handTrackerService.DetectedHandCount, 1, 2);
            HandLandmarkNormalizer.Normalize(_handTrackerService.AllNormalizedLandmarks[0], _liveHand0);
            if (liveHands >= 2)
            {
                HandLandmarkNormalizer.Normalize(_handTrackerService.AllNormalizedLandmarks[1], _liveHand1);
            }

            float now = Time.unscaledTime;

            for (int i = 0; i < _database.signs.Count; i++)
            {
                var def = _database.signs[i];
                if (def == null || string.IsNullOrWhiteSpace(def.label) || def.keyframes == null || def.keyframes.Count == 0)
                {
                    continue;
                }

                if (_activeFilter != null && !_activeFilter.Contains(def.label))
                {
                    continue;
                }

                string key = def.label;
                if (_latched.Contains(key))
                {
                    float first = ScoreKeyframe(def.keyframes[0], liveHands, false);
                    if (_allowMirroredHands) first = Mathf.Max(first, ScoreKeyframe(def.keyframes[0], liveHands, true));
                    if (first < _matchConfidenceThreshold - 0.05f)
                        _latched.Remove(key);
                    else
                    {
                        // Static signs remain matched while held, so lessons can
                        // accumulate their hold duration. Dynamic signs stay latched.
                        if (def.keyframes.Count == 1 && first >= _matchConfidenceThreshold)
                        {
                            PredictedSign = key;
                            Confidence = first;
                            _lastCompletedTime = now;
                        }
                        else if (def.keyframes.Count == 1 && string.Equals(PredictedSign, key, StringComparison.OrdinalIgnoreCase))
                        {
                            PredictedSign = "None";
                            Confidence = 0f;
                        }
                        continue;
                    }
                }

                // Keep both hypotheses alive. The first pose can be symmetric
                // even when later poses clearly distinguish left and right.
                if (AdvanceSequence(def, key, liveHands, false, now) ||
                    (_allowMirroredHands && AdvanceSequence(def, MirrorKey(key), liveHands, true, now)))
                {
                    _latched.Add(key);
                    ResetSequence(key);
                    ResetSequence(MirrorKey(key));
                }
            }
        }

        private void ResetSequence(string key)
        {
            _stepBySign.Remove(key);
            _deadlineBySign.Remove(key);
            _poseSince.Remove(key);
        }

        private bool AdvanceSequence(KeyframeSignDefinition sign, string key, int liveHands, bool mirrored, float now)
        {
            int step = GetSequenceStep(key);
            if (step > 0 && _deadlineBySign.TryGetValue(key, out float deadline) && now > deadline)
            {
                ResetSequence(key);
                step = 0;
            }

            float conf = ScoreKeyframe(sign.keyframes[step], liveHands, mirrored);
            bool distinct = step == 0 ||
                conf > ScoreKeyframe(sign.keyframes[step - 1], liveHands, mirrored) + 0.06f;
            if (conf < _matchConfidenceThreshold || !distinct)
            {
                _poseSince.Remove(key);
                return false;
            }
            if (!_poseSince.TryGetValue(key, out float since))
            {
                _poseSince[key] = now;
                return false;
            }
            if (now - since < _poseDwellSeconds) return false;
            _poseSince.Remove(key);
            if (step + 1 >= sign.keyframes.Count)
            {
                PredictedSign = sign.label;
                Confidence = conf;
                _lastCompletedTime = now;
                return true;
            }
            _stepBySign[key] = step + 1;
            _deadlineBySign[key] = now + _stepTimeoutSeconds;
            return false;
        }

        public void ReloadSigns()
        {
            string[] candidates =
            {
                SaveFilePath,
                Path.Combine(Application.streamingAssetsPath, _fileName)
            };

            string path = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    path = candidates[i];
                    break;
                }
            }

            if (path == null)
            {
                _database = new KeyframeSignDatabase();
                return;
            }

            try
            {
                string json = File.ReadAllText(path);
                _database = JsonUtility.FromJson<KeyframeSignDatabase>(json) ?? new KeyframeSignDatabase();
                _stepBySign.Clear();
                _deadlineBySign.Clear();
                _poseSince.Clear();
                _latched.Clear();
                Debug.Log($"[KeyframeSignRecognizer] Loaded {_database.signs.Count} keyframe signs from {path}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[KeyframeSignRecognizer] Failed to load {path}: {ex.Message}");
                _database = new KeyframeSignDatabase();
            }
        }

        private float ScoreKeyframe(SignKeyframe kf, int liveHands, bool mirrored)
        {
            if (kf == null || kf.hand0Landmarks == null || kf.hand0Landmarks.Length < 21) return 0f;
            if (liveHands < kf.handCount || _handTrackerService == null) return 0f;
            var raw = _handTrackerService.AllNormalizedLandmarks;
            float dist = HandDistance(_liveHand0, kf.hand0Landmarks, raw[0], kf.wrist0, kf.hasSpatialData, mirrored);
            if (kf.handCount >= 2)
            {
                if (kf.hand1Landmarks == null || kf.hand1Landmarks.Length < 21) return 0f;
                float direct = 0.5f * (dist +
                    HandDistance(_liveHand1, kf.hand1Landmarks, raw[1], kf.wrist1, kf.hasSpatialData, mirrored));
                float swapped = 0.5f * (
                    HandDistance(_liveHand0, kf.hand1Landmarks, raw[0], kf.wrist1, kf.hasSpatialData, mirrored) +
                    HandDistance(_liveHand1, kf.hand0Landmarks, raw[1], kf.wrist0, kf.hasSpatialData, mirrored));
                dist = Mathf.Min(direct, swapped);
            }
            else if (liveHands >= 2)
            {
                // A one-handed sign can be performed with either visible hand.
                dist = Mathf.Min(dist,
                    HandDistance(_liveHand1, kf.hand0Landmarks, raw[1], kf.wrist0, kf.hasSpatialData, mirrored));
            }
            return Mathf.Clamp01(Mathf.Exp(-dist * _distanceSensitivity));
        }

        private float HandDistance(Vector3[] live, Vector3[] recorded, Vector3[] raw,
            Vector3 wrist, bool hasSpatialData, bool mirrored)
        {
            float dist = MeanDist(live, recorded, mirrored);
            if (hasSpatialData)
            {
                float scale = Mathf.Max(0.01f, Vector3.Distance(raw[0], raw[9]));
                // Reflect the wrist across the image centre along with the hand shape.
                Vector2 position = new Vector2(mirrored ? 1f - raw[0].x : raw[0].x, raw[0].y);
                float spatial = Vector2.Distance(position, new Vector2(wrist.x, wrist.y)) / scale;
                dist += 0.25f * Mathf.Max(0f, spatial - _spatialTolerance);
            }
            return dist;
        }

        private static float MeanDist(Vector3[] a, Vector3[] b, bool mirrored)
        {
            float sum = 0f;
            for (int i = 1; i < 21; i++)
            {
                Vector3 point = a[i];
                if (mirrored) point.x = -point.x;
                sum += Vector3.Distance(point, b[i]);
            }
            return sum / 20f;
        }
    }
}
