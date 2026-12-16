using UnityEngine;
using UnityEngine.UI;

namespace SignLanguageLearner.HandTracking
{
    /// <summary>
    /// Renders up to 2 hands (21 2D UI dots and connecting bone lines each) over the webcam RawImage
    /// by converting MediaPipe's top-left normalized coordinates to bottom-left 2D UI space.
    /// </summary>
    public class HandSkeletonOverlay2D : MonoBehaviour
    {
        private const int MaxHands = 2;

        [Header("References")]
        [SerializeField] private HandTrackerService _handTrackerService;
        [SerializeField] private RectTransform _overlayContainer;

        [Header("Visual Settings")]
        [SerializeField] private float _dotSize = 14f;
        [SerializeField] private float _lineThickness = 4f;
        [SerializeField] private Color _primaryDotColor = new Color(0.2f, 0.9f, 0.4f, 1f);
        [SerializeField] private Color _secondaryDotColor = new Color(0.2f, 0.7f, 1f, 1f);
        [SerializeField] private Color _lineColor = new Color(1f, 1f, 1f, 0.85f);

        // Standard MediaPipe 21-landmark hand bone connections
        private static readonly (int a, int b)[] HandConnections =
        {
            // Thumb
            (0, 1), (1, 2), (2, 3), (3, 4),
            // Index
            (0, 5), (5, 6), (6, 7), (7, 8),
            // Middle
            (0, 9), (9, 10), (10, 11), (11, 12),
            // Ring
            (0, 13), (13, 14), (14, 15), (15, 16),
            // Pinky
            (0, 17), (17, 18), (18, 19), (19, 20),
            // Palm
            (5, 9), (9, 13), (13, 17)
        };

        private RectTransform[][] _dots;
        private RectTransform[][] _lines;
        private readonly Vector2[] _uiPoints = new Vector2[21];

        private void Awake()
        {
            if (_overlayContainer == null)
            {
                _overlayContainer = GetComponent<RectTransform>();
            }

            if (_overlayContainer != null && _overlayContainer.parent != null)
            {
                _overlayContainer.anchorMin = Vector2.zero;
                _overlayContainer.anchorMax = Vector2.one;
                _overlayContainer.offsetMin = Vector2.zero;
                _overlayContainer.offsetMax = Vector2.zero;
            }

            CreateOverlayElements();
            for (int h = 0; h < MaxHands; h++)
            {
                SetHandVisible(h, false);
            }
        }

        private void Update()
        {
            if (_handTrackerService == null || _overlayContainer == null)
            {
                return;
            }

            int detectedCount = _handTrackerService.DetectedHandCount;
            Rect rect = _overlayContainer.rect;

            for (int h = 0; h < MaxHands; h++)
            {
                if (h >= detectedCount)
                {
                    SetHandVisible(h, false);
                    continue;
                }

                SetHandVisible(h, true);
                Vector3[] landmarks = _handTrackerService.AllNormalizedLandmarks[h];

                // Convert top-left vision coordinates (x: 0..1, y: 0..1 top-to-bottom)
                // to bottom-left 2D UI local space
                for (int i = 0; i < 21; i++)
                {
                    float uiX = rect.xMin + landmarks[i].x * rect.width;
                    float uiY = rect.yMin + (1f - landmarks[i].y) * rect.height;
                    _uiPoints[i] = new Vector2(uiX, uiY);

                    _dots[h][i].anchoredPosition = _uiPoints[i];
                }

                for (int i = 0; i < HandConnections.Length; i++)
                {
                    var (a, b) = HandConnections[i];
                    PositionLine(_lines[h][i], _uiPoints[a], _uiPoints[b]);
                }
            }
        }

        private void CreateOverlayElements()
        {
            _lines = new RectTransform[MaxHands][];
            _dots = new RectTransform[MaxHands][];

            for (int h = 0; h < MaxHands; h++)
            {
                _lines[h] = new RectTransform[HandConnections.Length];
                for (int i = 0; i < HandConnections.Length; i++)
                {
                    var lineObj = new GameObject($"Hand{h}_BoneLine_{i}", typeof(RectTransform), typeof(Image));
                    lineObj.transform.SetParent(_overlayContainer, false);

                    var img = lineObj.GetComponent<Image>();
                    img.color = _lineColor;
                    img.raycastTarget = false;

                    var rt = lineObj.GetComponent<RectTransform>();
                    rt.anchorMin = new Vector2(0.5f, 0.5f);
                    rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    _lines[h][i] = rt;
                }

                Color dotColor = h == 0 ? _primaryDotColor : _secondaryDotColor;
                _dots[h] = new RectTransform[21];
                for (int i = 0; i < 21; i++)
                {
                    var dotObj = new GameObject($"Hand{h}_LandmarkDot_{i}", typeof(RectTransform), typeof(Image));
                    dotObj.transform.SetParent(_overlayContainer, false);

                    var img = dotObj.GetComponent<Image>();
                    img.color = dotColor;
                    img.raycastTarget = false;

                    var rt = dotObj.GetComponent<RectTransform>();
                    rt.anchorMin = new Vector2(0.5f, 0.5f);
                    rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(_dotSize, _dotSize);
                    _dots[h][i] = rt;
                }
            }
        }

        private void PositionLine(RectTransform lineRect, Vector2 start, Vector2 end)
        {
            Vector2 delta = end - start;
            float distance = delta.magnitude;
            float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;

            lineRect.anchoredPosition = (start + end) * 0.5f;
            lineRect.sizeDelta = new Vector2(distance, _lineThickness);
            lineRect.localRotation = Quaternion.Euler(0f, 0f, angle);
        }

        private void SetHandVisible(int handIndex, bool visible)
        {
            if (_dots == null || _lines == null)
            {
                return;
            }

            for (int i = 0; i < _dots[handIndex].Length; i++)
            {
                if (_dots[handIndex][i].gameObject.activeSelf != visible)
                {
                    _dots[handIndex][i].gameObject.SetActive(visible);
                }
            }

            for (int i = 0; i < _lines[handIndex].Length; i++)
            {
                if (_lines[handIndex][i].gameObject.activeSelf != visible)
                {
                    _lines[handIndex][i].gameObject.SetActive(visible);
                }
            }
        }
    }
}
