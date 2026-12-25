using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SignLanguageLearner.Duolingo
{
    /// <summary>
    /// Reusable component attached to TactileButton.prefab so controllers can easily restyle/bind text and colors.
    /// </summary>
    public class TactileButtonView : MonoBehaviour
    {
        public Button button;
        public Image faceImage;
        public Image lipImage;
        public TextMeshProUGUI labelText;

        public void SetStyle(string label, Color faceColor, Color lipColor, Color textColor)
        {
            if (labelText != null)
            {
                labelText.text = label;
                labelText.color = textColor;
            }
            if (faceImage != null) faceImage.color = faceColor;
            if (lipImage != null) lipImage.color = lipColor;
        }
    }

    /// <summary>
    /// Component attached to UnitBanner.prefab.
    /// </summary>
    public class UnitBannerView : MonoBehaviour
    {
        public Image background;
        public TextMeshProUGUI unitLabel;
        public TextMeshProUGUI unitDescription;

        public void Configure(string label, string description, Color accent)
        {
            if (background != null) background.color = accent;
            if (unitLabel != null) unitLabel.text = label;
            if (unitDescription != null) unitDescription.text = description;
        }
    }

    /// <summary>
    /// Component attached to LessonNode.prefab for the Home Path.
    /// </summary>
    public class LessonNodeView : MonoBehaviour
    {
        public TactileButtonView nodeButton;
        public RectTransform captionPanel;
        public TextMeshProUGUI titleText;
        public TextMeshProUGUI subtitleText;

        public void ConfigureLayout(float xOffset)
        {
            var nrt = nodeButton != null ? nodeButton.GetComponent<RectTransform>() : null;
            if (nrt != null)
            {
                nrt.anchoredPosition = new Vector2(xOffset, 0f);
            }

            if (captionPanel != null)
            {
                bool labelOnRight = xOffset <= 0f;
                captionPanel.pivot = new Vector2(labelOnRight ? 0f : 1f, 0.5f);
                captionPanel.anchoredPosition = new Vector2(xOffset + (labelOnRight ? 68f : -68f), 0f);
            }
        }
    }
}
