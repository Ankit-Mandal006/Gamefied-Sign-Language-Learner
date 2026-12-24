using System.Collections.Generic;
using SignLanguageLearner.HandTracking;
using UnityEngine;

namespace SignLanguageLearner.Hand3D
{
    /// <summary>
    /// Procedural 3D articulated mannequin hand demo player that smoothly loops cleaned ASL landmark sequences
    /// inside an isolated offscreen studio stage rendered to a RenderTexture.
    /// </summary>
    public class Hand3DDemoPlayer : MonoBehaviour
    {
        [Header("Data Source")]
        [SerializeField] private DynamicGestureRecognizer _dynamicRecognizer;

        [Header("Render Settings")]
        [SerializeField] private int _textureSize = 512;
        [SerializeField] private Vector3 _stageOrigin = new Vector3(500f, 500f, 0f);
        [SerializeField] private Color _stageBackground = new Color(0.07f, 0.13f, 0.17f, 1f);

        [Header("Playback Settings")]
        [SerializeField] private float _loopDurationSeconds = 2.0f;
        [SerializeField] private float _loopPauseSeconds = 0.45f;
        [SerializeField] private bool _mirrorHorizontally = true;
        [SerializeField] private bool _isSlowMotion;
        [SerializeField] private bool _isPaused;
        [SerializeField] private bool _autoSway = true;

        /// <summary>
        /// The offscreen RenderTexture showing the live 3D looping hand animation.
        /// </summary>
        public RenderTexture OutputTexture { get; private set; }

        public string CurrentSignLabel { get; private set; } = string.Empty;
        public bool IsPlayingFallback { get; private set; }
        public bool IsSlowMotion => _isSlowMotion;
        public bool IsPaused => _isPaused;
        public bool IsMirrored => _mirrorHorizontally;
        public float LoopProgress { get; private set; }

        private static readonly (int a, int b, int fingerGroup)[] BoneConnections =
        {
            // Thumb (group 1)
            (0, 1, 1), (1, 2, 1), (2, 3, 1), (3, 4, 1),
            // Index (group 2)
            (0, 5, 2), (5, 6, 2), (6, 7, 2), (7, 8, 2),
            // Middle (group 3)
            (0, 9, 3), (9, 10, 3), (10, 11, 3), (11, 12, 3),
            // Ring (group 4)
            (0, 13, 4), (13, 14, 4), (14, 15, 4), (15, 16, 4),
            // Pinky (group 5)
            (0, 17, 5), (17, 18, 5), (18, 19, 5), (19, 20, 5),
            // Palm knuckles (group 0)
            (5, 9, 0), (9, 13, 0), (13, 17, 0), (1, 5, 0)
        };

        private static readonly Color WristColor = new Color(0.16f, 0.78f, 0.86f);
        private static readonly Color[] FingerColors =
        {
            new Color(0.24f, 0.56f, 0.68f), // 0: Palm
            new Color(1.00f, 0.45f, 0.25f), // 1: Thumb (Coral)
            new Color(0.16f, 0.72f, 0.98f), // 2: Index (Sky Blue)
            new Color(0.36f, 0.84f, 0.12f), // 3: Middle (Feather Green)
            new Color(1.00f, 0.78f, 0.08f), // 4: Ring (Gold)
            new Color(0.78f, 0.46f, 0.98f)  // 5: Pinky (Lavender)
        };

        private GameObject _stageRoot;
        private Camera _stageCamera;
        private Transform _handPivot;
        private Transform _turntable;
        private Transform[] _joints;
        private Transform[] _bones;
        private Transform _palmPad;
        private Transform _wristCuff;
        private Transform _glowRing;
        private TrailRenderer _indexTrail;
        private TrailRenderer _thumbTrail;

        private List<DynamicSignFrame> _activeFrames;
        private readonly Vector3[] _smoothedPositions = new Vector3[21];
        private readonly Vector3[] _targetPositions = new Vector3[21];
        private readonly List<Material> _createdMaterials = new List<Material>();
        private float _playbackTime;
        private float _pauseTimer;
        private float _userYaw;
        private float _userPitch;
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
                if (_createdMaterials[i] != null)
                {
                    Destroy(_createdMaterials[i]);
                }
            }
            _createdMaterials.Clear();
        }

        public void SetRecognizer(DynamicGestureRecognizer recognizer)
        {
            _dynamicRecognizer = recognizer;
        }

        /// <summary>
        /// Loads and immediately loops the 3D landmark animation for the requested ASL sign.
        /// </summary>
        public void PlaySign(string label)
        {
            EnsureStage();

            CurrentSignLabel = string.IsNullOrWhiteSpace(label) ? string.Empty : label.Trim();
            _playbackTime = 0f;
            _pauseTimer = 0f;
            LoopProgress = 0f;
            _activeFrames = null;
            IsPlayingFallback = false;

            if (_dynamicRecognizer != null && _dynamicRecognizer.TryGetBestDemoFrames(CurrentSignLabel, out var frames))
            {
                _activeFrames = frames;
                SnapToFrame(0);
            }
            else
            {
                IsPlayingFallback = true;
                ApplyFallbackPose(0f);
                System.Array.Copy(_targetPositions, _smoothedPositions, 21);
            }

            ClearTrails();
            ApplyJointTransforms();
        }

        public void ToggleSlowMotion() => _isSlowMotion = !_isSlowMotion;
        public void TogglePause() => _isPaused = !_isPaused;
        public void ToggleMirror()
        {
            _mirrorHorizontally = !_mirrorHorizontally;
            ClearTrails();
        }

        public void SetSlowMotion(bool slow) => _isSlowMotion = slow;
        public void SetPaused(bool paused) => _isPaused = paused;

        public void AddOrbit(float deltaYaw, float deltaPitch)
        {
            _userYaw += deltaYaw;
            _userPitch = Mathf.Clamp(_userPitch + deltaPitch, -40f, 40f);
        }

        public void ResetOrbit()
        {
            _userYaw = 0f;
            _userPitch = 0f;
        }

        private void Update()
        {
            if (!_stageInitialized)
            {
                return;
            }

            // Subtle turntable sway so finger depth & curls are easy to read
            float swayYaw = _autoSway ? Mathf.Sin(Time.unscaledTime * 0.75f) * 10f : 0f;
            float swayPitch = _autoSway ? Mathf.Sin(Time.unscaledTime * 0.55f) * 3.5f : 0f;
            _turntable.localRotation = Quaternion.Euler(_userPitch + swayPitch, _userYaw + swayYaw, 0f);

            // Subtle flat halo ring breathing below the hand
            float ringPulse = 1f + Mathf.Sin(Time.unscaledTime * 2.0f) * 0.035f;
            _glowRing.localScale = new Vector3(2.25f * ringPulse, 0.018f, 2.25f * ringPulse);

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

            // Smooth exponential damping for silky-smooth motion
            float lerpFactor = 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime);
            for (int i = 0; i < 21; i++)
            {
                _smoothedPositions[i] = Vector3.Lerp(_smoothedPositions[i], _targetPositions[i], lerpFactor);
            }

            ApplyJointTransforms();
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
                    ClearTrails();
                }
                LoopProgress = 1f;
                SampleInterpolatedFrame(count - 1);
                return;
            }

            _playbackTime += dt;
            float norm = Mathf.Clamp01(_playbackTime / duration);
            LoopProgress = norm;

            float frameCursor = norm * (count - 1);
            SampleInterpolatedFrame(frameCursor);

            if (_playbackTime >= duration)
            {
                _pauseTimer = _loopPauseSeconds;
            }
        }

        private void SampleInterpolatedFrame(float frameCursor)
        {
            int count = _activeFrames.Count;
            int idxA = Mathf.Clamp(Mathf.FloorToInt(frameCursor), 0, count - 1);
            int idxB = Mathf.Clamp(idxA + 1, 0, count - 1);
            float t = Mathf.SmoothStep(0f, 1f, frameCursor - idxA);

            var lmsA = _activeFrames[idxA].hand0Landmarks;
            var lmsB = _activeFrames[idxB].hand0Landmarks;
            if (lmsA == null || lmsA.Length < 21 || lmsB == null || lmsB.Length < 21)
            {
                return;
            }

            float signX = _mirrorHorizontally ? -1f : 1f;
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            float minX = float.MaxValue;
            float maxX = float.MinValue;

            for (int i = 0; i < 21; i++)
            {
                Vector3 raw = Vector3.Lerp(lmsA[i], lmsB[i], t);
                // MediaPipe vision space has +Y down; flip Y so +Y is up in Unity
                Vector3 p = new Vector3(raw.x * signX, -raw.y, -raw.z * 0.72f);
                _targetPositions[i] = p;
                if (p.y < minY) minY = p.y;
                if (p.y > maxY) maxY = p.y;
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
            }

            // Center and normalize framing so every sign fills ~68% of the card cleanly above the floor ring
            float cx = (minX + maxX) * 0.5f;
            float cy = (minY + maxY) * 0.5f;
            float span = Mathf.Max(1.6f, Mathf.Max(maxY - minY, maxX - minX));
            float uniformScale = 2.05f / span;
            float bob = Mathf.Sin(Time.unscaledTime * 1.6f) * 0.03f;

            for (int i = 0; i < 21; i++)
            {
                Vector3 p = _targetPositions[i];
                _targetPositions[i] = new Vector3(
                    (p.x - cx) * uniformScale,
                    (p.y - cy) * uniformScale + 0.14f + bob,
                    p.z * uniformScale);
            }
        }

        private void SnapToFrame(int idx)
        {
            SampleInterpolatedFrame(idx);
            System.Array.Copy(_targetPositions, _smoothedPositions, 21);
        }

        private void ApplyFallbackPose(float time)
        {
            float signX = _mirrorHorizontally ? -1f : 1f;
            float wave = Mathf.Sin(time * 3.2f) * 0.18f;
            float curl = 0.07f + 0.05f * Mathf.Sin(time * 2.0f);

            Vector3 wrist = new Vector3(wave * 0.2f, -0.78f, 0f);
            _targetPositions[0] = wrist;

            _targetPositions[1] = wrist + new Vector3(0.42f * signX, 0.26f, -0.04f);
            _targetPositions[2] = wrist + new Vector3(0.68f * signX, 0.52f, -0.06f);
            _targetPositions[3] = wrist + new Vector3(0.88f * signX, 0.78f, -0.08f);
            _targetPositions[4] = wrist + new Vector3(1.02f * signX, 1.02f, -0.10f);

            float[] baseX = { 0.34f, 0.07f, -0.19f, -0.44f };
            float[] heights = { 0.86f, 0.96f, 0.88f, 0.68f };
            for (int f = 0; f < 4; f++)
            {
                int start = 5 + f * 4;
                float bx = (baseX[f] + wave * 0.25f) * signX;
                Vector3 mcp = wrist + new Vector3(bx, 0.86f, 0f);
                _targetPositions[start] = mcp;
                _targetPositions[start + 1] = mcp + new Vector3(0f, heights[f] * 0.38f, -curl);
                _targetPositions[start + 2] = mcp + new Vector3(0f, heights[f] * 0.70f, -curl * 2f);
                _targetPositions[start + 3] = mcp + new Vector3(0f, heights[f], -curl * 2.6f);
            }
        }

        private void ApplyJointTransforms()
        {
            for (int i = 0; i < 21; i++)
            {
                _joints[i].localPosition = _smoothedPositions[i];
            }

            for (int i = 0; i < BoneConnections.Length; i++)
            {
                var (a, b, group) = BoneConnections[i];
                Vector3 pA = _smoothedPositions[a];
                Vector3 pB = _smoothedPositions[b];
                Vector3 delta = pB - pA;
                float len = delta.magnitude;

                Transform bone = _bones[i];
                bone.localPosition = (pA + pB) * 0.5f;
                if (len > 0.0001f)
                {
                    bone.localRotation = Quaternion.FromToRotation(Vector3.up, delta.normalized);
                }

                float radius = group == 0 ? 0.088f : 0.112f;
                bone.localScale = new Vector3(radius, Mathf.Max(0.01f, len * 0.5f), radius);
            }

            // Soft anatomical palm cushion seated neatly between wrist and knuckles
            Vector3 w = _smoothedPositions[0];
            Vector3 idxMcp = _smoothedPositions[5];
            Vector3 midMcp = _smoothedPositions[9];
            Vector3 pnkMcp = _smoothedPositions[17];

            Vector3 palmCenter = (w + idxMcp + midMcp + pnkMcp) * 0.25f;
            Vector3 upDir = midMcp - w;
            float palmLen = upDir.magnitude;
            float palmWidth = Vector3.Distance(idxMcp, pnkMcp);

            if (palmLen > 0.01f)
            {
                Vector3 upNorm = upDir / palmLen;
                _palmPad.localPosition = palmCenter;
                _palmPad.localRotation = Quaternion.FromToRotation(Vector3.up, upNorm);
                _palmPad.localScale = new Vector3(
                    Mathf.Clamp(palmWidth * 0.92f, 0.36f, 0.85f),
                    Mathf.Clamp(palmLen * 0.78f, 0.42f, 0.92f),
                    0.18f);

                _wristCuff.localPosition = w - upNorm * 0.16f;
                _wristCuff.localRotation = Quaternion.FromToRotation(Vector3.up, upNorm);
                _wristCuff.localScale = new Vector3(
                    Mathf.Clamp(palmWidth * 0.62f, 0.30f, 0.56f),
                    0.12f,
                    0.22f);
            }
        }

        private void ClearTrails()
        {
            if (_indexTrail != null) _indexTrail.Clear();
            if (_thumbTrail != null) _thumbTrail.Clear();
        }

        private void EnsureStage()
        {
            if (_stageInitialized)
            {
                return;
            }

            OutputTexture = new RenderTexture(_textureSize, _textureSize, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4,
                name = "Hand3DDemo_RT"
            };
            OutputTexture.Create();

            _stageRoot = new GameObject("Hand3DDemoStage");
            _stageRoot.transform.position = _stageOrigin;

            // Dedicated studio camera framed generously around the hand
            var camObj = new GameObject("Hand3DCamera");
            camObj.transform.SetParent(_stageRoot.transform, false);
            camObj.transform.localPosition = new Vector3(0f, 0.10f, -4.85f);
            camObj.transform.LookAt(_stageOrigin + new Vector3(0f, 0.02f, 0f));

            _stageCamera = camObj.AddComponent<Camera>();
            _stageCamera.targetTexture = OutputTexture;
            _stageCamera.clearFlags = CameraClearFlags.SolidColor;
            _stageCamera.backgroundColor = _stageBackground;
            _stageCamera.fieldOfView = 36f;
            _stageCamera.nearClipPlane = 0.1f;
            _stageCamera.farClipPlane = 30f;
            _stageCamera.allowHDR = false;

            // 3-point soft studio lighting
            CreateLight("KeyLight", Quaternion.Euler(32f, -32f, 0f), new Color(1f, 0.98f, 0.94f), 1.35f);
            CreateLight("RimLight", Quaternion.Euler(18f, 148f, 0f), new Color(0.42f, 0.86f, 1f), 0.95f);
            CreateLight("FillLight", Quaternion.Euler(-22f, 35f, 0f), new Color(0.68f, 0.82f, 0.94f), 0.55f);

            // Thin minimal glowing floor halo well BELOW the hand (never intersects fingers)
            var ringObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ringObj.name = "PedestalRing";
            DestroyCollider(ringObj);
            ringObj.transform.SetParent(_stageRoot.transform, false);
            ringObj.transform.localPosition = new Vector3(0f, -1.62f, 0f);
            ringObj.transform.localScale = new Vector3(2.25f, 0.018f, 2.25f);
            SetMaterial(ringObj, new Color(0.11f, 0.28f, 0.38f), new Color(0.08f, 0.32f, 0.45f), 0.7f);
            _glowRing = ringObj.transform;

            var innerDisk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            innerDisk.name = "PedestalCore";
            DestroyCollider(innerDisk);
            innerDisk.transform.SetParent(_stageRoot.transform, false);
            innerDisk.transform.localPosition = new Vector3(0f, -1.60f, 0f);
            innerDisk.transform.localScale = new Vector3(1.88f, 0.015f, 1.88f);
            SetMaterial(innerDisk, new Color(0.06f, 0.12f, 0.16f), new Color(0.02f, 0.06f, 0.09f), 0.55f);

            // Turntable + Hand pivot
            var turntableObj = new GameObject("HandTurntable");
            turntableObj.transform.SetParent(_stageRoot.transform, false);
            _turntable = turntableObj.transform;

            var handObj = new GameObject("ArticulatedHand3D");
            handObj.transform.SetParent(_turntable, false);
            _handPivot = handObj.transform;

            // Smooth anatomical palm pad & compact wrist cuff
            var palmObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            palmObj.name = "PalmPad";
            DestroyCollider(palmObj);
            palmObj.transform.SetParent(_handPivot, false);
            SetMaterial(palmObj, FingerColors[0], FingerColors[0] * 0.15f, 0.65f);
            _palmPad = palmObj.transform;

            var cuffObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cuffObj.name = "WristCuff";
            DestroyCollider(cuffObj);
            cuffObj.transform.SetParent(_handPivot, false);
            SetMaterial(cuffObj, new Color(0.15f, 0.25f, 0.32f), new Color(0.06f, 0.20f, 0.28f), 0.7f);
            _wristCuff = cuffObj.transform;

            // 21 Joint spheres (larger glowing fingertips so finger placement pops immediately)
            _joints = new Transform[21];
            for (int i = 0; i < 21; i++)
            {
                var joint = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                joint.name = $"Joint_{i}";
                DestroyCollider(joint);
                joint.transform.SetParent(_handPivot, false);

                bool isTip = i == 4 || i == 8 || i == 12 || i == 16 || i == 20;
                float size = i == 0 ? 0.24f : (isTip ? 0.21f : 0.155f);
                joint.transform.localScale = Vector3.one * size;

                Color c = GetJointColor(i);
                Color emission = isTip ? c * 0.55f : c * 0.16f;
                SetMaterial(joint, c, emission, 0.75f);

                _joints[i] = joint.transform;
            }

            // Crisp motion trails on index and thumb fingertips
            _indexTrail = AddTrail(_joints[8].gameObject, FingerColors[2], 0.085f, 0.55f);
            _thumbTrail = AddTrail(_joints[4].gameObject, FingerColors[1], 0.065f, 0.45f);

            // 24 Smooth rounded bone segments
            _bones = new Transform[BoneConnections.Length];
            for (int i = 0; i < BoneConnections.Length; i++)
            {
                var (_, _, group) = BoneConnections[i];
                var bone = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                bone.name = $"Bone_{i}";
                DestroyCollider(bone);
                bone.transform.SetParent(_handPivot, false);
                Color c = FingerColors[group];
                SetMaterial(bone, Color.Lerp(c, Color.white, 0.22f), c * 0.14f, 0.68f);
                _bones[i] = bone.transform;
            }

            _stageInitialized = true;
            PlaySign("hello");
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
            var mat = new Material(shader);
            mat.color = color;
            _createdMaterials.Add(mat);
            trail.material = mat;

            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(color, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0f, 1f) }
            );
            trail.colorGradient = gradient;
            return trail;
        }

        private void SetMaterial(GameObject obj, Color albedo, Color emission, float smoothness)
        {
            var shader = Shader.Find("Standard");
            var mat = new Material(shader);
            mat.color = albedo;
            if (mat.HasProperty("_Glossiness"))
            {
                mat.SetFloat("_Glossiness", smoothness);
            }
            if (mat.HasProperty("_Metallic"))
            {
                mat.SetFloat("_Metallic", 0.12f);
            }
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

        private static Color GetJointColor(int index)
        {
            if (index == 0) return WristColor;
            if (index <= 4) return FingerColors[1];
            if (index <= 8) return FingerColors[2];
            if (index <= 12) return FingerColors[3];
            if (index <= 16) return FingerColors[4];
            return FingerColors[5];
        }

        private static void DestroyCollider(GameObject obj)
        {
            var col = obj.GetComponent<Collider>();
            if (col != null)
            {
                Destroy(col);
            }
        }
    }
}
