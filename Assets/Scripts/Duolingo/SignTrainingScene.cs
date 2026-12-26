using System;
using System.Collections.Generic;
using SignLanguageLearner.Hand3D;
using SignLanguageLearner.HandTracking;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SignLanguageLearner.Duolingo
{
    /// <summary>Standalone recording studio. The scene owns its camera and recognition services.</summary>
    public class SignTrainingScene : MonoBehaviour
    {
        [SerializeField] private UnitCatalogAsset _catalog;
        [SerializeField, Range(2, 12)] private int _maxFrames = 5;
        private HandTrackerService _tracker;
        private KeyframeSignRecognizer _recognizer;
        private Hand3DDemoPlayer _player;
        private readonly List<SignKeyframe> _draft = new List<SignKeyframe>();
        private List<string> _words = new List<string>();
        private string _word = "hello", _input = "hello", _search = "";
        private string _status = "Choose a word and capture its first pose.";
        private Vector2 _scroll;
        private bool _testing;
        private bool _typing;
        private int _captureHands = 1;
        private bool _livePreview;
        private readonly List<SignKeyframe> _livePreviewFrames = new List<SignKeyframe>(1);
        private GUIStyle _title, _heading, _body, _small, _button, _field;
        private Texture2D _pixel;
        private Texture2D _skeletonTexture;
        private const int SkeletonWidth = 512, SkeletonHeight = 288;
        private readonly Color32[] _skeletonPixels = new Color32[SkeletonWidth * SkeletonHeight];
        private static readonly (int a, int b)[] Bones =
        {
            (0,1),(1,2),(2,3),(3,4),(0,5),(5,6),(6,7),(7,8),
            (0,9),(9,10),(10,11),(11,12),(0,13),(13,14),(14,15),(15,16),
            (0,17),(17,18),(18,19),(19,20),(5,9),(9,13),(13,17)
        };
        private static readonly Color Bg = new Color32(14, 23, 35, 255);
        private static readonly Color Panel = new Color32(26, 39, 55, 255);
        private static readonly Color Accent = new Color32(49, 204, 171, 255);
        private static readonly Color Muted = new Color32(163, 184, 203, 255);

        private void Awake()
        {
            // The preview camera renders to a RenderTexture. The studio also needs a
            // screen camera for Unity's Game view and the IMGUI interface.
            if (Camera.main == null)
            {
                var screen = new GameObject("Training Screen Camera");
                screen.tag = "MainCamera";
                var camera = screen.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Bg;
                camera.cullingMask = 0;
                camera.depth = -100;
            }
            _tracker = gameObject.AddComponent<HandTrackerService>();
            _recognizer = gameObject.AddComponent<KeyframeSignRecognizer>();
            _recognizer.BindTracker(_tracker);
            _player = gameObject.AddComponent<Hand3DDemoPlayer>();
            _player.SetKeyframeRecognizer(_recognizer);
            if (_catalog != null) _words = _catalog.GetAllUniqueWords();
            if (_words.Count == 0) _words.AddRange(new[] { "hello", "yes", "no", "please", "thanks" });
            SelectWord(_words[0]);
        }

        private void Update()
        {
            if (_livePreview)
            {
                if (_tracker.DetectedHandCount == _captureHands)
                {
                    var frame = SignKeyframeCapture.FromTracker(_tracker);
                    if (frame != null)
                    {
                        if (_captureHands == 2) OrderHands(frame, null);
                        _livePreviewFrames.Clear();
                        _livePreviewFrames.Add(frame);
                        _player.PlayKeyframes("Live", _livePreviewFrames);
                    }
                }
                else _player.HideHands();
            }
            if (_typing) return;
            if (Input.GetKeyDown(KeyCode.K)) Capture();
            if (Input.GetKeyDown(KeyCode.Return) && _draft.Count > 0) Save();
        }

        private void SelectWord(string word)
        {
            if (string.IsNullOrWhiteSpace(word)) return;
            _word = word.Trim().ToLowerInvariant();
            _input = _word;
            _draft.Clear();
            _testing = false;
            _livePreview = false;
            _recognizer.SetActiveLabels(new[] { _word });
            if (_recognizer.TryGetKeyframes(_word, out var saved))
            {
                _draft.AddRange(saved);
                _captureHands = saved.Exists(frame => frame != null && frame.handCount >= 2) ? 2 : 1;
                _player.PlayKeyframes(_word, _draft);
                _status = "Saved frames loaded. Clear to record again, or test the sign.";
            }
            else
            {
                _captureHands = 1;
                _player.PlayKeyframes(_word, _draft);
                _status = "Form the first pose and press K or Capture.";
            }
        }

        private void Capture()
        {
            if (_draft.Count >= _maxFrames) { _status = "Frame limit reached. Save or undo a frame."; return; }
            int detected = _tracker != null ? _tracker.DetectedHandCount : 0;
            if (detected != _captureHands)
            {
                _status = _captureHands == 2
                    ? "Show both hands clearly before capturing this frame."
                    : "Show one hand for a one-hand frame, or select 2 hands.";
                return;
            }
            var frame = SignKeyframeCapture.FromTracker(_tracker);
            if (frame == null) { _status = "No hand detected. Check the camera view."; return; }
            if (_captureHands == 2)
            {
                OrderHands(frame, _draft.Count > 0 ? _draft[_draft.Count - 1] : null);
            }
            _draft.Add(frame);
            _testing = false;
            _livePreview = false;
            _player.PlayKeyframes(_word, _draft);
            _status = $"Captured frame {_draft.Count} with {_captureHands} hand(s). Capture another pose or save.";
        }

        private static void OrderHands(SignKeyframe frame, SignKeyframe previous)
        {
            // MediaPipe may reorder detections. Preserve wrist continuity in recordings.
            bool swap = previous == null || previous.handCount != 2
                ? frame.wrist0.x > frame.wrist1.x
                : Vector3.Distance(previous.wrist0, frame.wrist1) + Vector3.Distance(previous.wrist1, frame.wrist0) <
                  Vector3.Distance(previous.wrist0, frame.wrist0) + Vector3.Distance(previous.wrist1, frame.wrist1);
            if (!swap) return;
            var landmarks = frame.hand0Landmarks;
            frame.hand0Landmarks = frame.hand1Landmarks;
            frame.hand1Landmarks = landmarks;
            var wrist = frame.wrist0;
            frame.wrist0 = frame.wrist1;
            frame.wrist1 = wrist;
        }

        private void SetPreviewLive(bool live)
        {
            _livePreview = live;
            if (!live) _player.PlayKeyframes(_word, _draft);
        }

        private void SetCaptureHands(int count)
        {
            if (_captureHands == count) return;
            if (_draft.Count > 0)
            {
                _status = "Clear the draft before changing the hand count.";
                return;
            }
            _captureHands = count;
            _testing = false;
            _livePreview = count == 2;
            _status = count == 2 ? "Show both hands in the camera, then capture." : "Show one hand, then capture.";
        }

        private void Save()
        {
            if (_draft.Count == 0) { _status = "Capture at least one frame first."; return; }
            if (_draft.Exists(frame => frame == null || frame.handCount != _captureHands ||
                (_captureHands == 2 && (frame.hand1Landmarks == null || frame.hand1Landmarks.Length < 21))))
            {
                _status = "Frames have different hand counts. Clear and record again.";
                return;
            }
            _recognizer.UpsertSignAndSave(_word, _draft);
            _recognizer.SetActiveLabels(new[] { _word });
            _testing = true;
            _status = "Saved. Perform the sign in order to test it.";
        }

        private void Undo()
        {
            _livePreview = false;
            if (_draft.Count > 0) _draft.RemoveAt(_draft.Count - 1);
            _testing = false;
            _player.PlayKeyframes(_word, _draft);
            _status = "Last frame removed.";
        }

        private void Clear()
        {
            _livePreview = _captureHands == 2;
            _draft.Clear();
            _testing = false;
            _player.PlayKeyframes(_word, _draft);
            _status = "Draft cleared. Saved data is unchanged.";
        }

        private void InitStyles()
        {
            if (_pixel != null) return;
            _pixel = new Texture2D(1, 1);
            _pixel.SetPixel(0, 0, Color.white);
            _pixel.Apply();
            _skeletonTexture = new Texture2D(SkeletonWidth, SkeletonHeight, TextureFormat.RGBA32, false);
            _skeletonTexture.filterMode = FilterMode.Bilinear;
            _skeletonTexture.wrapMode = TextureWrapMode.Clamp;
            _title = new GUIStyle(GUI.skin.label) { fontSize = 30, fontStyle = FontStyle.Bold };
            _heading = new GUIStyle(GUI.skin.label) { fontSize = 19, fontStyle = FontStyle.Bold };
            _body = new GUIStyle(GUI.skin.label) { fontSize = 16, wordWrap = true };
            _small = new GUIStyle(_body) { fontSize = 13 };
            _small.normal.textColor = Muted;
            _button = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold };
            _field = new GUIStyle(GUI.skin.textField) { fontSize = 16 };
        }

        private void Box(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _pixel);
            GUI.color = old;
        }

        private void DrawSkeleton(Rect image)
        {
            if (Event.current.type != EventType.Repaint) return;
            Array.Clear(_skeletonPixels, 0, _skeletonPixels.Length);
            var oldColor = GUI.color;
            for (int h = 0; h < _tracker.DetectedHandCount; h++)
            {
                var landmarks = _tracker.AllNormalizedLandmarks[h];
                Color32 color = h == 0 ? (Color32)Accent : new Color32(64, 184, 255, 255);
                foreach (var bone in Bones)
                {
                    // MediaPipe coordinates start at the top left; texture pixels
                    // start at the bottom left. Both use the mirrored camera input.
                    Vector2 a = new Vector2(landmarks[bone.a].x * (SkeletonWidth - 1),
                        (1f - landmarks[bone.a].y) * (SkeletonHeight - 1));
                    Vector2 b = new Vector2(landmarks[bone.b].x * (SkeletonWidth - 1),
                        (1f - landmarks[bone.b].y) * (SkeletonHeight - 1));
                    RasterizeBone(a, b, color, 2f);
                }
                foreach (var landmark in landmarks)
                {
                    Vector2 p = new Vector2(landmark.x * (SkeletonWidth - 1),
                        (1f - landmark.y) * (SkeletonHeight - 1));
                    RasterizeBone(p, p, color, 5f);
                }
            }
            _skeletonTexture.SetPixels32(_skeletonPixels);
            _skeletonTexture.Apply(false);
            GUI.color = Color.white;
            GUI.DrawTexture(image, _skeletonTexture, ScaleMode.StretchToFill, true);
            GUI.color = oldColor;
        }

        private void RasterizeBone(Vector2 a, Vector2 b, Color32 color, float radius)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - radius));
            int x1 = Mathf.Min(SkeletonWidth - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + radius));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - radius));
            int y1 = Mathf.Min(SkeletonHeight - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + radius));
            Vector2 delta = b - a;
            float lengthSquared = delta.sqrMagnitude;
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                Vector2 p = new Vector2(x, y);
                float t = lengthSquared > 0.001f ? Mathf.Clamp01(Vector2.Dot(p - a, delta) / lengthSquared) : 0f;
                if ((p - (a + t * delta)).sqrMagnitude <= radius * radius)
                    _skeletonPixels[y * SkeletonWidth + x] = color;
            }
        }

        private void OnGUI()
        {
            InitStyles();
            var oldMatrix = GUI.matrix;
            float sx = Screen.width / 1280f, sy = Screen.height / 720f;
            GUI.matrix = Matrix4x4.Scale(new Vector3(sx, sy, 1));
            Box(new Rect(0, 0, 1280, 720), Bg);
            GUI.Label(new Rect(24, 12, 700, 42), "Sign training studio", _title);
            GUI.Label(new Rect(26, 55, 800, 22), "Record poses in order · test each transition within 1 second", _small);
            if (GUI.Button(new Rect(1130, 20, 124, 40), "Home", _button))
            {
                _tracker.PauseCamera();
                SceneManager.LoadScene(_catalog != null ? _catalog.homeSceneName : "HomeScene");
            }

            Box(new Rect(24, 88, 390, 603), Panel);
            GUI.Label(new Rect(40, 98, 355, 30), "Word library", _heading);
            GUI.SetNextControlName("search");
            _search = GUI.TextField(new Rect(40, 134, 358, 32), _search, _field);
            GUI.Label(new Rect(40, 170, 355, 20), "Search words", _small);
            var filtered = _words.FindAll(w => string.IsNullOrEmpty(_search) || w.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0);
            _scroll = GUI.BeginScrollView(new Rect(40, 194, 358, 362), _scroll,
                new Rect(0, 0, 330, Mathf.Max(362, filtered.Count * 39)));
            for (int i = 0; i < filtered.Count; i++)
            {
                string w = filtered[i];
                bool trained = _recognizer.HasSign(w);
                if (GUI.Button(new Rect(0, i * 39, 326, 35),
                    $"{(w == _word ? "▶ " : "")}{w}  {(trained ? "✓" : "")}", _button)) SelectWord(w);
            }
            GUI.EndScrollView();
            GUI.SetNextControlName("word");
            _input = GUI.TextField(new Rect(40, 568, 250, 34), _input, _field);
            if (GUI.Button(new Rect(298, 568, 100, 34), "Use word", _button)) SelectWord(_input);
            GUI.Label(new Rect(40, 610, 350, 55), $"Saved words: {_recognizer.SignCount}\nType a custom word above.", _small);

            Box(new Rect(430, 88, 402, 324), Panel);
            GUI.Label(new Rect(446, 98, 370, 28), "Live camera", _heading);
            var camRect = new Rect(446, 132, 370, 226);
            Box(camRect, Bg);
            var cam = _tracker.CameraTexture;
            if (cam != null && cam.width > 16)
            {
                float ratio = (float)cam.width / cam.height;
                float width = Mathf.Min(camRect.width, camRect.height * ratio);
                float height = width / ratio;
                var imageRect = new Rect(camRect.center.x - width / 2, camRect.center.y - height / 2, width, height);
                GUI.DrawTextureWithTexCoords(imageRect,
                    cam, new Rect(1, 0, -1, 1));
                DrawSkeleton(imageRect);
            }
            else GUI.Label(new Rect(460, 205, 340, 60), _tracker.CameraStatus, _body);
            GUI.Label(new Rect(446, 364, 268, 20), $"Hands detected: {_tracker.DetectedHandCount}", _small);
            GUI.Label(new Rect(446, 385, 268, 20), _tracker.CameraStatus, _small);
            if (GUI.Button(new Rect(720, 365, 96, 26), "Retry camera", _button))
                _tracker.RetryCamera();

            Box(new Rect(846, 88, 410, 324), Panel);
            GUI.Label(new Rect(862, 98, 380, 28), "3D preview · front view", _heading);
            var preview = new Rect(926, 130, 250, 250);
            if (_player.OutputTexture != null) GUI.DrawTexture(preview, _player.OutputTexture, ScaleMode.ScaleToFit);
            var previewColor = GUI.color;
            GUI.color = _livePreview ? Accent : Color.white;
            if (GUI.Button(new Rect(862, 381, 118, 26), "Live 3D", _button)) SetPreviewLive(true);
            GUI.color = !_livePreview ? Accent : Color.white;
            if (GUI.Button(new Rect(986, 381, 130, 26), "Recorded", _button)) SetPreviewLive(false);
            GUI.color = previewColor;
            GUI.Label(new Rect(1123, 384, 118, 20),
                _livePreview && _tracker.DetectedHandCount != _captureHands ? $"Show {_captureHands} hand(s)" : "Front view", _small);

            Box(new Rect(430, 426, 826, 265), Panel);
            GUI.Label(new Rect(446, 437, 310, 30), $"Train: {_word}", _heading);
            GUI.Label(new Rect(756, 439, 65, 24), "Hands", _small);
            var oldButtonColor = GUI.color;
            GUI.color = _captureHands == 1 ? Accent : Color.white;
            if (GUI.Button(new Rect(820, 436, 104, 30), "1 hand", _button)) SetCaptureHands(1);
            GUI.color = _captureHands == 2 ? Accent : Color.white;
            if (GUI.Button(new Rect(930, 436, 104, 30), "2 hands", _button)) SetCaptureHands(2);
            GUI.color = oldButtonColor;
            GUI.Label(new Rect(1045, 439, 190, 24), $"Frames {_draft.Count}/{_maxFrames}", _small);
            for (int i = 0; i < _maxFrames; i++)
            {
                var r = new Rect(446 + i * (790f / _maxFrames), 475, 790f / _maxFrames - 6, 32);
                Box(r, i < _draft.Count ? Accent : Bg);
                var old = GUI.color;
                GUI.color = i < _draft.Count ? Color.black : Muted;
                string hands = i < _draft.Count ? $" · {_draft[i].handCount}H" : "";
                GUI.Label(r, $"  F{i + 1}{hands}", _body);
                GUI.color = old;
            }
            if (GUI.Button(new Rect(446, 518, 155, 38), "Capture (K)", _button)) Capture();
            if (GUI.Button(new Rect(608, 518, 100, 38), "Undo", _button)) Undo();
            if (GUI.Button(new Rect(715, 518, 100, 38), "Clear", _button)) Clear();
            if (GUI.Button(new Rect(822, 518, 135, 38), "Save", _button)) Save();
            if (GUI.Button(new Rect(964, 518, 130, 38), "Live test", _button))
            {
                _testing = _recognizer.HasSign(_word);
                _recognizer.SetActiveLabels(new[] { _word });
                _status = _testing ? "Perform the saved poses in order." : "Save this word before testing.";
            }
            if (GUI.Button(new Rect(1101, 518, 135, 38), "Export", _button))
                _status = _recognizer.ExportToStreamingAssets(out var path) ? $"Exported to {path}" : "Export failed. Check Console.";
            GUI.Label(new Rect(446, 566, 790, 42), _status, _body);
            if (_testing)
            {
                int step = _recognizer.GetCurrentStep(_word);
                float remaining = _recognizer.GetStepTimeRemaining(_word);
                string result = _recognizer.PredictedSign == _word ? $"MATCH  {_recognizer.Confidence:P0}" :
                    step > 0 ? $"Frame {step} accepted · next frame in {remaining:F1}s" : "Waiting for frame 1";
                GUI.Label(new Rect(446, 619, 780, 30), result, _heading);
            }
            else GUI.Label(new Rect(446, 619, 790, 44), "Capture 1–5 distinct poses. Between poses, any movement is allowed.", _small);
            string focus = GUI.GetNameOfFocusedControl();
            _typing = focus == "word" || focus == "search";
            GUI.matrix = oldMatrix;
        }

        private void OnDestroy()
        {
            if (_pixel != null) Destroy(_pixel);
            if (_skeletonTexture != null) Destroy(_skeletonTexture);
        }
    }
}
