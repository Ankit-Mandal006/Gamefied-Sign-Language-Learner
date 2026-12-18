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
    /// Recognizes movement-based (dynamic) sign gestures using a sliding window
    /// and background-threaded Dynamic Time Warping (DTW) over normalized hand landmark sequences.
    /// </summary>
    public class DynamicGestureRecognizer : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private HandTrackerService _handTrackerService;

        [Header("Dynamic Recognition Settings")]
        [SerializeField] private string _samplesFileName = "dynamic_sign_samples.json";
        [SerializeField] private int _windowSize = 25;
        [SerializeField] private int _minFramesToEvaluate = 10;
        [SerializeField, Range(0f, 1f)] private float _minConfidenceThreshold = 0.30f;
        [SerializeField] private float _distanceSensitivity = 1.5f;
        [SerializeField] private float _evaluationIntervalSeconds = 0.25f;

        /// <summary>
        /// Best matching dynamic sign label, or "None" if below threshold.
        /// </summary>
        public string PredictedDynamicSign { get; private set; } = "None";

        /// <summary>
        /// Confidence score in [0, 1] for the predicted dynamic sign.
        /// </summary>
        public float DynamicConfidence { get; private set; }

        public string SamplesFilePath => Path.Combine(Application.persistentDataPath, _samplesFileName);

        private DynamicSignDatabase _database = new DynamicSignDatabase();
        private readonly List<Vector3[]> _liveWindow = new List<Vector3[]>();
        private float _nextEvalTime;
        private volatile bool _isEvaluating;

        private void Awake()
        {
            ReloadSamples();
        }

        private void Update()
        {
            if (_handTrackerService == null || !_handTrackerService.IsHandDetected)
            {
                _liveWindow.Clear();
                PredictedDynamicSign = "None";
                DynamicConfidence = 0f;
                return;
            }

            var normalized = new Vector3[21];
            HandLandmarkNormalizer.Normalize(_handTrackerService.AllNormalizedLandmarks[0], normalized);
            _liveWindow.Add(normalized);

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

            // Snapshot the live window for background thread evaluation
            var snapshot = new Vector3[_liveWindow.Count][];
            for (int i = 0; i < _liveWindow.Count; i++)
            {
                snapshot[i] = _liveWindow[i];
            }

            var samplesRef = _database.samples;
            float sensitivity = _distanceSensitivity;
            float minThreshold = _minConfidenceThreshold;

            Task.Run(() =>
            {
                string bestLabel = "None";
                float bestConfidence = 0f;

                // Reusable 1D DP buffers to avoid GC allocations
                float[] prevRow = new float[128];
                float[] currRow = new float[128];

                for (int s = 0; s < samplesRef.Count; s++)
                {
                    DynamicSignSample sample = samplesRef[s];
                    if (sample.frames == null || sample.frames.Count < 2)
                    {
                        continue;
                    }

                    float dtwDist = ComputeDtwDistanceFast(snapshot, sample.frames, ref prevRow, ref currRow);
                    float confidence = Mathf.Exp(-dtwDist * sensitivity);

                    if (confidence > bestConfidence)
                    {
                        bestConfidence = confidence;
                        bestLabel = sample.label;
                    }
                }

                PredictedDynamicSign = bestConfidence >= minThreshold ? bestLabel : "None";
                DynamicConfidence = Mathf.Clamp01(bestConfidence);
                _isEvaluating = false;
            });
        }

        public void ReloadSamples()
        {
            string path = SamplesFilePath;
            if (!File.Exists(path))
            {
                string streamingPath = Path.Combine(Application.streamingAssetsPath, _samplesFileName);
                if (File.Exists(streamingPath))
                {
                    path = streamingPath;
                }
                else
                {
                    _database = new DynamicSignDatabase();
                    return;
                }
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
                    float cost = ComputeFrameDistance(liveFrame, templateSeq[j - 1].hand0Landmarks);
                    float minPrev = Mathf.Min(prevRow[j], Mathf.Min(currRow[j - 1], prevRow[j - 1]));
                    currRow[j] = cost + minPrev;
                }

                // Swap rows
                var temp = prevRow;
                prevRow = currRow;
                currRow = temp;
            }

            return prevRow[m] / (n + m);
        }

        private static float ComputeFrameDistance(Vector3[] a, Vector3[] b)
        {
            if (a == null || b == null || a.Length < 21 || b.Length < 21)
            {
                return 10f;
            }

            float sum = 0f;
            for (int i = 1; i < 21; i++)
            {
                float dx = a[i].x - b[i].x;
                float dy = a[i].y - b[i].y;
                float dz = a[i].z - b[i].z;
                sum += Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            return sum / 20f;
        }
    }
}
