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
    /// </summary>
    public class HandTrackerService : MonoBehaviour
    {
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

        private WebCamTexture _webCamTexture;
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

        /// <summary>
        /// True when webcam capture/tracking is paused (e.g., on menus or MCQ cards).
        /// </summary>
        public bool IsCameraPaused => _isCameraPaused;

        /// <summary>
        /// Pauses webcam frame processing to save CPU/battery on non-camera screens.
        /// </summary>
        public void PauseCamera()
        {
            _isCameraPaused = true;
            if (_webCamTexture != null && _webCamTexture.isPlaying)
            {
                _webCamTexture.Pause();
            }
            lock (_resultLock)
            {
                _pendingHandCount = 0;
                _hasNewResult = false;
            }
            DetectedHandCount = 0;
        }

        /// <summary>
        /// Resumes webcam frame processing when returning to a camera signing screen.
        /// </summary>
        public void ResumeCamera()
        {
            _isCameraPaused = false;
            if (_webCamTexture != null && !_webCamTexture.isPlaying)
            {
                _webCamTexture.Play();
            }
        }

        private void Start()
        {
            _trackingCoroutine = StartCoroutine(RunTrackingLoop());
        }

        private void Update()
        {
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
            if (_trackingCoroutine != null)
            {
                StopCoroutine(_trackingCoroutine);
                _trackingCoroutine = null;
            }

            if (_webCamTexture != null)
            {
                if (_webCamTexture.isPlaying)
                {
                    _webCamTexture.Stop();
                }
                Destroy(_webCamTexture);
                _webCamTexture = null;
            }

            _textureFramePool?.Dispose();
            _textureFramePool = null;

            _handLandmarker?.Close();
            _handLandmarker = null;
        }

        private IEnumerator RunTrackingLoop()
        {
            if (WebCamTexture.devices.Length == 0)
            {
                Debug.LogError("[HandTrackerService] No webcam devices found.");
                yield break;
            }

            string deviceName = WebCamTexture.devices[0].name;
            _webCamTexture = new WebCamTexture(deviceName, _requestedWidth, _requestedHeight, _requestedFps);
            _webCamTexture.Play();

            // Wait until the webcam starts producing valid dimensions
            while (_webCamTexture.width <= 16 || _webCamTexture.height <= 16)
            {
                yield return null;
            }

            ConfigureWebcamRawImage();

            Mediapipe.Unity.Sample.AssetLoader.Provide(new Mediapipe.Unity.StreamingAssetsResourceManager());
            yield return Mediapipe.Unity.Sample.AssetLoader.PrepareAssetAsync(_modelAssetPath);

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

            _handLandmarker = HandLandmarker.CreateFromOptions(options, GpuManager.GpuResources);
            _textureFramePool = new Mediapipe.Unity.Experimental.TextureFramePool(
                _webCamTexture.width,
                _webCamTexture.height,
                TextureFormat.RGBA32,
                10
            );

            _stopwatch.Start();
            var imageProcessingOptions = new ImageProcessingOptions(rotationDegrees: 0);

            while (true)
            {
                if (_isCameraPaused || !_webCamTexture.didUpdateThisFrame)
                {
                    yield return null;
                    continue;
                }

                if (!_textureFramePool.TryGetTextureFrame(out var textureFrame))
                {
                    yield return new WaitForEndOfFrame();
                    continue;
                }

                // Flip horizontally to match the mirrored RawImage, and vertically because Unity textures are bottom-up
                AsyncGPUReadbackRequest req = textureFrame.ReadTextureAsync(_webCamTexture, flipHorizontally: true, flipVertically: true);
                yield return new WaitUntil(() => req.done);

                if (req.hasError)
                {
                    textureFrame.Release();
                    Debug.LogWarning("[HandTrackerService] AsyncGPUReadback failed for webcam frame.");
                    continue;
                }

                Mediapipe.Image image = textureFrame.BuildCPUImage();
                textureFrame.Release();

                _handLandmarker.DetectAsync(image, _stopwatch.ElapsedMilliseconds, imageProcessingOptions);
            }
        }

        private void ConfigureWebcamRawImage()
        {
            if (_webcamRawImage == null)
            {
                Debug.LogWarning("[HandTrackerService] _webcamRawImage is not assigned.");
                return;
            }

            _webcamRawImage.texture = _webCamTexture;
            // Mirror horizontally in 2D UI space
            _webcamRawImage.uvRect = new Rect(1f, 0f, -1f, 1f);

            if (_aspectRatioFitter != null)
            {
                _aspectRatioFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                _aspectRatioFitter.aspectRatio = (float)_webCamTexture.width / _webCamTexture.height;
            }
        }

        private void OnHandLandmarkResult(HandLandmarkerResult result, Mediapipe.Image image, long timestamp)
        {
            lock (_resultLock)
            {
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
