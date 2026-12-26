using System;
using System.Collections.Generic;
using SignLanguageLearner.Hand3D;
using SignLanguageLearner.HandTracking;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SignLanguageLearner.Duolingo
{
    /// <summary>
    /// Drives DictionaryScene.unity with an editable Demo3DCard prefab and scrollable grid of TactileButton word chips.
    /// </summary>
    public class DictionarySceneController : MonoBehaviour
    {
        [Header("Data & Services")]
        [SerializeField] private UnitCatalogAsset _catalog;
        [SerializeField] private DynamicGestureRecognizer _dynamicRecognizer;
        [SerializeField] private Hand3DDemoPlayer _demoPlayer;
        [SerializeField] private DuolingoAudioFX _audio;

        [Header("UI Bindings (Editable in Prefab)")]
        [SerializeField] private Button _backButton;
        [SerializeField] private TextMeshProUGUI _headerWordText;
        [SerializeField] private Demo3DCardUI _demoCard;
        [SerializeField] private RectTransform _gridContent;
        [SerializeField] private TactileButtonView _wordButtonPrefab;

        private readonly Dictionary<string, TactileButtonView> _wordButtons = new Dictionary<string, TactileButtonView>(StringComparer.OrdinalIgnoreCase);
        private string _selectedWord = "hello";

        private void Awake()
        {
            if (_audio == null)
            {
                _audio = GetComponent<DuolingoAudioFX>() ?? gameObject.AddComponent<DuolingoAudioFX>();
            }

            if (_backButton != null)
            {
                _backButton.onClick.AddListener(BackToHome);
            }
        }

        private void Start()
        {
            if (_demoPlayer != null)
            {
                var keys = _demoPlayer.gameObject.GetComponent<KeyframeSignRecognizer>()
                    ?? _demoPlayer.gameObject.AddComponent<KeyframeSignRecognizer>();
                _demoPlayer.SetKeyframeRecognizer(keys);
            }
            if (_demoPlayer != null && _dynamicRecognizer != null)
            {
                _demoPlayer.SetRecognizer(_dynamicRecognizer);
            }

            if (_demoCard != null)
            {
                _demoCard.BindServices(_demoPlayer, _audio);
            }

            BuildWordGrid();
            SelectWord(_selectedWord);
        }

        public void BackToHome()
        {
            if (_audio != null) _audio.PlayTap();
            string homeScene = _catalog != null && !string.IsNullOrWhiteSpace(_catalog.homeSceneName)
                ? _catalog.homeSceneName
                : "HomeScene";
            SceneManager.LoadScene(homeScene);
        }

        public void SelectWord(string word)
        {
            if (string.IsNullOrWhiteSpace(word)) return;
            _selectedWord = word;

            if (_headerWordText != null)
            {
                _headerWordText.text = $"Sign: {DefaultCurriculum.Cap(word)}";
            }

            if (_demoCard != null)
            {
                _demoCard.ShowSign(word, true, "3D LOOP");
            }

            foreach (var kv in _wordButtons)
            {
                bool active = string.Equals(kv.Key, word, StringComparison.OrdinalIgnoreCase);
                kv.Value.SetStyle(
                    DefaultCurriculum.Cap(kv.Key),
                    active ? DuolingoUITheme.Blue : DuolingoUITheme.Surface,
                    active ? DuolingoUITheme.BlueLip : DuolingoUITheme.Border,
                    active ? Color.white : DuolingoUITheme.TextPrimary);
            }
        }

        private void BuildWordGrid()
        {
            _wordButtons.Clear();
            if (_gridContent == null || _wordButtonPrefab == null) return;

            for (int i = _gridContent.childCount - 1; i >= 0; i--)
            {
                Destroy(_gridContent.GetChild(i).gameObject);
            }

            List<string> words = _catalog != null
                ? _catalog.GetAllUniqueWords()
                : (_dynamicRecognizer != null ? _dynamicRecognizer.GetAvailableLabels() : new List<string>());

            if (words.Count > 0 && !words.Contains(_selectedWord))
            {
                _selectedWord = words[0];
            }

            for (int i = 0; i < words.Count; i++)
            {
                string word = words[i];
                var btn = Instantiate(_wordButtonPrefab, _gridContent, false);
                btn.name = $"Word_{word}";
                btn.SetStyle(DefaultCurriculum.Cap(word), DuolingoUITheme.Surface, DuolingoUITheme.Border, DuolingoUITheme.TextPrimary);
                string captured = word;
                btn.button.onClick.AddListener(() =>
                {
                    if (_audio != null) _audio.PlayTap();
                    SelectWord(captured);
                });
                _wordButtons[word] = btn;
            }
        }
    }
}
