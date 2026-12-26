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
        public int handCount = 1;
        public Vector3[] hand0Landmarks;
        public Vector3[] hand1Landmarks;
        public Vector3 hand1Offset;
    }

    [Serializable]
    public class DynamicSignSample
    {
        public string label;
        public int handCount = 1;
        public List<DynamicSignFrame> frames = new List<DynamicSignFrame>();
    }

    [Serializable]
    public class DynamicSignDatabase
    {
        public List<DynamicSignSample> samples = new List<DynamicSignSample>();
    }

    internal sealed class FrameFeature
    {
        public int handCount;
        public Vector3[] hand0;
        public float[] ext0;
        public float[] pairs0;
        public Vector2[] vel0;

        public Vector3[] hand1;
        public float[] ext1;
        public float[] pairs1;
        public Vector2[] vel1;

        public Vector3 hand1Offset;
    }

    internal sealed class CompiledSignTemplate
    {
        public string label;
        public int handCount;
        public List<DynamicSignFrame> rawFrames;
        public FrameFeature[] features;
    }

    /// <summary>
    /// Recognizes both 1-handed AND 2-handed dynamic ASL signs using EMA-smoothed live landmarks,
    /// multi-feature DTW (pose + rotation-invariant finger curls + fingertip spread + motion velocity),
    /// relative 2-hand wrist offset, hard finger-state mismatch penalties, strict hand-count matching,
    /// and a runner-up margin gate so conflicting signs never trigger on the same gesture.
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
        [SerializeField, Range(0f, 1f)] private float _minConfidenceThreshold = 0.45f;
        [SerializeField] private float _distanceSensitivity = 2.6f;
        [SerializeField, Range(0f, 0.3f)] private float _minWinnerMargin = 0.045f;
        [SerializeField] private float _velocityWeight = 0.45f;
        [SerializeField] private float _relativeHandOffsetWeight = 0.14f;
        [SerializeField] private float _evaluationIntervalSeconds = 0.16f;
        [SerializeField, Range(0.1f, 1f)] private float _liveSmoothingAlpha = 0.45f;
        [SerializeField] private float _zAxisWeight = 0.30f;

        /// <summary>
        /// Best matching dynamic sign label, or "None" if below threshold or ambiguous against runner-up.
        /// </summary>
        public string PredictedDynamicSign { get; private set; } = "None";

        /// <summary>
        /// Confidence score in [0, 1] for the predicted dynamic sign.
        /// </summary>
        public float DynamicConfidence { get; private set; }

        public bool HasLoadedSamples => _compiledTemplates.Count > 0;
        public string SamplesFilePath => Path.Combine(Application.persistentDataPath, _samplesFileName);

        private static readonly int[] TipIndices = { 4, 8, 12, 16, 20 };
        private static readonly int[] McpIndices = { 2, 5, 9, 13, 17 };

        private static readonly float[] LandmarkWeights =
        {
            0.0f, // 0: wrist
            0.5f, 0.7f, 1.0f, 1.6f, // Thumb
            0.6f, 0.9f, 1.2f, 1.7f, // Index
            0.6f, 0.9f, 1.2f, 1.7f, // Middle
            0.6f, 0.9f, 1.2f, 1.6f, // Ring
            0.6f, 0.9f, 1.2f, 1.6f  // Pinky
        };
        private const float TotalLandmarkWeight = 22.8f;

        private DynamicSignDatabase _database = new DynamicSignDatabase();
        private List<CompiledSignTemplate> _compiledTemplates = new List<CompiledSignTemplate>();
        private HashSet<string> _activeLabelFilter;

        private readonly List<FrameFeature> _liveWindow = new List<FrameFeature>();
        private readonly Vector3[] _emaHand0 = new Vector3[21];
        private readonly Vector3[] _emaHand1 = new Vector3[21];
        private Vector3 _emaOffset;
        private bool _hasEma0;
        private bool _hasEma1;
        private float _nextEvalTime;
        private volatile bool _isEvaluating;

        private readonly Queue<string> _recentPredictions = new Queue<string>(4);
        private readonly object _predictionLock = new object();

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
                _hasEma0 = false;
                _hasEma1 = false;
                lock (_predictionLock)
                {
                    _recentPredictions.Clear();
                }
                PredictedDynamicSign = "None";
                DynamicConfidence = 0f;
                return;
            }

            int liveHands = Mathf.Clamp(_handTrackerService.DetectedHandCount, 1, 2);

            // Deterministic left-to-right wrist ordering so live hands match dataset ordering
            Vector3[] raw0 = _handTrackerService.AllNormalizedLandmarks[0];
            Vector3[] raw1 = liveHands >= 2 ? _handTrackerService.AllNormalizedLandmarks[1] : null;
            if (liveHands >= 2 && raw1[0].x < raw0[0].x)
            {
                var tmp = raw0;
                raw0 = raw1;
                raw1 = tmp;
            }

            var norm0 = new Vector3[21];
            HandLandmarkNormalizer.Normalize(raw0, norm0);
            Vector3[] smooth0 = ApplyEma(norm0, _emaHand0, ref _hasEma0);

            Vector3[] smooth1 = null;
            Vector3 smoothOffset = Vector3.zero;
            if (liveHands >= 2)
            {
                var norm1 = new Vector3[21];
                HandLandmarkNormalizer.Normalize(raw1, norm1);
                smooth1 = ApplyEma(norm1, _emaHand1, ref _hasEma1);

                float scale0 = Mathf.Max(0.05f, Vector3.Distance(raw0[0], raw0[9]));
                Vector3 rawOffset = new Vector3(
                    Mathf.Clamp((raw1[0].x - raw0[0].x) / scale0, -5f, 5f),
                    Mathf.Clamp((raw1[0].y - raw0[0].y) / scale0, -5f, 5f),
                    Mathf.Clamp((raw1[0].z - raw0[0].z) / scale0, -2.5f, 2.5f));
                _emaOffset = Vector3.Lerp(_emaOffset, rawOffset, _liveSmoothingAlpha);
                smoothOffset = _emaOffset;
            }
            else
            {
                _hasEma1 = false;
            }

            FrameFeature prev = _liveWindow.Count > 0 ? _liveWindow[_liveWindow.Count - 1] : null;
            _liveWindow.Add(BuildFeature(liveHands, smooth0, smooth1, smoothOffset, prev));

            if (_liveWindow.Count > _windowSize)
            {
                _liveWindow.RemoveAt(0);
            }

            if (_compiledTemplates.Count == 0 || _liveWindow.Count < _minFramesToEvaluate)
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

            var snapshot = _liveWindow.ToArray();
            // Count how many recent frames had 2 hands visible
            int twoHandFrames = 0;
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i].handCount >= 2) twoHandFrames++;
            }
            bool liveIsTwoHand = twoHandFrames >= Mathf.Max(3, snapshot.Length / 2);

            var templatesRef = _compiledTemplates;
            var activeFilter = _activeLabelFilter;
            float sensitivity = _distanceSensitivity;
            float minThreshold = _minConfidenceThreshold;
            float minMargin = _minWinnerMargin;
            float velWeight = _velocityWeight;
            float offWeight = _relativeHandOffsetWeight;
            float zWeight = _zAxisWeight;

            Task.Run(() =>
            {
                var bestDistByLabel = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
                float[] prevRow = new float[128];
                float[] currRow = new float[128];

                for (int s = 0; s < templatesRef.Count; s++)
                {
                    CompiledSignTemplate tmpl = templatesRef[s];
                    if (tmpl.features == null || tmpl.features.Length < 2) continue;
                    if (activeFilter != null && !activeFilter.Contains(tmpl.label)) continue;

                    // Strict hand-count gate: 2-hand signs require 2 live hands!
                    if (tmpl.handCount >= 2 && !liveIsTwoHand)
                    {
                        continue;
                    }

                    // If 2 hands are live, mildly penalize 1-hand templates so 2-hand signs always win over 1-hand collisions
                    float handCountPenalty = (tmpl.handCount == 1 && liveIsTwoHand) ? 0.28f : 0f;

                    float dDirect = ComputeDtwDistance(snapshot, tmpl, false, zWeight, velWeight, offWeight, ref prevRow, ref currRow);
                    float dMirror = ComputeDtwDistance(snapshot, tmpl, true, zWeight, velWeight, offWeight, ref prevRow, ref currRow);
                    float dist = (dDirect < dMirror ? dDirect : dMirror) + handCountPenalty;

                    if (!bestDistByLabel.TryGetValue(tmpl.label, out float prevBest) || dist < prevBest)
                    {
                        bestDistByLabel[tmpl.label] = dist;
                    }
                }

                string bestLabel = "None";
                float bestDist = float.MaxValue;
                float secondBestDist = float.MaxValue;

                foreach (var kv in bestDistByLabel)
                {
                    if (kv.Value < bestDist)
                    {
                        secondBestDist = bestDist;
                        bestDist = kv.Value;
                        bestLabel = kv.Key;
                    }
                    else if (kv.Value < secondBestDist)
                    {
                        secondBestDist = kv.Value;
                    }
                }

                float bestConfidence = bestDist < float.MaxValue ? Mathf.Exp(-bestDist * sensitivity) : 0f;
                bool hasClearMargin = bestDistByLabel.Count <= 1 || (secondBestDist - bestDist) >= minMargin;

                string candidate = (bestConfidence >= minThreshold && hasClearMargin) ? bestLabel : "None";
                string stableLabel = candidate;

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

        public bool TryGetBestDemoFrames(string label, out List<DynamicSignFrame> bestFrames)
        {
            return TryGetBestDemoFrames(label, out bestFrames, out _);
        }

        public bool TryGetBestDemoFrames(string label, out List<DynamicSignFrame> bestFrames, out int handCount)
        {
            bestFrames = null;
            handCount = 1;
            if (string.IsNullOrWhiteSpace(label) || _compiledTemplates == null) return false;

            string target = label.Trim();
            for (int i = 0; i < _compiledTemplates.Count; i++)
            {
                var tmpl = _compiledTemplates[i];
                if (tmpl.rawFrames == null || tmpl.rawFrames.Count < 4) continue;
                if (string.Equals(tmpl.label, target, StringComparison.OrdinalIgnoreCase))
                {
                    bestFrames = tmpl.rawFrames;
                    handCount = Mathf.Clamp(tmpl.handCount, 1, 2);
                    return true;
                }
            }

            return false;
        }

        public int GetHandCountForSign(string label)
        {
            TryGetBestDemoFrames(label, out _, out int hc);
            return hc;
        }

        public List<string> GetAvailableLabels()
        {
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _compiledTemplates.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(_compiledTemplates[i].label))
                {
                    unique.Add(_compiledTemplates[i].label.Trim().ToLowerInvariant());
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
                _compiledTemplates = new List<CompiledSignTemplate>();
                Debug.LogWarning("[DynamicGestureRecognizer] No dynamic sign sample JSON found.");
                return;
            }

            try
            {
                string json = File.ReadAllText(path);
                _database = JsonUtility.FromJson<DynamicSignDatabase>(json) ?? new DynamicSignDatabase();
                CompileTemplates();
                int twoCount = 0;
                for (int i = 0; i < _compiledTemplates.Count; i++)
                {
                    if (_compiledTemplates[i].handCount >= 2) twoCount++;
                }
                Debug.Log($"[DynamicGestureRecognizer] Loaded {_compiledTemplates.Count} templates ({twoCount} two-handed) from {path}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[DynamicGestureRecognizer] Failed to load {path}: {ex.Message}");
                _database = new DynamicSignDatabase();
                _compiledTemplates = new List<CompiledSignTemplate>();
            }
        }

        private Vector3[] ApplyEma(Vector3[] input, Vector3[] state, ref bool hasState)
        {
            var output = new Vector3[21];
            if (!hasState)
            {
                for (int i = 0; i < 21; i++)
                {
                    Vector3 c = new Vector3(input[i].x, input[i].y, Mathf.Clamp(input[i].z, -1.35f, 1.35f));
                    state[i] = c;
                    output[i] = c;
                }
                hasState = true;
                return output;
            }

            float a = _liveSmoothingAlpha;
            float invA = 1f - a;
            for (int i = 0; i < 21; i++)
            {
                float cz = Mathf.Clamp(input[i].z, -1.35f, 1.35f);
                state[i] = new Vector3(
                    a * input[i].x + invA * state[i].x,
                    a * input[i].y + invA * state[i].y,
                    a * cz + invA * state[i].z);
                output[i] = state[i];
            }
            return output;
        }

        private void CompileTemplates()
        {
            var compiled = new List<CompiledSignTemplate>(_database.samples.Count);
            for (int i = 0; i < _database.samples.Count; i++)
            {
                var sample = _database.samples[i];
                if (sample == null || sample.frames == null || sample.frames.Count < 2) continue;

                int sampleHandCount = sample.handCount >= 2 ? 2 : 1;
                var features = new FrameFeature[sample.frames.Count];
                FrameFeature prev = null;

                for (int f = 0; f < sample.frames.Count; f++)
                {
                    var fr = sample.frames[f];
                    var h0 = (fr != null && fr.hand0Landmarks != null && fr.hand0Landmarks.Length >= 21)
                        ? fr.hand0Landmarks
                        : new Vector3[21];

                    bool hasH1 = fr != null && fr.handCount >= 2 && fr.hand1Landmarks != null && fr.hand1Landmarks.Length >= 21;
                    if (hasH1) sampleHandCount = 2;

                    features[f] = BuildFeature(
                        hasH1 ? 2 : 1,
                        h0,
                        hasH1 ? fr.hand1Landmarks : null,
                        fr != null ? fr.hand1Offset : Vector3.zero,
                        prev);
                    prev = features[f];
                }

                compiled.Add(new CompiledSignTemplate
                {
                    label = sample.label != null ? sample.label.Trim() : string.Empty,
                    handCount = sampleHandCount,
                    rawFrames = sample.frames,
                    features = features
                });
            }
            _compiledTemplates = compiled;
        }

        private static FrameFeature BuildFeature(int handCount, Vector3[] h0, Vector3[] h1, Vector3 offset, FrameFeature prev)
        {
            var f = new FrameFeature
            {
                handCount = handCount,
                hand0 = h0,
                ext0 = ComputeExt(h0),
                pairs0 = ComputePairs(h0),
                vel0 = ComputeVel(h0, prev != null ? prev.hand0 : null),
                hand1Offset = offset
            };

            if (handCount >= 2 && h1 != null && h1.Length >= 21)
            {
                f.hand1 = h1;
                f.ext1 = ComputeExt(h1);
                f.pairs1 = ComputePairs(h1);
                f.vel1 = ComputeVel(h1, prev != null ? prev.hand1 : null);
            }

            return f;
        }

        private static float[] ComputeExt(Vector3[] lms)
        {
            var ext = new float[5];
            Vector3 w = lms[0];
            for (int f = 0; f < 5; f++)
            {
                float td = Vector3.Distance(lms[TipIndices[f]], w);
                float md = Mathf.Max(0.05f, Vector3.Distance(lms[McpIndices[f]], w));
                ext[f] = td / md;
            }
            return ext;
        }

        private static float[] ComputePairs(Vector3[] lms)
        {
            var pairs = new float[10];
            int idx = 0;
            for (int a = 0; a < 5; a++)
            {
                Vector3 pa = lms[TipIndices[a]];
                for (int b = a + 1; b < 5; b++)
                {
                    pairs[idx++] = Vector3.Distance(pa, lms[TipIndices[b]]);
                }
            }
            return pairs;
        }

        private static Vector2[] ComputeVel(Vector3[] curr, Vector3[] prev)
        {
            var vel = new Vector2[5];
            if (prev == null || prev.Length < 21) return vel;
            for (int f = 0; f < 5; f++)
            {
                int ti = TipIndices[f];
                vel[f] = new Vector2(
                    Mathf.Clamp(curr[ti].x - prev[ti].x, -0.5f, 0.5f),
                    Mathf.Clamp(curr[ti].y - prev[ti].y, -0.5f, 0.5f));
            }
            return vel;
        }

        private static float ComputeDtwDistance(
            FrameFeature[] liveSeq,
            CompiledSignTemplate tmpl,
            bool mirrorX,
            float zWeight,
            float velWeight,
            float offWeight,
            ref float[] prevRow,
            ref float[] currRow)
        {
            FrameFeature[] tmplSeq = tmpl.features;
            int n = liveSeq.Length;
            int m = tmplSeq.Length;

            if (m + 1 > prevRow.Length)
            {
                prevRow = new float[m + 1];
                currRow = new float[m + 1];
            }

            for (int j = 0; j <= m; j++) prevRow[j] = float.MaxValue;
            prevRow[0] = 0f;

            bool isTwoHandTmpl = tmpl.handCount >= 2;

            for (int i = 1; i <= n; i++)
            {
                currRow[0] = float.MaxValue;
                FrameFeature lf = liveSeq[i - 1];

                for (int j = 1; j <= m; j++)
                {
                    FrameFeature tf = tmplSeq[j - 1];
                    float cost;

                    if (isTwoHandTmpl && tf.hand1 != null)
                    {
                        if (lf.hand1 != null)
                        {
                            float cDirect = 0.5f * (
                                SingleHandCost(lf.hand0, lf.ext0, lf.pairs0, lf.vel0, tf.hand0, tf.ext0, tf.pairs0, tf.vel0, mirrorX, zWeight, velWeight) +
                                SingleHandCost(lf.hand1, lf.ext1, lf.pairs1, lf.vel1, tf.hand1, tf.ext1, tf.pairs1, tf.vel1, mirrorX, zWeight, velWeight));

                            float cSwapped = 0.5f * (
                                SingleHandCost(lf.hand0, lf.ext0, lf.pairs0, lf.vel0, tf.hand1, tf.ext1, tf.pairs1, tf.vel1, mirrorX, zWeight, velWeight) +
                                SingleHandCost(lf.hand1, lf.ext1, lf.pairs1, lf.vel1, tf.hand0, tf.ext0, tf.pairs0, tf.vel0, mirrorX, zWeight, velWeight));

                            // Relative wrist position between the two hands separates e.g. BOOK vs STOP vs HELP!
                            float signX = mirrorX ? -1f : 1f;
                            float odx = Mathf.Abs(lf.hand1Offset.x) - Mathf.Abs(tf.hand1Offset.x * signX);
                            float ody = lf.hand1Offset.y - tf.hand1Offset.y;
                            float offDist = Mathf.Clamp(Mathf.Sqrt(odx * odx + ody * ody), 0f, 3.0f);

                            cost = (cDirect < cSwapped ? cDirect : cSwapped) + offWeight * offDist;
                        }
                        else
                        {
                            cost = 1.6f; // single-hand frame inside a 2-hand sign
                        }
                    }
                    else
                    {
                        cost = SingleHandCost(lf.hand0, lf.ext0, lf.pairs0, lf.vel0, tf.hand0, tf.ext0, tf.pairs0, tf.vel0, mirrorX, zWeight, velWeight);
                    }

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

        private static float SingleHandCost(
            Vector3[] la, float[] eA, float[] pA, Vector2[] vA,
            Vector3[] tb, float[] eB, float[] pB, Vector2[] vB,
            bool mirrorX, float zWeight, float velWeight)
        {
            float signX = mirrorX ? -1f : 1f;

            float posSum = 0f;
            for (int i = 1; i < 21; i++)
            {
                float dx = la[i].x - tb[i].x * signX;
                float dy = la[i].y - tb[i].y;
                float dz = (la[i].z - tb[i].z) * zWeight;
                posSum += Mathf.Sqrt(dx * dx + dy * dy + dz * dz) * LandmarkWeights[i];
            }
            float posDist = posSum / TotalLandmarkWeight;

            float extSum = 0f;
            float statePenalty = 0f;
            for (int f = 0; f < 5; f++)
            {
                extSum += Mathf.Abs(eA[f] - eB[f]);
                if ((eA[f] > 1.48f && eB[f] < 1.12f) || (eA[f] < 1.12f && eB[f] > 1.48f))
                {
                    statePenalty += 0.14f;
                }
            }
            float extDist = extSum * 0.2f;

            float pairSum = 0f;
            for (int p = 0; p < 10; p++)
            {
                pairSum += Mathf.Abs(pA[p] - pB[p]);
            }
            float pairDist = pairSum * 0.1f;

            float velSum = 0f;
            for (int f = 0; f < 5; f++)
            {
                float vx = vA[f].x - vB[f].x * signX;
                float vy = vA[f].y - vB[f].y;
                velSum += Mathf.Sqrt(vx * vx + vy * vy);
            }
            float velDist = velSum * 0.2f;

            return 0.40f * posDist + 0.35f * extDist + 0.25f * pairDist + velWeight * velDist + statePenalty;
        }
    }
}
