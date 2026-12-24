using UnityEngine;

namespace SignLanguageLearner.Gameplay
{
    /// <summary>
    /// Lightweight OnGUI HUD for the Phase 3 game loop:
    /// displays current level, target sign prompt, hold progress bar, score/streak/XP, and controls.
    /// </summary>
    public class SignGameHUD : MonoBehaviour
    {
        [SerializeField] private SignGameManager _gameManager;

        private GUIStyle _titleStyle;
        private GUIStyle _targetStyle;
        private GUIStyle _infoStyle;
        private Texture2D _barBgTex;
        private Texture2D _barFillTex;

        private void OnEnable()
        {
            _barBgTex = MakeTex(new Color(0f, 0f, 0f, 0.65f));
            _barFillTex = MakeTex(new Color(0.2f, 0.85f, 0.45f, 1f));
        }

        private void OnDisable()
        {
            if (_barBgTex != null) Destroy(_barBgTex);
            if (_barFillTex != null) Destroy(_barFillTex);
        }

        private void OnGUI()
        {
            if (_gameManager == null)
            {
                return;
            }

            EnsureStyles();

            // Top-left stats panel
            GUILayout.BeginArea(new Rect(20, 20, 360, 125), GUI.skin.box);
            GUILayout.Label(_gameManager.CurrentLevelName, _titleStyle);
            if (!_gameManager.IsAllLevelsComplete)
            {
                GUILayout.Label($"Progress: {_gameManager.CurrentSignIndex + 1} / {_gameManager.TotalSignsInLevel}", _infoStyle);
            }
            GUILayout.Label($"Score: {_gameManager.Score}   |   XP: {_gameManager.Xp}   |   Streak: {_gameManager.Streak} (Best: {_gameManager.BestStreak})", _infoStyle);
            GUILayout.Label($"Detected: {_gameManager.LastDetectedSign} ({_gameManager.LastDetectedConfidence:P0})", _infoStyle);
            GUILayout.EndArea();

            // Top-center target prompt + hold progress bar
            float panelWidth = 420f;
            float panelX = (Screen.width - panelWidth) * 0.5f;
            GUILayout.BeginArea(new Rect(panelX, 20, panelWidth, 125), GUI.skin.box);
            if (_gameManager.IsAllLevelsComplete)
            {
                GUILayout.Label("YOU DID IT!", _targetStyle);
                if (GUILayout.Button("Restart Game"))
                {
                    _gameManager.RestartGame();
                }
            }
            else
            {
                GUILayout.Label($"Show: \"{_gameManager.CurrentTargetSign.ToUpperInvariant()}\"", _targetStyle);

                Rect barRect = GUILayoutUtility.GetRect(panelWidth - 30, 22);
                GUI.DrawTexture(barRect, _barBgTex);
                Rect fillRect = new Rect(barRect.x, barRect.y, barRect.width * _gameManager.HoldProgress, barRect.height);
                GUI.DrawTexture(fillRect, _barFillTex);

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Skip Sign"))
                {
                    _gameManager.SkipCurrentSign();
                }
                if (GUILayout.Button("Restart"))
                {
                    _gameManager.RestartGame();
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndArea();
        }

        private void EnsureStyles()
        {
            if (_titleStyle == null)
            {
                _titleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 18,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = Color.white }
                };
            }

            if (_targetStyle == null)
            {
                _targetStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 30,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = new Color(1f, 0.92f, 0.35f, 1f) }
                };
            }

            if (_infoStyle == null)
            {
                _infoStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 14,
                    normal = { textColor = Color.white }
                };
            }
        }

        private static Texture2D MakeTex(Color color)
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }
    }
}
