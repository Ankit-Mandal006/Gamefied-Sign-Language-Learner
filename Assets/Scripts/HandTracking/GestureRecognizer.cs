using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SignLanguageLearner.HandTracking
{
    [Serializable]
    public class SignSample
    {
        public string label;
        public int handCount = 1;
        public Vector3[] hand0Landmarks;
        public Vector3[] hand1Landmarks;
    }

    [Serializable]
    public class SignSampleDatabase
    {
        public List<SignSample> samples = new List<SignSample>();
    }

    /// <summary>
    /// Compares live normalized hand landmarks (1 or 2 hands) against stored sign samples in JSON
    /// and outputs PredictedSign and Confidence (0 to 1).
    /// </summary>
    public class GestureRecognizer : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private HandTrackerService _handTrackerService;

        [Header("Recognition Settings")]
        [SerializeField] private string _samplesFileName = "sign_samples.json";
        [SerializeField, Range(0f, 1f)] private float _minConfidenceThreshold = 0.55f;
        [SerializeField] private float _distanceSensitivity = 2.5f;

        /// <summary>
        /// Best matching sign label, or "None" if no hand is detected or confidence is below threshold.
        /// </summary>
        public string PredictedSign { get; private set; } = "None";

        /// <summary>
        /// Confidence score in [0, 1] for the predicted sign.
        /// </summary>
        public float Confidence { get; private set; }

        public string SamplesFilePath => Path.Combine(Application.persistentDataPath, _samplesFileName);

        private SignSampleDatabase _database = new SignSampleDatabase();
        private HashSet<string> _activeLabelFilter;
        private readonly Vector3[] _liveHand0 = new Vector3[21];
        private readonly Vector3[] _liveHand1 = new Vector3[21];

        /// <summary>
        /// Restricts static recognition to only the given sign labels (case-insensitive).
        /// Pass null to match all loaded samples, or an empty collection to match none.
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
                _activeLabelFilter = set;
            }

            PredictedSign = "None";
            Confidence = 0f;
        }

        private void Awake()
        {
            ReloadSamples();
        }

        private void Update()
        {
            if (_handTrackerService == null || !_handTrackerService.IsHandDetected || _database.samples.Count == 0)
            {
                PredictedSign = "None";
                Confidence = 0f;
                return;
            }

            int liveHandCount = _handTrackerService.DetectedHandCount;
            HandLandmarkNormalizer.Normalize(_handTrackerService.AllNormalizedLandmarks[0], _liveHand0);
            if (liveHandCount >= 2)
            {
                HandLandmarkNormalizer.Normalize(_handTrackerService.AllNormalizedLandmarks[1], _liveHand1);
            }

            string bestLabel = "None";
            float bestConfidence = 0f;

            for (int s = 0; s < _database.samples.Count; s++)
            {
                SignSample sample = _database.samples[s];
                if (sample.hand0Landmarks == null || sample.hand0Landmarks.Length < 21)
                {
                    continue;
                }

                if (_activeLabelFilter != null && !_activeLabelFilter.Contains(sample.label))
                {
                    continue;
                }

                float meanDist;
                if (sample.handCount >= 2)
                {
                    if (liveHandCount < 2 || sample.hand1Landmarks == null || sample.hand1Landmarks.Length < 21)
                    {
                        continue;
                    }

                    // Check both hand orderings so MediaPipe's hand index order doesn't break 2-hand matching
                    float directDist = 0.5f * (
                        ComputeMeanLandmarkDistance(_liveHand0, sample.hand0Landmarks) +
                        ComputeMeanLandmarkDistance(_liveHand1, sample.hand1Landmarks)
                    );
                    float swappedDist = 0.5f * (
                        ComputeMeanLandmarkDistance(_liveHand0, sample.hand1Landmarks) +
                        ComputeMeanLandmarkDistance(_liveHand1, sample.hand0Landmarks)
                    );
                    meanDist = Mathf.Min(directDist, swappedDist);
                }
                else
                {
                    meanDist = ComputeMeanLandmarkDistance(_liveHand0, sample.hand0Landmarks);
                }

                float confidence = Mathf.Exp(-meanDist * _distanceSensitivity);
                if (confidence > bestConfidence)
                {
                    bestConfidence = confidence;
                    bestLabel = sample.label;
                }
            }

            if (bestConfidence >= _minConfidenceThreshold)
            {
                PredictedSign = bestLabel;
                Confidence = Mathf.Clamp01(bestConfidence);
            }
            else
            {
                PredictedSign = "None";
                Confidence = Mathf.Clamp01(bestConfidence);
            }
        }

        /// <summary>
        /// Reloads sign samples from the JSON file on disk.
        /// </summary>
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
                    _database = new SignSampleDatabase();
                    return;
                }
            }

            try
            {
                string json = File.ReadAllText(path);
                _database = JsonUtility.FromJson<SignSampleDatabase>(json) ?? new SignSampleDatabase();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[GestureRecognizer] Failed to load samples from {path}: {ex.Message}");
                _database = new SignSampleDatabase();
            }
        }

        private static float ComputeMeanLandmarkDistance(Vector3[] a, Vector3[] b)
        {
            float sum = 0f;
            // Skip index 0 (wrist) since both are normalized to (0,0,0)
            for (int i = 1; i < 21; i++)
            {
                sum += Vector3.Distance(a[i], b[i]);
            }
            return sum / 20f;
        }
    }
}
