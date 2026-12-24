using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace SignLanguageLearner.HandTracking
{
    [Serializable]
    public class DynamicSignFrame
    {
        public Vector3[] hand0Landmarks;
    }

    [Serializable]
    public class DynamicSignSample
    {
        public string label;
        public List<DynamicSignFrame> frames = new List<DynamicSignFrame>();
    }

    [Serializable]
    public class DynamicSignDatabase
    {
        public List<DynamicSignSample> samples = new List<DynamicSignSample>();
    }

    /// <summary>
    /// Recognizes movement-based (dynamic) sign gestures using EMA-smoothed live landmarks,
    /// mirror-invariant comparison (left/right hand & selfie mirror safe), fingertip-weighted
    /// X/Y/Z scoring, and background-threaded Dynamic Time Warping (DTW).
    /// </summary>
    public class DynamicGestureRecognizer : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private HandTrackerService _handTrackerService;

        [Header("Dynamic Recognition Settings")]
        [SerializeField] private string _samplesFileName = "curriculum_sign_samples.json";
        [SerializeField] private string _fallbackSamplesFileName = "dynamic_sign_samples.json";
        [SerializeField] private int _windowSize = 20;
        [SerializeField] private int _minFramesToEvaluate = 8;
        [SerializeField, Range(0f, 1f)] private float _minConfidenceThreshold = 0.42f;
        [SerializeField] private float _distanceSensitivity = 2.0f;
        [SerializeField] private float _evaluationIntervalSeconds = 0.18f;
        [SerializeField, Range(0.1f, 1f)] private float _liveSmoothingAlpha = 0.45f;
        [SerializeField] private float _zAxisWeight = 0.35f;

        /// <summary>
        /// Best matching dynamic sign label, or "None" if below threshold.
        /// </summary>
        public string PredictedDynamicSign { get; private set; } = "None";

        /// <summary>
        /// Confidence score in [0, 1] for the predicted dynamic sign.
        /// </summary>
        public float DynamicConfidence { get; private set; }

        /// <summary>
        /// True when the database has loaded samples.
        /// </summary>
        public bool HasLoadedSamples => _database != null && _database.samples != null && _database.samples.Count > 0;

        public string SamplesFilePath => Path.Combine(Application.persistentDataPath, _samplesFileName);

        // Higher weight on fingertips & middle joints so hand shape dominates accuracy
        private static readonly float[] LandmarkWeights =
        {
            0.0f, // 0: wrist (normalized to origin)
            0.5f, 0.7f, 1.0f, 1.6f, // Thumb
            0.6f, 0.9f, 1.2f, 1.7f, // Index
            0.6f, 0.9f, 1.2f, 1.7f, // Middle
            0.6f, 0.9f, 1.2f, 1.6f, // Ring
            0.6f, 0.9f, 1.2f, 1.6f  // Pinky
        };

        private const float TotalLandmarkWeight = 22.8f;

        private DynamicSignDatabase _database = new DynamicSignDatabase();
        private HashSet<string> _activeLabelFilter;
        private readonly List<Vector3[]> _liveWindow = new List<Vector3[]>();
        private readonly Vector3[] _emaFrame = new Vector3[21];
        private bool _hasEma;
        private float _nextEvalTime;
        private volatile bool _isEvaluating;

        // Prediction stabilization (majority vote over last 3 evaluations)
        private readonly Queue<string> _recentPredictions = new Queue<string>(4);
        private readonly object _predictionLock = new object();

        /// <summary>
        /// Restricts recognition to only the given sign labels (case-insensitive).
        /// Pass null or empty to match against all loaded samples.
        /// </summary>
        public void SetActiveLabels(IEnumerable<string> labels)
        {
            if (labels == null)
            {
                _activeLabelFilter = null;
            }
            else
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var label in labels)
                {
                    if (!string.IsNullOrWhiteSpace(label))
                    {
                        set.Add(label.Trim());
                    }
                }
                _activeLabelFilter = set.Count > 0 ? set : null;
            }

            lock (_predictionLock)
            {
                _recentPredictions.Clear();
            }
            PredictedDynamicSign = "None";
            DynamicConfidence = 0f;
        }

        private void Awake()
        {
            ReloadSamples();
        }

        private void Update()
        {
            if (_handTrackerService == null || !_handTrackerService.IsHandDetected)
            {
                _liveWindow.Clear();
                _hasEma = false;
                lock (_predictionLock)
                {
                    _recentPredictions.Clear();
                }
                PredictedDynamicSign = "None";
                DynamicConfidence = 0f;
                return;
            }

            var rawNorm = new Vector3[21];
            HandLandmarkNormalizer.Normalize(_handTrackerService.AllNormalizedLandmarks[0], rawNorm);

            // Clamp depth outliers and apply EMA smoothing to remove webcam jitter
            var smoothed = new Vector3[21];
            if (!_hasEma)
            {
                for (int i = 0; i < 21; i++)
                {
                    Vector3 clamped = new Vector3(rawNorm[i].x, rawNorm[i].y, Mathf.Clamp(rawNorm[i].z, -1.35f, 1.35f));
                    _emaFrame[i] = clamped;
                    smoothed[i] = clamped;
                }
                _hasEma = true;
            }
            else
            {
                float a = _liveSmoothingAlpha;
                float invA = 1f - a;
                for (int i = 0; i < 21; i++)
                {
                    float cz = Mathf.Clamp(rawNorm[i].z, -1.35f, 1.35f);
                    _emaFrame[i] = new Vector3(
                        a * rawNorm[i].x + invA * _emaFrame[i].x,
                        a * rawNorm[i].y + invA * _emaFrame[i].y,
                        a * cz + invA * _emaFrame[i].z);
                    smoothed[i] = _emaFrame[i];
                }
            }

            _liveWindow.Add(smoothed);
            if (_liveWindow.Count > _windowSize)
            {
                _liveWindow.RemoveAt(0);
            }

            if (_database.samples.Count == 0 || _liveWindow.Count < _minFramesToEvaluate)
            {
                PredictedDynamicSign = "None";
                DynamicConfidence = 0f;
                return;
            }

            if (_isEvaluating || Time.unscaledTime < _nextEvalTime)
            {
                return;
            }

            _nextEvalTime = Time.unscaledTime + _evaluationIntervalSeconds;
            _isEvaluating = true;

            var snapshot = new Vector3[_liveWindow.Count][];
            for (int i = 0; i < _liveWindow.Count; i++)
            {
                snapshot[i] = _liveWindow[i];
            }

            var samplesRef = _database.samples;
            var activeFilter = _activeLabelFilter;
            float sensitivity = _distanceSensitivity;
            float minThreshold = _minConfidenceThreshold;
            float zWeight = _zAxisWeight;

            Task.Run(() =>
            {
                string bestLabel = "None";
                float bestDist = float.MaxValue;
                float[] prevRow = new float[128];
                float[] currRow = new float[128];

                for (int s = 0; s < samplesRef.Count; s++)
                {
                    DynamicSignSample sample = samplesRef[s];
                    if (sample.frames == null || sample.frames.Count < 2)
                    {
                        continue;
                    }

                    if (activeFilter != null && !activeFilter.Contains(sample.label))
                    {
                        continue;
                    }

                    // Check both direct orientation and horizontally mirrored orientation
                    float dDirect = ComputeDtwDistanceFast(snapshot, sample.frames, false, zWeight, ref prevRow, ref currRow);
                    float dMirror = ComputeDtwDistanceFast(snapshot, sample.frames, true, zWeight, ref prevRow, ref currRow);
                    float dtwDist = dDirect < dMirror ? dDirect : dMirror;

                    if (dtwDist < bestDist)
                    {
                        bestDist = dtwDist;
                        bestLabel = sample.label;
                    }
                }

                float bestConfidence = bestDist < float.MaxValue
                    ? Mathf.Exp(-bestDist * sensitivity)
                    : 0f;

                string candidate = bestConfidence >= minThreshold ? bestLabel : "None";
                string stableLabel = candidate;

                // Smooth out single-frame flickers using a short 3-sample vote
                lock (_predictionLock)
                {
                    _recentPredictions.Enqueue(candidate);
                    while (_recentPredictions.Count > 3)
                    {
                        _recentPredictions.Dequeue();
                    }

                    if (_recentPredictions.Count >= 2)
                    {
                        int bestVotes = 0;
                        foreach (var p in _recentPredictions)
                        {
                            if (p == "None") continue;
                            int votes = 0;
                            foreach (var q in _recentPredictions)
                            {
                                if (string.Equals(p, q, StringComparison.OrdinalIgnoreCase)) votes++;
                            }
                            if (votes > bestVotes)
                            {
                                bestVotes = votes;
                                stableLabel = p;
                            }
                        }
                    }
                }

                PredictedDynamicSign = stableLabel;
                DynamicConfidence = stableLabel == "None" ? 0f : Mathf.Clamp01(bestConfidence);
                _isEvaluating = false;
            });
        }

        /// <summary>
        /// Finds the highest-quality recorded landmark sequence matching the given sign label for 3D demo playback.
        /// Samples in curriculum_sign_samples.json are pre-sorted best quality first.
        /// </summary>
        public bool TryGetBestDemoFrames(string label, out List<DynamicSignFrame> bestFrames)
        {
            bestFrames = null;
            if (string.IsNullOrWhiteSpace(label) || _database == null || _database.samples == null)
            {
                return false;
            }

            string target = label.Trim();
            for (int i = 0; i < _database.samples.Count; i++)
            {
                var sample = _database.samples[i];
                if (sample == null || sample.frames == null || sample.frames.Count < 4)
                {
                    continue;
                }

                if (string.Equals(sample.label?.Trim(), target, StringComparison.OrdinalIgnoreCase))
                {
                    bestFrames = sample.frames;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Returns a sorted list of unique sign labels available in the loaded database.
        /// </summary>
        public List<string> GetAvailableLabels()
        {
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_database != null && _database.samples != null)
            {
                for (int i = 0; i < _database.samples.Count; i++)
                {
                    string lbl = _database.samples[i]?.label;
                    if (!string.IsNullOrWhiteSpace(lbl))
                    {
                        unique.Add(lbl.Trim().ToLowerInvariant());
                    }
                }
            }

            var list = new List<string>(unique);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public void ReloadSamples()
        {
            string[] candidates =
            {
                Path.Combine(Application.persistentDataPath, _samplesFileName),
                Path.Combine(Application.streamingAssetsPath, _samplesFileName),
                Path.Combine(Application.persistentDataPath, _fallbackSamplesFileName),
                Path.Combine(Application.streamingAssetsPath, _fallbackSamplesFileName)
            };

            string path = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(candidates[i]) && File.Exists(candidates[i]))
                {
                    path = candidates[i];
                    break;
                }
            }

            if (path == null)
            {
                _database = new DynamicSignDatabase();
                Debug.LogWarning("[DynamicGestureRecognizer] No dynamic sign sample JSON found.");
                return;
            }

            try
            {
                string json = File.ReadAllText(path);
                _database = JsonUtility.FromJson<DynamicSignDatabase>(json) ?? new DynamicSignDatabase();
                Debug.Log($"[DynamicGestureRecognizer] Loaded {_database.samples.Count} dynamic samples from {path}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[DynamicGestureRecognizer] Failed to load {path}: {ex.Message}");
                _database = new DynamicSignDatabase();
            }
        }

        private static float ComputeDtwDistanceFast(
            Vector3[][] liveSeq,
            List<DynamicSignFrame> templateSeq,
            bool mirrorX,
            float zWeight,
            ref float[] prevRow,
            ref float[] currRow)
        {
            int n = liveSeq.Length;
            int m = templateSeq.Count;

            if (m + 1 > prevRow.Length)
            {
                prevRow = new float[m + 1];
                currRow = new float[m + 1];
            }

            for (int j = 0; j <= m; j++)
            {
                prevRow[j] = float.MaxValue;
            }
            prevRow[0] = 0f;

            for (int i = 1; i <= n; i++)
            {
                currRow[0] = float.MaxValue;
                Vector3[] liveFrame = liveSeq[i - 1];

                for (int j = 1; j <= m; j++)
                {
                    float cost = ComputeWeightedFrameDistance(liveFrame, templateSeq[j - 1].hand0Landmarks, mirrorX, zWeight);
                    float minPrev = prevRow[j];
                    if (currRow[j - 1] < minPrev) minPrev = currRow[j - 1];
                    if (prevRow[j - 1] < minPrev) minPrev = prevRow[j - 1];
                    currRow[j] = cost + minPrev;
                }

                var temp = prevRow;
                prevRow = currRow;
                currRow = temp;
            }

            return prevRow[m] / (n + m);
        }

        private static float ComputeWeightedFrameDistance(Vector3[] live, Vector3[] tmpl, bool mirrorX, float zWeight)
        {
            if (live == null || tmpl == null || live.Length < 21 || tmpl.Length < 21)
            {
                return 10f;
            }

            float sum = 0f;
            float signX = mirrorX ? -1f : 1f;
            for (int i = 1; i < 21; i++)
            {
                float dx = live[i].x - tmpl[i].x * signX;
                float dy = live[i].y - tmpl[i].y;
                float dz = (live[i].z - tmpl[i].z) * zWeight;
                sum += Mathf.Sqrt(dx * dx + dy * dy + dz * dz) * LandmarkWeights[i];
            }
            return sum / TotalLandmarkWeight;
        }
    }
}
