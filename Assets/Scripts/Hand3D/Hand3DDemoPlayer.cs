using System.Collections.Generic;
using SignLanguageLearner.HandTracking;
using UnityEngine;

namespace SignLanguageLearner.Hand3D
{
    public enum Hand3DViewAngle
    {
        ThreeQuarter,
        Front,
        Side
    }

    /// <summary>
    /// Dual-hand color-coded 3D robot hand skeleton player locked strictly to FRONT view by default.
    /// Reconstructs 3D depth cues for monocular 2D recordings via:
    ///   • Perspective 3D studio room (receding floor grid + soft lit backdrop wall + halo ring)
    ///   • Dynamic floor contact shadow + vertical depth drop-line
    ///   • Palmar arch curvature + foreshortening-aware finger curl Z-depth boost
    /// Also supports playing back manually trained KeyframeSignDefinition sequences directly.
    /// </summary>
    public class Hand3DDemoPlayer : MonoBehaviour
    {
        [Header("Data Sources")]
        [SerializeField] private DynamicGestureRecognizer _dynamicRecognizer;
        [SerializeField] private KeyframeSignRecognizer _keyframeRecognizer;

        [Header("Render Settings")]
        [SerializeField] private int _textureSize = 768;
        [SerializeField] private Vector3 _stageOrigin = new Vector3(500f, 500f, 0f);
        [SerializeField] private Color _stageBackground = new Color(0.055f, 0.095f, 0.135f, 1f);

        [Header("Front Lock & 3D Depth")]
        [SerializeField] private float _loopDurationSeconds = 2.0f;
        [SerializeField] private float _loopPauseSeconds = 0.45f;
        [SerializeField] private float _zDepthScale = 1.75f;
        [SerializeField] private float _curlDepthBoost = 0.40f;
        [SerializeField] private bool _mirrorHorizontally = true;
        [SerializeField] private bool _isSlowMotion;
        [SerializeField] private bool _isPaused;

        public RenderTexture OutputTexture { get; private set; }
        public string CurrentSignLabel { get; private set; } = string.Empty;
        public int CurrentHandCount { get; private set; } = 1;
        public bool IsPlayingFallback { get; private set; }
        public bool IsSlowMotion => _isSlowMotion;
        public bool IsPaused => _isPaused;
        public bool IsMirrored => _mirrorHorizontally;
        public bool IsFrontLocked => true;
        public Hand3DViewAngle CurrentViewAngle => Hand3DViewAngle.Front;
        public float LoopProgress { get; private set; }

        private static readonly (int a, int b, int fingerGroup, float radius)[] BoneConnections =
        {
            (0, 1, 1, 0.130f), (1, 2, 1, 0.120f), (2, 3, 1, 0.108f), (3, 4, 1, 0.095f),
            (0, 5, 2, 0.112f), (5, 6, 2, 0.112f), (6, 7, 2, 0.100f), (7, 8, 2, 0.088f),
            (0, 9, 3, 0.112f), (9, 10, 3, 0.115f), (10, 11, 3, 0.102f), (11, 12, 3, 0.090f),
            (0, 13, 4, 0.108f), (13, 14, 4, 0.108f), (14, 15, 4, 0.096f), (15, 16, 4, 0.084f),
            (0, 17, 5, 0.102f), (17, 18, 5, 0.098f), (18, 19, 5, 0.088f), (19, 20, 5, 0.076f),
            (5, 9, 0, 0.095f), (9, 13, 0, 0.095f), (13, 17, 0, 0.090f), (1, 5, 0, 0.098f)
        };

        private static readonly int[] FingertipIndices = { 4, 8, 12, 16, 20 };
        private static readonly int[] DipIndices = { 3, 7, 11, 15, 19 };
        private static readonly int[] McpIndices = { 2, 5, 9, 13, 17 };

        // Hand 0 (Primary Robot Skeleton)
        private static readonly Color H0Wrist = new Color(0.16f, 0.78f, 0.86f);
        private static readonly Color H0PalmFront = new Color(0.20f, 0.48f, 0.58f);
        private static readonly Color H0PalmBack = new Color(0.08f, 0.18f, 0.25f);
        private static readonly Color[] H0Fingers =
        {
            new Color(0.22f, 0.50f, 0.62f),
            new Color(1.00f, 0.45f, 0.25f),
            new Color(0.16f, 0.72f, 0.98f),
            new Color(0.36f, 0.84f, 0.12f),
            new Color(1.00f, 0.78f, 0.08f),
            new Color(0.78f, 0.46f, 0.98f)
        };

        // Hand 1 (Secondary Robot Skeleton)
        private static readonly Color H1Wrist = new Color(0.95f, 0.52f, 0.32f);
        private static readonly Color H1PalmFront = new Color(0.46f, 0.32f, 0.58f);
        private static readonly Color H1PalmBack = new Color(0.18f, 0.12f, 0.26f);
        private static readonly Color[] H1Fingers =
        {
            new Color(0.46f, 0.32f, 0.60f),
            new Color(1.00f, 0.66f, 0.16f),
            new Color(1.00f, 0.38f, 0.58f),
            new Color(0.28f, 0.90f, 0.78f),
            new Color(1.00f, 0.88f, 0.28f),
            new Color(0.64f, 0.68f, 1.00f)
        };

        private sealed class RobotHandRig
        {
            public GameObject root;
            public Transform[] joints = new Transform[21];
            public Transform[] bones = new Transform[BoneConnections.Length];
            public Transform[] nails = new Transform[FingertipIndices.Length];
            public Transform palmFront;
            public Transform palmBack;
            public Transform wristCuff;
            public Transform shadowDisk;
            public Transform depthDropLine;
            public TrailRenderer[] trails = new TrailRenderer[3];
            public readonly Vector3[] target = new Vector3[21];
            public readonly Vector3[] smoothed = new Vector3[21];

            public void ClearTrails()
            {
                for (int i = 0; i < trails.Length; i++)
                {
                    if (trails[i] != null) trails[i].Clear();
                }
            }

            public void SetActive(bool active)
            {
                if (root != null && root.activeSelf != active) root.SetActive(active);
                if (shadowDisk != null && shadowDisk.gameObject.activeSelf != active) shadowDisk.gameObject.SetActive(active);
                if (depthDropLine != null && depthDropLine.gameObject.activeSelf != active) depthDropLine.gameObject.SetActive(active);
            }
        }

        private GameObject _stageRoot;
        private Camera _stageCamera;
        private Transform _turntable;
        private Transform _glowRing;
        private RobotHandRig _rig0;
        private RobotHandRig _rig1;

        private List<DynamicSignFrame> _activeFrames;
        private List<Vector3> _keyframeOffsets;
        private readonly List<Material> _createdMaterials = new List<Material>();
        private float _playbackTime;
        private float _pauseTimer;
        private float _userYaw;
        private float _userPitch;
        private Hand3DViewAngle _currentViewAngle = Hand3DViewAngle.Front;
        private bool _stageInitialized;

        private void Awake()
        {
            EnsureStage();
        }

        private void OnDestroy()
        {
            if (OutputTexture != null)
            {
                OutputTexture.Release();
                Destroy(OutputTexture);
                OutputTexture = null;
            }
            if (_stageRoot != null)
            {
                Destroy(_stageRoot);
                _stageRoot = null;
            }
            for (int i = 0; i < _createdMaterials.Count; i++)
            {
                if (_createdMaterials[i] != null) Destroy(_createdMaterials[i]);
            }
            _createdMaterials.Clear();
        }

        public void SetRecognizer(DynamicGestureRecognizer recognizer)
        {
            _dynamicRecognizer = recognizer;
        }

        public void SetKeyframeRecognizer(KeyframeSignRecognizer keyframeRecognizer)
        {
            _keyframeRecognizer = keyframeRecognizer;
        }

        public void HideHands()
        {
            _rig0?.SetActive(false);
            _rig1?.SetActive(false);
        }

        /// <summary>
        /// Directly previews a list of manually captured SignKeyframes in the locked-front 3D hand window.
        /// </summary>
        public void PlayKeyframes(string label, List<SignKeyframe> keyframes)
        {
            EnsureStage();

            CurrentSignLabel = string.IsNullOrWhiteSpace(label) ? string.Empty : label.Trim();
            _playbackTime = 0f;
            _pauseTimer = 0f;
            LoopProgress = 0f;
            IsPlayingFallback = false;
            _keyframeOffsets = new List<Vector3>();
            Vector3 firstWrist = keyframes != null && keyframes.Count > 0 && keyframes[0] != null
                ? keyframes[0].wrist0 : Vector3.zero;

            if (keyframes == null || keyframes.Count == 0)
            {
                _activeFrames = null;
                CurrentHandCount = 1;
                IsPlayingFallback = true;
                ApplyFallbackPose(0f);
                System.Array.Copy(_rig0.target, _rig0.smoothed, 21);
            }
            else
            {
                int hc = 1;
                var converted = new List<DynamicSignFrame>(keyframes.Count);
                for (int i = 0; i < keyframes.Count; i++)
                {
                    var kf = keyframes[i];
                    if (kf == null || kf.hand0Landmarks == null || kf.hand0Landmarks.Length < 21) continue;
                    bool hasH1 = kf.handCount >= 2 && kf.hand1Landmarks != null && kf.hand1Landmarks.Length >= 21;
                    if (hasH1) hc = 2;

                    converted.Add(new DynamicSignFrame
                    {
                        handCount = hasH1 ? 2 : 1,
                        hand0Landmarks = kf.hand0Landmarks,
                        hand1Landmarks = hasH1 ? kf.hand1Landmarks : null,
                        hand1Offset = hasH1 && kf.hasSpatialData
                            ? (kf.wrist1 - kf.wrist0) / Mathf.Max(0.01f, kf.handScale)
                            : hasH1 ? new Vector3(1.55f, 0f, 0f) : Vector3.zero
                    });
                    _keyframeOffsets.Add(kf.hasSpatialData
                        ? Vector3.ClampMagnitude((kf.wrist0 - firstWrist) / Mathf.Max(0.01f, kf.handScale), 2f)
                        : Vector3.zero);
                }

                // Duplicate single-keyframe pose so the loop holds smoothly
                if (converted.Count == 1)
                {
                    converted.Add(converted[0]);
                    _keyframeOffsets.Add(_keyframeOffsets[0]);
                }

                _activeFrames = converted.Count >= 2 ? converted : null;
                CurrentHandCount = hc;
                if (_activeFrames != null)
                {
                    SnapToFrame(0);
                }
                else
                {
                    IsPlayingFallback = true;
                    ApplyFallbackPose(0f);
                    System.Array.Copy(_rig0.target, _rig0.smoothed, 21);
                }
            }

            _rig0.SetActive(true);
            _rig1.SetActive(CurrentHandCount >= 2);
            _rig0.ClearTrails();
            _rig1.ClearTrails();

            ApplyRigTransforms(_rig0);
            if (CurrentHandCount >= 2) ApplyRigTransforms(_rig1);
        }

        public void PlaySign(string label)
        {
            EnsureStage();
            _keyframeOffsets = null;

            CurrentSignLabel = string.IsNullOrWhiteSpace(label) ? string.Empty : label.Trim();

            // Prefer manually trained keyframes when available!
            if (_keyframeRecognizer != null && _keyframeRecognizer.TryGetKeyframes(CurrentSignLabel, out var kfList) && kfList.Count > 0)
            {
                PlayKeyframes(CurrentSignLabel, kfList);
                return;
            }

            _playbackTime = 0f;
            _pauseTimer = 0f;
            LoopProgress = 0f;
            _activeFrames = null;
            IsPlayingFallback = false;
            CurrentHandCount = 1;

            if (_dynamicRecognizer != null && _dynamicRecognizer.TryGetBestDemoFrames(CurrentSignLabel, out var frames, out int hc))
            {
                _activeFrames = frames;
                CurrentHandCount = hc;
                SnapToFrame(0);
            }
            else
            {
                IsPlayingFallback = true;
                ApplyFallbackPose(0f);
                System.Array.Copy(_rig0.target, _rig0.smoothed, 21);
            }

            _rig0.SetActive(true);
            _rig1.SetActive(CurrentHandCount >= 2);
            _rig0.ClearTrails();
            _rig1.ClearTrails();

            ApplyRigTransforms(_rig0);
            if (CurrentHandCount >= 2) ApplyRigTransforms(_rig1);
        }

        public void ToggleSlowMotion() => _isSlowMotion = !_isSlowMotion;
        public void TogglePause() => _isPaused = !_isPaused;
        public void ToggleMirror()
        {
            _mirrorHorizontally = !_mirrorHorizontally;
            _rig0?.ClearTrails();
            _rig1?.ClearTrails();
        }

        public void CycleViewAngle()
        {
            ResetOrbit();
        }

        public string GetViewAngleShortLabel()
        {
            return "FRONT";
        }

        public void AddOrbit(float deltaYaw, float deltaPitch)
        {
            if (IsFrontLocked) return;
            _userYaw += deltaYaw;
            _userPitch = Mathf.Clamp(_userPitch + deltaPitch, -45f, 45f);
        }

        public void ResetOrbit()
        {
            _userYaw = 0f;
            _userPitch = 0f;
        }

        private void Update()
        {
            if (!_stageInitialized) return;

            // Strictly lock turntable to straight-on FRONT view (zero rotation/sway)
            if (IsFrontLocked)
            {
                _turntable.localRotation = Quaternion.identity;
            }
            else
            {
                float py = _currentViewAngle == Hand3DViewAngle.Side ? 76f : (_currentViewAngle == Hand3DViewAngle.ThreeQuarter ? 28f : 0f);
                _turntable.localRotation = Quaternion.Euler(_userPitch, py + _userYaw, 0f);
            }

            float ringPulse = 1f + Mathf.Sin(Time.unscaledTime * 1.9f) * 0.02f;
            float ringBase = CurrentHandCount >= 2 ? 2.86f : 2.48f;
            _glowRing.localScale = new Vector3(ringBase * ringPulse, 0.015f, ringBase * ringPulse);

            float speed = _isSlowMotion ? 0.45f : 1.0f;
            if (!_isPaused)
            {
                if (_activeFrames != null && _activeFrames.Count >= 2)
                {
                    UpdateRecordedPlayback(Time.unscaledDeltaTime * speed);
                }
                else
                {
                    _playbackTime += Time.unscaledDeltaTime * speed;
                    LoopProgress = Mathf.Repeat(_playbackTime * 0.45f, 1f);
                    ApplyFallbackPose(_playbackTime);
                }
            }

            float lerpFactor = 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime);
            for (int i = 0; i < 21; i++)
            {
                _rig0.smoothed[i] = Vector3.Lerp(_rig0.smoothed[i], _rig0.target[i], lerpFactor);
                if (CurrentHandCount >= 2)
                {
                    _rig1.smoothed[i] = Vector3.Lerp(_rig1.smoothed[i], _rig1.target[i], lerpFactor);
                }
            }

            ApplyRigTransforms(_rig0);
            if (CurrentHandCount >= 2) ApplyRigTransforms(_rig1);
        }

        private void UpdateRecordedPlayback(float dt)
        {
            int count = _activeFrames.Count;
            float duration = Mathf.Max(0.8f, _loopDurationSeconds);

            if (_pauseTimer > 0f)
            {
                _pauseTimer -= dt;
                if (_pauseTimer <= 0f)
                {
                    _playbackTime = 0f;
                    _rig0.ClearTrails();
                    _rig1.ClearTrails();
                }
                LoopProgress = 1f;
                SampleInterpolatedFrame(count - 1);
                return;
            }

            _playbackTime += dt;
            float norm = Mathf.Clamp01(_playbackTime / duration);
            LoopProgress = norm;

            float eased = norm * norm * (3f - 2f * norm);
            SampleInterpolatedFrame(eased * (count - 1));
            if (_playbackTime >= duration) _pauseTimer = _loopPauseSeconds;
        }

        private void SampleInterpolatedFrame(float cursor)
        {
            int count = _activeFrames.Count;
            int i1 = Mathf.Clamp(Mathf.FloorToInt(cursor), 0, count - 1);
            int i0 = Mathf.Max(0, i1 - 1);
            int i2 = Mathf.Min(count - 1, i1 + 1);
            int i3 = Mathf.Min(count - 1, i1 + 2);
            float t = cursor - i1;

            var f0 = _activeFrames[i0];
            var f1 = _activeFrames[i1];
            var f2 = _activeFrames[i2];
            var f3 = _activeFrames[i3];

            if (f1.hand0Landmarks == null || f1.hand0Landmarks.Length < 21 ||
                f2.hand0Landmarks == null || f2.hand0Landmarks.Length < 21)
            {
                return;
            }

            float signX = _mirrorHorizontally ? -1f : 1f;
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;

            for (int j = 0; j < 21; j++)
            {
                Vector3 raw = CatmullRom(f0.hand0Landmarks[j], f1.hand0Landmarks[j], f2.hand0Landmarks[j], f3.hand0Landmarks[j], t);
                _rig0.target[j] = new Vector3(raw.x * signX, -raw.y, -raw.z * _zDepthScale);
            }
            Estimate3DPoseDepth(_rig0.target);

            for (int j = 0; j < 21; j++)
            {
                Vector3 p = _rig0.target[j];
                if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                if (p.y < minY) minY = p.y; if (p.y > maxY) maxY = p.y;
            }

            bool hasBoth = CurrentHandCount >= 2 &&
                           f1.hand1Landmarks != null && f1.hand1Landmarks.Length >= 21 &&
                           f2.hand1Landmarks != null && f2.hand1Landmarks.Length >= 21;

            if (hasBoth)
            {
                Vector3 rawOff = CatmullRom(f0.hand1Offset, f1.hand1Offset, f2.hand1Offset, f3.hand1Offset, t);
                Vector3 off = new Vector3(rawOff.x * signX, -rawOff.y, -rawOff.z * _zDepthScale * 0.7f);
                if (off.magnitude > 3.2f) off = off.normalized * 3.2f;

                for (int j = 0; j < 21; j++)
                {
                    Vector3 raw = CatmullRom(GetH1(f0, j), GetH1(f1, j), GetH1(f2, j), GetH1(f3, j), t);
                    _rig1.target[j] = new Vector3(raw.x * signX, -raw.y, -raw.z * _zDepthScale);
                }
                Estimate3DPoseDepth(_rig1.target);

                for (int j = 0; j < 21; j++)
                {
                    Vector3 p = _rig1.target[j] + off;
                    _rig1.target[j] = p;
                    if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y; if (p.y > maxY) maxY = p.y;
                }
            }

            float cx = (minX + maxX) * 0.5f;
            float cy = (minY + maxY) * 0.5f;
            float span = Mathf.Max(hasBoth ? 2.6f : 1.55f, Mathf.Max(maxY - minY, maxX - minX));
            float targetBox = hasBoth ? 2.68f : 2.12f;
            float uniformScale = targetBox / span;
            float bob = Mathf.Sin(Time.unscaledTime * 1.6f) * 0.025f;
            Vector3 motion = Vector3.zero;
            if (_keyframeOffsets != null && _keyframeOffsets.Count == count)
            {
                Vector3 rawMotion = Vector3.Lerp(_keyframeOffsets[i1], _keyframeOffsets[i2], t);
                motion = new Vector3(rawMotion.x * signX, -rawMotion.y, -rawMotion.z * _zDepthScale) * 0.55f;
            }

            for (int i = 0; i < 21; i++)
            {
                Vector3 p0 = _rig0.target[i];
                _rig0.target[i] = new Vector3((p0.x - cx) * uniformScale, (p0.y - cy) * uniformScale + 0.16f + bob, p0.z * uniformScale);
                _rig0.target[i] += motion;

                if (hasBoth)
                {
                    Vector3 p1 = _rig1.target[i];
                    _rig1.target[i] = new Vector3((p1.x - cx) * uniformScale, (p1.y - cy) * uniformScale + 0.16f + bob, p1.z * uniformScale);
                    _rig1.target[i] += motion;
                }
            }
        }

        /// <summary>
        /// Reconstructs realistic 3D depth relief from monocular landmarks:
        ///   • Curved transverse palmar arch across knuckles (5, 9, 13, 17)
        ///   • Foreshortening-based forward curl push on bent DIP & TIP joints
        /// </summary>
        private void Estimate3DPoseDepth(Vector3[] pts)
        {
            // Natural curved knuckle arch so the palm never looks like a flat board
            pts[5].z += 0.03f;
            pts[9].z += 0.06f;
            pts[13].z += 0.04f;
            pts[17].z -= 0.02f;

            if (_curlDepthBoost <= 0.001f) return;

            Vector3 w = pts[0];
            for (int f = 0; f < 5; f++)
            {
                int mcp = McpIndices[f];
                int dip = DipIndices[f];
                int tip = FingertipIndices[f];

                float mcpDist = Mathf.Max(0.15f, Vector2.Distance(pts[mcp], w));
                float tipDist = Vector2.Distance(pts[tip], w);
                float ratio = tipDist / mcpDist;

                float curlAmount = Mathf.Clamp01((1.65f - ratio) / 0.90f);
                if (curlAmount > 0f)
                {
                    float zPush = curlAmount * _curlDepthBoost;
                    pts[dip].z -= zPush * 0.55f;
                    pts[tip].z -= zPush;
                }
            }
        }

        private void SnapToFrame(int idx)
        {
            SampleInterpolatedFrame(idx);
            System.Array.Copy(_rig0.target, _rig0.smoothed, 21);
            System.Array.Copy(_rig1.target, _rig1.smoothed, 21);
        }

        private void ApplyFallbackPose(float time)
        {
            float signX = _mirrorHorizontally ? -1f : 1f;
            float wave = Mathf.Sin(time * 3.0f) * 0.16f;
            float curl = 0.14f + 0.10f * Mathf.Sin(time * 2.0f);

            Vector3 wrist = new Vector3(wave * 0.2f, -0.78f, 0f);
            _rig0.target[0] = wrist;
            _rig0.target[1] = wrist + new Vector3(0.42f * signX, 0.26f, -0.06f);
            _rig0.target[2] = wrist + new Vector3(0.68f * signX, 0.52f, -0.10f);
            _rig0.target[3] = wrist + new Vector3(0.88f * signX, 0.78f, -0.14f);
            _rig0.target[4] = wrist + new Vector3(1.02f * signX, 1.02f, -0.18f);

            float[] baseX = { 0.34f, 0.07f, -0.19f, -0.44f };
            float[] heights = { 0.86f, 0.96f, 0.88f, 0.68f };
            for (int f = 0; f < 4; f++)
            {
                int start = 5 + f * 4;
                float bx = (baseX[f] + wave * 0.22f) * signX;
                Vector3 mcp = wrist + new Vector3(bx, 0.86f, 0f);
                _rig0.target[start] = mcp;
                _rig0.target[start + 1] = mcp + new Vector3(0f, heights[f] * 0.38f, -curl);
                _rig0.target[start + 2] = mcp + new Vector3(0f, heights[f] * 0.70f, -curl * 2.1f);
                _rig0.target[start + 3] = mcp + new Vector3(0f, heights[f], -curl * 2.8f);
            }
        }

        private void ApplyRigTransforms(RobotHandRig rig)
        {
            float sizeMul = CurrentHandCount >= 2 ? 0.86f : 1.0f;

            for (int i = 0; i < 21; i++)
            {
                rig.joints[i].localPosition = rig.smoothed[i];
            }

            for (int i = 0; i < BoneConnections.Length; i++)
            {
                var (a, b, _, radius) = BoneConnections[i];
                Vector3 pA = rig.smoothed[a];
                Vector3 pB = rig.smoothed[b];
                Vector3 delta = pB - pA;
                float len = delta.magnitude;

                Transform bone = rig.bones[i];
                bone.localPosition = (pA + pB) * 0.5f;
                if (len > 0.0001f) bone.localRotation = Quaternion.FromToRotation(Vector3.up, delta.normalized);
                float r = radius * sizeMul;
                bone.localScale = new Vector3(r, Mathf.Max(0.01f, len * 0.5f), r);
            }

            Vector3 w = rig.smoothed[0];
            Vector3 idxMcp = rig.smoothed[5];
            Vector3 midMcp = rig.smoothed[9];
            Vector3 pnkMcp = rig.smoothed[17];

            Vector3 palmCenter = (w + idxMcp + midMcp + pnkMcp) * 0.25f;
            Vector3 upDir = midMcp - w;
            float palmLen = upDir.magnitude;
            float palmWidth = Vector3.Distance(idxMcp, pnkMcp);

            Vector3 palmNormal = Vector3.back;
            if (palmLen > 0.01f)
            {
                Vector3 upNorm = upDir / palmLen;
                Vector3 across = idxMcp - pnkMcp;
                if (across.sqrMagnitude > 0.0001f)
                {
                    palmNormal = Vector3.Cross(across.normalized, upNorm).normalized;
                    if (_mirrorHorizontally) palmNormal = -palmNormal;
                }

                Quaternion palmRot = Quaternion.LookRotation(palmNormal, upNorm);
                float pWidth = Mathf.Clamp(palmWidth * 0.52f, 0.20f, 0.48f);
                float pHeight = Mathf.Clamp(palmLen * 0.46f, 0.22f, 0.52f);

                rig.palmFront.localPosition = palmCenter + palmNormal * (0.045f * sizeMul);
                rig.palmFront.localRotation = palmRot;
                rig.palmFront.localScale = new Vector3(pWidth, pHeight, 0.08f * sizeMul);

                rig.palmBack.localPosition = palmCenter - palmNormal * (0.045f * sizeMul);
                rig.palmBack.localRotation = palmRot;
                rig.palmBack.localScale = new Vector3(pWidth * 0.96f, pHeight * 0.96f, 0.075f * sizeMul);

                rig.wristCuff.localPosition = w - upNorm * (0.16f * sizeMul);
                rig.wristCuff.localRotation = Quaternion.FromToRotation(Vector3.up, upNorm);
                rig.wristCuff.localScale = new Vector3(
                    Mathf.Clamp(palmWidth * 0.62f, 0.24f, 0.56f),
                    0.12f * sizeMul,
                    0.22f * sizeMul);
            }

            for (int f = 0; f < FingertipIndices.Length; f++)
            {
                Vector3 tip = rig.smoothed[FingertipIndices[f]];
                Vector3 fingerDir = tip - rig.smoothed[DipIndices[f]];
                if (fingerDir.sqrMagnitude < 0.0001f) fingerDir = Vector3.up;
                fingerDir.Normalize();

                rig.nails[f].localPosition = tip - palmNormal * (0.080f * sizeMul) + fingerDir * (0.022f * sizeMul);
                rig.nails[f].localRotation = Quaternion.LookRotation(-palmNormal, fingerDir);
            }

            // Grounded contact shadow + subtle vertical depth drop-line connecting hand to the 3D floor!
            const float floorY = -1.56f;
            if (rig.shadowDisk != null)
            {
                float heightFactor = Mathf.Clamp(1f - (palmCenter.y + 0.4f) * 0.24f, 0.42f, 1.05f) * sizeMul;
                rig.shadowDisk.localPosition = new Vector3(palmCenter.x, floorY, palmCenter.z);
                rig.shadowDisk.localScale = new Vector3(1.12f * heightFactor, 0.01f, 0.72f * heightFactor);
            }
            if (rig.depthDropLine != null)
            {
                float lineLen = Mathf.Max(0.05f, w.y - floorY);
                rig.depthDropLine.localPosition = new Vector3(w.x, floorY + lineLen * 0.5f, w.z);
                rig.depthDropLine.localScale = new Vector3(0.018f, lineLen * 0.5f, 0.018f);
            }
        }

        private static Vector3 GetH1(DynamicSignFrame fr, int j)
        {
            if (fr.hand1Landmarks != null && fr.hand1Landmarks.Length >= 21) return fr.hand1Landmarks[j];
            return Vector3.zero;
        }

        private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (
                (2f * p1) +
                (-p0 + p2) * t +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * t3
            );
        }

        private void EnsureStage()
        {
            if (_stageInitialized) return;

            OutputTexture = new RenderTexture(_textureSize, _textureSize, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4,
                name = "Hand3DDemo_RT"
            };
            OutputTexture.Create();

            _stageRoot = new GameObject("Hand3DDemoStage");
            _stageRoot.transform.position = _stageOrigin;

            // Slightly elevated straight-on front camera so the receding 3D floor grid gives instant room depth!
            var camObj = new GameObject("Hand3DCamera");
            camObj.transform.SetParent(_stageRoot.transform, false);
            camObj.transform.localPosition = new Vector3(0f, 0.52f, -5.20f);
            camObj.transform.LookAt(_stageOrigin + new Vector3(0f, -0.06f, 0f));

            _stageCamera = camObj.AddComponent<Camera>();
            _stageCamera.targetTexture = OutputTexture;
            _stageCamera.clearFlags = CameraClearFlags.SolidColor;
            _stageCamera.backgroundColor = _stageBackground;
            _stageCamera.fieldOfView = 38f;
            _stageCamera.nearClipPlane = 0.1f;
            _stageCamera.farClipPlane = 30f;
            _stageCamera.allowHDR = false;

            // Crisp 3-point studio lighting so every bone & joint has strong front-to-back shading contrast
            CreateLight("KeyLight", Quaternion.Euler(36f, -34f, 0f), new Color(1f, 0.98f, 0.92f), 1.60f);
            CreateLight("RimLight", Quaternion.Euler(14f, 156f, 0f), new Color(0.38f, 0.88f, 1f), 1.25f);
            CreateLight("FillLight", Quaternion.Euler(-18f, 48f, 0f), new Color(0.50f, 0.68f, 0.85f), 0.45f);

            // 3D Studio Environment: receding floor plane + perspective grid + subtle lit backdrop wall
            BuildStudioEnvironment();

            var turntableObj = new GameObject("HandTurntable");
            turntableObj.transform.SetParent(_stageRoot.transform, false);
            _turntable = turntableObj.transform;

            _rig0 = BuildRobotHandRig("RobotHand0", H0Wrist, H0PalmFront, H0PalmBack, H0Fingers);
            _rig1 = BuildRobotHandRig("RobotHand1", H1Wrist, H1PalmFront, H1PalmBack, H1Fingers);
            _rig1.SetActive(false);

            _stageInitialized = true;
            PlaySign("hello");
        }

        private void BuildStudioEnvironment()
        {
            const float floorY = -1.60f;

            // Wide dark studio floor
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "StudioFloor";
            DestroyCollider(floor);
            floor.transform.SetParent(_stageRoot.transform, false);
            floor.transform.localPosition = new Vector3(0f, floorY - 0.04f, 1.5f);
            floor.transform.localScale = new Vector3(12f, 0.06f, 12f);
            SetMaterial(floor, new Color(0.045f, 0.082f, 0.118f), new Color(0.01f, 0.025f, 0.04f), 0.45f);

            // Glowing pedestal ring
            var ringObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ringObj.name = "PedestalRing";
            DestroyCollider(ringObj);
            ringObj.transform.SetParent(_stageRoot.transform, false);
            ringObj.transform.localPosition = new Vector3(0f, floorY, 0f);
            ringObj.transform.localScale = new Vector3(2.48f, 0.015f, 2.48f);
            SetMaterial(ringObj, new Color(0.12f, 0.36f, 0.50f), new Color(0.09f, 0.42f, 0.60f), 0.78f);
            _glowRing = ringObj.transform;

            var innerDisk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            innerDisk.name = "PedestalCore";
            DestroyCollider(innerDisk);
            innerDisk.transform.SetParent(_stageRoot.transform, false);
            innerDisk.transform.localPosition = new Vector3(0f, floorY + 0.015f, 0f);
            innerDisk.transform.localScale = new Vector3(2.10f, 0.012f, 2.10f);
            SetMaterial(innerDisk, new Color(0.04f, 0.09f, 0.13f), new Color(0.015f, 0.04f, 0.065f), 0.55f);

            // Receding perspective grid lines along X and Z
            for (int i = -3; i <= 3; i++)
            {
                float offset = i * 0.9f;
                bool isCenter = i == 0;
                float thick = isCenter ? 0.022f : 0.012f;
                Color col = isCenter ? new Color(0.18f, 0.48f, 0.64f) : new Color(0.09f, 0.22f, 0.32f);
                CreateFloorLine($"GridX_{i}", new Vector3(0f, floorY + 0.026f, offset + 1.0f), new Vector3(7.6f, 0.008f, thick), col);
                CreateFloorLine($"GridZ_{i}", new Vector3(offset, floorY + 0.026f, 1.0f), new Vector3(thick, 0.008f, 7.6f), col);
            }

            // Soft distant vertical backdrop wall catching key/rim lighting for real room depth
            var backdrop = GameObject.CreatePrimitive(PrimitiveType.Cube);
            backdrop.name = "StudioBackdrop";
            DestroyCollider(backdrop);
            backdrop.transform.SetParent(_stageRoot.transform, false);
            backdrop.transform.localPosition = new Vector3(0f, 1.6f, 4.6f);
            backdrop.transform.localScale = new Vector3(14f, 9f, 0.1f);
            SetMaterial(backdrop, new Color(0.06f, 0.12f, 0.17f), new Color(0.02f, 0.045f, 0.075f), 0.2f);
        }

        private RobotHandRig BuildRobotHandRig(string rigName, Color wristCol, Color palmFrontCol, Color palmBackCol, Color[] fingerCols)
        {
            var rig = new RobotHandRig();
            rig.root = new GameObject(rigName);
            rig.root.transform.SetParent(_turntable, false);

            var shadowObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            shadowObj.name = $"{rigName}_Shadow";
            DestroyCollider(shadowObj);
            shadowObj.transform.SetParent(_turntable, false);
            SetMaterial(shadowObj, new Color(0.01f, 0.025f, 0.035f), Color.black, 0.05f);
            rig.shadowDisk = shadowObj.transform;

            var dropObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            dropObj.name = $"{rigName}_DepthDropLine";
            DestroyCollider(dropObj);
            dropObj.transform.SetParent(_turntable, false);
            SetMaterial(dropObj, new Color(0.18f, 0.56f, 0.72f), new Color(0.08f, 0.30f, 0.42f), 0.4f);
            rig.depthDropLine = dropObj.transform;

            var pf = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            pf.name = "PalmFront"; DestroyCollider(pf); pf.transform.SetParent(rig.root.transform, false);
            SetMaterial(pf, palmFrontCol, Color.black, 0.35f);
            rig.palmFront = pf.transform;

            var pb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            pb.name = "PalmBack"; DestroyCollider(pb); pb.transform.SetParent(rig.root.transform, false);
            SetMaterial(pb, palmBackCol, Color.black, 0.30f);
            rig.palmBack = pb.transform;

            var cuff = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cuff.name = "WristCuff"; DestroyCollider(cuff); cuff.transform.SetParent(rig.root.transform, false);
            SetMaterial(cuff, Color.Lerp(palmBackCol, Color.white, 0.14f), palmFrontCol * 0.12f, 0.72f);
            rig.wristCuff = cuff.transform;

            for (int i = 0; i < 21; i++)
            {
                var joint = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                joint.name = $"Joint_{i}"; DestroyCollider(joint); joint.transform.SetParent(rig.root.transform, false);
                bool isTip = i == 4 || i == 8 || i == 12 || i == 16 || i == 20;
                float size = i == 0 ? 0.22f : (isTip ? 0.20f : 0.145f);
                joint.transform.localScale = Vector3.one * size;
                Color c = GetJointColor(i, wristCol, fingerCols);
                SetMaterial(joint, c, isTip ? c * 0.48f : c * 0.12f, 0.80f);
                rig.joints[i] = joint.transform;
            }

            for (int f = 0; f < FingertipIndices.Length; f++)
            {
                var nail = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                nail.name = $"Nail_{FingertipIndices[f]}"; DestroyCollider(nail); nail.transform.SetParent(rig.root.transform, false);
                nail.transform.localScale = new Vector3(0.105f, 0.125f, 0.038f);
                SetMaterial(nail, new Color(0.95f, 0.97f, 1f), new Color(0.35f, 0.42f, 0.48f), 0.92f);
                rig.nails[f] = nail.transform;
            }

            rig.trails[0] = AddTrail(rig.joints[4].gameObject, fingerCols[1], 0.056f, 0.50f);
            rig.trails[1] = AddTrail(rig.joints[8].gameObject, fingerCols[2], 0.072f, 0.60f);
            rig.trails[2] = AddTrail(rig.joints[12].gameObject, fingerCols[3], 0.054f, 0.50f);

            for (int i = 0; i < BoneConnections.Length; i++)
            {
                var (_, _, group, _) = BoneConnections[i];
                var bone = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                bone.name = $"Bone_{i}"; DestroyCollider(bone); bone.transform.SetParent(rig.root.transform, false);
                Color c = fingerCols[group];
                SetMaterial(bone, Color.Lerp(c, Color.white, 0.16f), c * 0.12f, 0.72f);
                rig.bones[i] = bone.transform;
            }

            return rig;
        }

        private void CreateFloorLine(string name, Vector3 localPos, Vector3 scale, Color color)
        {
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = name; DestroyCollider(bar); bar.transform.SetParent(_stageRoot.transform, false);
            bar.transform.localPosition = localPos;
            bar.transform.localScale = scale;
            SetMaterial(bar, color, color * 0.35f, 0.35f);
        }

        private void CreateLight(string name, Quaternion rotation, Color color, float intensity)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(_stageRoot.transform, false);
            obj.transform.localRotation = rotation;
            var light = obj.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
        }

        private TrailRenderer AddTrail(GameObject target, Color color, float width, float time)
        {
            var trail = target.AddComponent<TrailRenderer>();
            trail.time = time;
            trail.startWidth = width;
            trail.endWidth = 0.008f;
            trail.minVertexDistance = 0.04f;
            trail.numCornerVertices = 4;
            trail.numCapVertices = 4;

            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
            var mat = new Material(shader) { color = color };
            _createdMaterials.Add(mat);
            trail.material = mat;

            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(color, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0f, 1f) }
            );
            trail.colorGradient = gradient;
            return trail;
        }

        private void SetMaterial(GameObject obj, Color albedo, Color emission, float smoothness)
        {
            var shader = Shader.Find("Standard");
            var mat = new Material(shader) { color = albedo };
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.14f);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
            }
            _createdMaterials.Add(mat);
            var renderer = obj.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = mat;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }

        private static Color GetJointColor(int index, Color wristCol, Color[] fingerCols)
        {
            if (index == 0) return wristCol;
            if (index <= 4) return fingerCols[1];
            if (index <= 8) return fingerCols[2];
            if (index <= 12) return fingerCols[3];
            if (index <= 16) return fingerCols[4];
            return fingerCols[5];
        }

        private static void DestroyCollider(GameObject obj)
        {
            var col = obj.GetComponent<Collider>();
            if (col != null) Destroy(col);
        }
    }
}
