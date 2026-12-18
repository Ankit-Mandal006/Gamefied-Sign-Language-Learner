using UnityEngine;

namespace SignLanguageLearner.HandTracking
{
    /// <summary>
    /// Displays the best predicted sign (letter or word) and confidence percentage in a single clean text label.
    /// </summary>
    public class SignPredictionDisplay : MonoBehaviour
    {
        [SerializeField] private GestureRecognizer _staticRecognizer;
        [SerializeField] private DynamicGestureRecognizer _dynamicRecognizer;
        [SerializeField] private int _fontSize = 36;

        private GUIStyle _style;

        private void OnGUI()
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = _fontSize,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = Color.white }
                };
            }

            string bestSign = "None";
            float bestConf = 0f;

            if (_staticRecognizer != null && _staticRecognizer.PredictedSign != "None" && _staticRecognizer.Confidence > bestConf)
            {
                bestSign = _staticRecognizer.PredictedSign;
                bestConf = _staticRecognizer.Confidence;
            }

            if (_dynamicRecognizer != null && _dynamicRecognizer.PredictedDynamicSign != "None" && _dynamicRecognizer.DynamicConfidence > bestConf)
            {
                bestSign = _dynamicRecognizer.PredictedDynamicSign;
                bestConf = _dynamicRecognizer.DynamicConfidence;
            }

            string text = bestSign == "None" ? "Sign: None" : $"Sign: {bestSign} ({bestConf:P0})";
            GUI.Label(new Rect(20, 20, 600, 60), text, _style);
        }
    }
}
