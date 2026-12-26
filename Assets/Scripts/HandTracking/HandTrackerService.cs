using System;
using System.Collections;
using System.Diagnostics;
using Mediapipe.Tasks.Core;
using Mediapipe.Tasks.Vision.Core;
using Mediapipe.Tasks.Vision.HandLandmarker;
using Mediapipe.Unity;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace SignLanguageLearner.HandTracking
{
    /// <summary>
    /// Captures the webcam onto a 2D UI RawImage (mirrored horizontally, aspect-ratio matched)
    /// and runs MediaPipe HandLandmarker in LIVE_STREAM mode, exposing detection state and 21 normalized landmarks.
    /// Uses a shared persistent WebCamTexture so OS camera hardware stays alive cleanly across scene loads.
    /// </summary>
    public class HandTrackerService : MonoBehaviour
    {
        // Shared across scene transitions so Windows/Android doesn't lock the webcam when reloading levels
        private static WebCamTexture _sharedWebCamTexture;
        private static bool _quitHookRegistered;

        [Header("UI References")]
        [SerializeField] private RawImage _webcamRawImage;
        [SerializeField] private AspectRatioFitter _aspectRatioFitter;

        [Header("Webcam Settings")]
        [SerializeField] private int _requestedWidth = 1280;
        [SerializeField] private int _requestedHeight = 720;
        [SerializeField] private int _requestedFps = 30;

        [Header("MediaPipe Settings")]
        [SerializeField] private string _modelAssetPath = "hand_landmarker.bytes";
        [SerializeField, Range(1, 2)] private int _numHands = 2;
        [SerializeField, Range(0f, 1f)] private float _minHandDetectionConfidence = 0.5f;
        [SerializeField, Range(0f, 1f)] private float _minHandPresenceConfidence = 0.5f;
        [SerializeField, Range(0f, 1f)] private float _minTrackingConfidence = 0.5f;

        /// <summary>
        /// True when at least one hand is currently detected by MediaPipe.
        /// </summary>
        public bool IsHandDetected => DetectedHandCount > 0;

        /// <summary>
        /// Number of hands currently detected (0, 1, or 2).
        /// </summary>
        public int DetectedHandCount { get; private set; }

        /// <summary>
        /// 21 normalized hand landmarks for the primary (first) detected hand in MediaPipe vision coordinates:
        /// x in [0, 1] left-to-right, y in [0, 1] top-to-bottom, z relative depth.
        /// </summary>
        public Vector3[] NormalizedLandmarks { get; private set; } = new Vector3[21];

        /// <summary>
        /// 21 normalized hand landmarks per detected hand (index 0 and 1).
        /// </summary>
        public Vector3[][] AllNormalizedLandmarks { get; private set; } =
        {
            new Vector3[21],
            new Vector3[21]
        };

        private HandLandmarker _handLandmarker;
        private Mediapipe.Unity.Experimental.TextureFramePool _textureFramePool;
        private readonly Stopwatch _stopwatch = new Stopwatch();
        private Coroutine _trackingCoroutine;

        private readonly object _resultLock = new object();
        private int _pendingHandCount;
        private readonly Vector3[][] _pendingLandmarks =
        {
            new Vector3[21],
            new Vector3[21]
        };
        private bool _hasNewResult;
        private bool _isCameraPaused;
        private volatile bool _isDisposed;
        private bool _rawImageConfigured;

        /// <summary>
        /// True when webcam capture/tracking is paused (e.g., on menus or MCQ cards).
        /// </summary>
        public bool IsCameraPaused => _isCameraPaused;
        public WebCamTexture CameraTexture => _sharedWebCamTexture;
        public string CameraStatus { get; private set; } = "Starting camera…";

        public void RetryCamera()
        {
            if (_trackingCoroutine != null) StopCoroutine(_trackingCoroutine);
            _textureFramePool?.Dispose();
            _textureFramePool = null;
            try { _handLandmarker?.Close(); }
            catch (Exception ex) { Debug.LogWarning($"[HandTrackerService] {ex.Message}"); }
            _handLandmarker = null;
            DetectedHandCount = 0;
            lock (_resultLock) { _hasNewResult = false; _pendingHandCount = 0; }
            ReleaseSharedWebcam();
            _isCameraPaused = false;
            CameraStatus = "Starting camera…";
            _trackingCoroutine = StartCoroutine(RunTrackingLoop());
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            ReleaseSharedWebcam();
            _quitHookRegistered = false;
        }

        /// <summary>
        /// Re-binds the webcam output to a specific UI RawImage and AspectRatioFitter (useful after scene loads).
        /// </summary>
        public void BindDisplay(RawImage rawImage, AspectRatioFitter aspectRatioFitter)
        {
            _webcamRawImage = rawImage;
            _aspectRatioFitter = aspectRatioFitter;
            _rawImageConfigured = false;
            ConfigureWebcamRawImage();
        }

        /// <summary>
        /// Pauses MediaPipe frame processing on non-camera exercises without tearing down the OS webcam handle.
        /// </summary>
        public void PauseCamera()
        {
            _isCameraPaused = true;
            lock (_resultLock)
            {
                _pendingHandCount = 0;
                _hasNewResult = false;
            }
            DetectedHandCount = 0;
        }

        /// <summary>
        /// Resumes webcam frame processing and ensures the RawImage texture is freshly attached.
        /// </summary>
        public void ResumeCamera()
        {
            _isCameraPaused = false;
            if (_sharedWebCamTexture != null && !_sharedWebCamTexture.isPlaying)
            {
                _sharedWebCamTexture.Play();
            }
            ConfigureWebcamRawImage();
        }

        private void Awake()
        {
            _isDisposed = false;
            if (!_quitHookRegistered)
            {
                _quitHookRegistered = true;
                Application.quitting += ReleaseSharedWebcam;
            }
        }

        private void Start()
        {
            _trackingCoroutine = StartCoroutine(RunTrackingLoop());
        }

        private void Update()
        {
            // Safety net: keep the active RawImage bound if it was reassigned or lost during a scene change
            if (!_isCameraPaused && _sharedWebCamTexture != null && _sharedWebCamTexture.width > 16)
            {
                if (_webcamRawImage != null && _webcamRawImage.texture != _sharedWebCamTexture)
                {
                    ConfigureWebcamRawImage();
                }
            }

            lock (_resultLock)
            {
                if (_hasNewResult)
                {
                    DetectedHandCount = _pendingHandCount;
                    for (int h = 0; h < _pendingHandCount; h++)
                    {
                        Array.Copy(_pendingLandmarks[h], AllNormalizedLandmarks[h], 21);
                    }

                    if (_pendingHandCount > 0)
                    {
                        Array.Copy(_pendingLandmarks[0], NormalizedLandmarks, 21);
                    }
                    _hasNewResult = false;
                }
            }
        }

        private void OnDestroy()
        {
            _isDisposed = true;

            if (_trackingCoroutine != null)
            {
                StopCoroutine(_trackingCoroutine);
                _trackingCoroutine = null;
            }

            // Do NOT destroy _sharedWebCamTexture here so the next level scene gets instant webcam access
            if (_webcamRawImage != null && _webcamRawImage.texture == _sharedWebCamTexture)
            {
                _webcamRawImage.texture = null;
            }

            _textureFramePool?.Dispose();
            _textureFramePool = null;

            try
            {
                _handLandmarker?.Close();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[HandTrackerService] Safe close warning: {ex.Message}");
            }
            _handLandmarker = null;
        }

        private static void ReleaseSharedWebcam()
        {
            if (_sharedWebCamTexture != null)
            {
                try
                {
                    if (_sharedWebCamTexture.isPlaying)
                    {
                        _sharedWebCamTexture.Stop();
                    }
                    Destroy(_sharedWebCamTexture);
                }
                catch
                {
                    // Ignore teardown errors during shutdown
                }
                _sharedWebCamTexture = null;
            }
        }

        private bool EnsureSharedWebcamStarted()
        {
            if (_sharedWebCamTexture != null)
            {
                if (!_sharedWebCamTexture.isPlaying)
                {
                    _sharedWebCamTexture.Play();
                }
                return true;
            }

            if (WebCamTexture.devices.Length == 0)
            {
                CameraStatus = "No webcam found. Connect one and retry.";
                Debug.LogError("[HandTrackerService] No webcam devices found.");
                return false;
            }

            string deviceName = WebCamTexture.devices[0].name;
            _sharedWebCamTexture = new WebCamTexture(deviceName, _requestedWidth, _requestedHeight, _requestedFps);
            _sharedWebCamTexture.Play();
            return true;
        }

        private IEnumerator RunTrackingLoop()
        {
            if (!EnsureSharedWebcamStarted())
            {
                yield break;
            }

            // Wait until the webcam produces valid dimensions (instant when reused across scenes).
            float waitStart = Time.unscaledTime;
            int retries = 0;
            while (_sharedWebCamTexture != null && (_sharedWebCamTexture.width <= 16 || _sharedWebCamTexture.height <= 16))
            {
                if (_isDisposed) yield break;
                if (Time.unscaledTime - waitStart > 6f)
                {
                    // Retry once if the OS camera stalled during init
                    if (retries++ > 0)
                    {
                        CameraStatus = "Camera did not start. Check permissions and retry.";
                        ReleaseSharedWebcam();
                        yield break;
                    }
                    Debug.LogWarning("[HandTrackerService] Webcam stalled initializing; retrying once...");
                    ReleaseSharedWebcam();
                    if (!EnsureSharedWebcamStarted()) yield break;
                    waitStart = Time.unscaledTime;
                }
                yield return null;
            }

            if (_isDisposed || _sharedWebCamTexture == null) yield break;

            ConfigureWebcamRawImage();
            CameraStatus = "Loading hand tracking…";

            Mediapipe.Unity.Sample.AssetLoader.Provide(new Mediapipe.Unity.StreamingAssetsResourceManager());
            yield return Mediapipe.Unity.Sample.AssetLoader.PrepareAssetAsync(_modelAssetPath);

            if (_isDisposed) yield break;

            var baseOptions = new BaseOptions(
                BaseOptions.Delegate.CPU,
                modelAssetPath: _modelAssetPath
            );

            var options = new HandLandmarkerOptions(
                baseOptions,
                runningMode: Mediapipe.Tasks.Vision.Core.RunningMode.LIVE_STREAM,
                numHands: _numHands,
                minHandDetectionConfidence: _minHandDetectionConfidence,
                minHandPresenceConfidence: _minHandPresenceConfidence,
                minTrackingConfidence: _minTrackingConfidence,
                resultCallback: OnHandLandmarkResult
            );

            try
            {
                _handLandmarker = HandLandmarker.CreateFromOptions(options, GpuManager.GpuResources);
            }
            catch (Exception ex)
            {
                CameraStatus = "Hand tracking failed to start. Check Console and retry.";
                Debug.LogError($"[HandTrackerService] Hand tracker initialization failed: {ex}");
            }
            if (_handLandmarker == null) yield break;
            CameraStatus = "Camera and hand tracking ready";
            _textureFramePool = new Mediapipe.Unity.Experimental.TextureFramePool(
                _sharedWebCamTexture.width,
                _sharedWebCamTexture.height,
                TextureFormat.RGBA32,
                10
            );

            _stopwatch.Restart();
            var imageProcessingOptions = new ImageProcessingOptions(rotationDegrees: 0);

            while (!_isDisposed && _sharedWebCamTexture != null)
            {
                if (_isCameraPaused)
                {
                    yield return null;
                    continue;
                }

                if (!_sharedWebCamTexture.isPlaying)
                {
                    _sharedWebCamTexture.Play();
                }

                if (!_sharedWebCamTexture.didUpdateThisFrame)
                {
                    yield return null;
                    continue;
                }

                if (!_textureFramePool.TryGetTextureFrame(out var textureFrame))
                {
                    yield return new WaitForEndOfFrame();
                    continue;
                }

                // Flip horizontally to match mirrored RawImage, and vertically because Unity textures are bottom-up
                AsyncGPUReadbackRequest req = textureFrame.ReadTextureAsync(_sharedWebCamTexture, flipHorizontally: true, flipVertically: true);
                yield return new WaitUntil(() => req.done || _isDisposed);

                if (_isDisposed)
                {
                    textureFrame.Release();
                    yield break;
                }

                if (req.hasError)
                {
                    textureFrame.Release();
                    Debug.LogWarning("[HandTrackerService] AsyncGPUReadback failed for webcam frame.");
                    continue;
                }

                Mediapipe.Image image = textureFrame.BuildCPUImage();
                textureFrame.Release();

                if (_handLandmarker != null && !_isDisposed)
                {
                    _handLandmarker.DetectAsync(image, _stopwatch.ElapsedMilliseconds, imageProcessingOptions);
                }
            }
        }

        private void ConfigureWebcamRawImage()
        {
            if (_webcamRawImage == null || _sharedWebCamTexture == null || _sharedWebCamTexture.width <= 16)
            {
                return;
            }

            _webcamRawImage.texture = _sharedWebCamTexture;
            // Mirror horizontally in 2D UI space
            _webcamRawImage.uvRect = new Rect(1f, 0f, -1f, 1f);
            _webcamRawImage.color = Color.white;

            if (_aspectRatioFitter != null)
            {
                _aspectRatioFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                _aspectRatioFitter.aspectRatio = (float)_sharedWebCamTexture.width / _sharedWebCamTexture.height;
            }

            _rawImageConfigured = true;
        }

        private void OnHandLandmarkResult(HandLandmarkerResult result, Mediapipe.Image image, long timestamp)
        {
            if (_isDisposed) return;

            lock (_resultLock)
            {
                if (_isDisposed) return;

                if (result.handLandmarks != null && result.handLandmarks.Count > 0)
                {
                    int handCount = Mathf.Min(2, result.handLandmarks.Count);
                    _pendingHandCount = handCount;
                    for (int h = 0; h < handCount; h++)
                    {
                        var landmarks = result.handLandmarks[h].landmarks;
                        int count = Mathf.Min(21, landmarks.Count);
                        for (int i = 0; i < count; i++)
                        {
                            _pendingLandmarks[h][i] = new Vector3(landmarks[i].x, landmarks[i].y, landmarks[i].z);
                        }
                    }
                }
                else
                {
                    _pendingHandCount = 0;
                }

                _hasNewResult = true;
            }
        }
    }
}
