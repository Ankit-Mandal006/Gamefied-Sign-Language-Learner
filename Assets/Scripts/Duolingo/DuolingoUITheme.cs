using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SignLanguageLearner.Duolingo
{
    /// <summary>
    /// Duolingo-inspired dark theme palette and procedural rounded UI helpers (9-sliced sprites & tactile 3D buttons).
    /// </summary>
    public static class DuolingoUITheme
    {
        // Duolingo Dark Night palette
        public static readonly Color BgDark = new Color32(19, 31, 36, 255);        // #131F24
        public static readonly Color Surface = new Color32(30, 46, 53, 255);       // #1E2E35
        public static readonly Color SurfaceAlt = new Color32(24, 38, 44, 255);    // #18262C
        public static readonly Color Border = new Color32(55, 70, 79, 255);        // #37464F
        public static readonly Color Locked = new Color32(52, 65, 72, 255);        // #344148
        public static readonly Color LockedLip = new Color32(37, 47, 52, 255);

        public static readonly Color Green = new Color32(88, 204, 2, 255);         // #58CC02
        public static readonly Color GreenLip = new Color32(70, 163, 2, 255);      // #46A302
        public static readonly Color GreenBanner = new Color32(24, 58, 20, 255);

        public static readonly Color Blue = new Color32(28, 176, 246, 255);        // #1CB0F6
        public static readonly Color BlueLip = new Color32(20, 132, 184, 255);

        public static readonly Color Gold = new Color32(255, 200, 0, 255);         // #FFC800
        public static readonly Color GoldLip = new Color32(204, 154, 0, 255);

        public static readonly Color Red = new Color32(255, 75, 75, 255);          // #FF4B4B
        public static readonly Color RedLip = new Color32(204, 47, 47, 255);
        public static readonly Color RedBanner = new Color32(66, 24, 28, 255);

        public static readonly Color Purple = new Color32(206, 130, 255, 255);     // #CE82FF
        public static readonly Color TextPrimary = new Color32(247, 249, 250, 255);// #F7F9FA
        public static readonly Color TextMuted = new Color32(158, 178, 189, 255);  // #9EB2BD
        public static readonly Color Orange = new Color32(255, 150, 0, 255);       // #FF9600

        private static Sprite _roundedSprite;
        private static Sprite _circleSprite;

        public static Sprite RoundedSprite
        {
            get
            {
                if (_roundedSprite == null)
                {
                    _roundedSprite = CreateRoundedRectSprite(64, 18);
                }
                return _roundedSprite;
            }
        }

        public static Sprite CircleSprite
        {
            get
            {
                if (_circleSprite == null)
                {
                    _circleSprite = CreateCircleSprite(128);
                }
                return _circleSprite;
            }
        }

        public static RectTransform CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        public static void Stretch(RectTransform rt, float left = 0, float right = 0, float top = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static Image CreateRoundedPanel(string name, Transform parent, Color color)
        {
            var rt = CreateRect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = RoundedSprite;
            img.type = Image.Type.Sliced;
            img.color = color;
            return img;
        }

        public static TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            string content,
            float size,
            Color color,
            FontStyles style = FontStyles.Normal,
            TextAlignmentOptions alignment = TextAlignmentOptions.Left)
        {
            var rt = CreateRect(name, parent);
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.text = content;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.fontStyle = style;
            tmp.alignment = alignment;
            tmp.raycastTarget = false;
            tmp.enableWordWrapping = true;
            return tmp;
        }

        /// <summary>
        /// Creates a tactile Duolingo-style 3D button with a raised face and darker bottom lip.
        /// </summary>
        public static Button CreateTactileButton(
            string name,
            Transform parent,
            string label,
            Color faceColor,
            Color lipColor,
            Color textColor,
            float fontSize,
            UnityAction onClick,
            out TextMeshProUGUI labelText,
            out Image faceImage,
            out Image lipImage,
            float lipDepth = 6f,
            bool circular = false)
        {
            var root = CreateRect(name, parent);
            var btn = root.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;

            Sprite sprite = circular ? CircleSprite : RoundedSprite;
            Image.Type imgType = circular ? Image.Type.Simple : Image.Type.Sliced;

            // Bottom shadow lip
            lipImage = CreateRect("Lip", root).gameObject.AddComponent<Image>();
            lipImage.sprite = sprite;
            lipImage.type = imgType;
            lipImage.color = lipColor;
            lipImage.raycastTarget = false;
            Stretch(lipImage.rectTransform, 0, 0, lipDepth, 0);

            // Top face
            faceImage = CreateRect("Face", root).gameObject.AddComponent<Image>();
            faceImage.sprite = sprite;
            faceImage.type = imgType;
            faceImage.color = faceColor;
            Stretch(faceImage.rectTransform, 0, 0, 0, lipDepth);

            btn.targetGraphic = faceImage;
            if (onClick != null)
            {
                btn.onClick.AddListener(onClick);
            }

            labelText = CreateText("Label", faceImage.transform, label, fontSize, textColor, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(labelText.rectTransform, 8, 8, 2, 2);

            return btn;
        }

        private static Sprite CreateRoundedRectSprite(int size, int radius)
        {
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float alpha = RoundedCornerAlpha(x, y, size, radius);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();

            float b = radius + 2;
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
        }

        private static float RoundedCornerAlpha(int x, int y, int size, int r)
        {
            float dx = 0f;
            float dy = 0f;

            if (x < r) dx = r - x;
            else if (x > size - 1 - r) dx = x - (size - 1 - r);

            if (y < r) dy = r - y;
            else if (y > size - 1 - r) dy = y - (size - 1 - r);

            if (dx == 0f || dy == 0f) return 1f;
            float dist = Mathf.Sqrt(dx * dx + dy * dy);
            return Mathf.Clamp01(r - dist + 0.5f);
        }

        private static Sprite CreateCircleSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            float half = (size - 1) * 0.5f;
            float r = half - 1.5f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(r - dist + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();

            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
