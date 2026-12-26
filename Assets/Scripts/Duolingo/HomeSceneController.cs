using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SignLanguageLearner.Duolingo
{
    /// <summary>
    /// Drives HomeScene.unity using editable prefab instances for UnitBanners and LessonNodes.
    /// Each lesson node loads its own dedicated level scene via SceneManager.LoadScene.
    /// </summary>
    public class HomeSceneController : MonoBehaviour
    {
        [Header("Curriculum Data")]
        [SerializeField] private UnitCatalogAsset _catalog;

        [Header("Prefabs (Editable)")]
        [SerializeField] private UnitBannerView _unitBannerPrefab;
        [SerializeField] private LessonNodeView _lessonNodePrefab;

        [Header("Audio")]
        [SerializeField] private DuolingoAudioFX _audio;

        [Header("Header UI Bindings")]
        [SerializeField] private TextMeshProUGUI _streakText;
        [SerializeField] private TextMeshProUGUI _xpText;
        [SerializeField] private TextMeshProUGUI _heartsText;
        [SerializeField] private Button _dictionaryButton;
        [SerializeField] private Button _trainerButton;

        [Header("Daily Goal UI")]
        [SerializeField] private TextMeshProUGUI _dailyGoalText;
        [SerializeField] private Image _dailyGoalFill;

        [Header("Path Scroll Content")]
        [SerializeField] private RectTransform _pathContent;
        [SerializeField] private float _nodeStaggerX = 95f;

        private readonly PlayerProgressStore _progress = new PlayerProgressStore();
        private readonly List<RectTransform> _pulsingNodes = new List<RectTransform>();

        private void Awake()
        {
            if (_audio == null)
            {
                _audio = GetComponent<DuolingoAudioFX>() ?? gameObject.AddComponent<DuolingoAudioFX>();
            }

            if (_dictionaryButton != null)
            {
                _dictionaryButton.onClick.AddListener(OpenDictionaryScene);
                if (_trainerButton == null)
                {
                    var copy = Instantiate(_dictionaryButton.gameObject, _dictionaryButton.transform.parent, false);
                    copy.name = "TrainerButton";
                    var rect = copy.GetComponent<RectTransform>();
                    rect.anchoredPosition = new Vector2(-184, 0);
                    var view = copy.GetComponent<TactileButtonView>();
                    if (view != null) view.SetStyle("TRAIN", DuolingoUITheme.Green, DuolingoUITheme.GreenLip, Color.white);
                    _trainerButton = copy.GetComponent<Button>();
                }
            }

            if (_trainerButton != null)
            {
                _trainerButton.onClick.AddListener(OpenTrainerScene);
            }
        }

        private void Start()
        {
            _progress.Load();
            RefreshStats();
            RebuildPath();
        }

        private void Update()
        {
            if (_pulsingNodes.Count == 0) return;

            float s = 1f + Mathf.Sin(Time.unscaledTime * 3.8f) * 0.055f;
            for (int i = 0; i < _pulsingNodes.Count; i++)
            {
                if (_pulsingNodes[i] != null)
                {
                    _pulsingNodes[i].localScale = new Vector3(s, s, 1f);
                }
            }
        }

        public void OpenDictionaryScene()
        {
            if (_audio != null) _audio.PlayTap();
            string sceneName = _catalog != null && !string.IsNullOrWhiteSpace(_catalog.dictionarySceneName)
                ? _catalog.dictionarySceneName
                : "DictionaryScene";
            SceneManager.LoadScene(sceneName);
        }

        public void OpenTrainerScene()
        {
            if (_audio != null) _audio.PlayTap();
            string sceneName = _catalog != null && !string.IsNullOrWhiteSpace(_catalog.trainerSceneName)
                ? _catalog.trainerSceneName
                : "TrainerScene";
            SceneManager.LoadScene(sceneName);
        }

        public void LoadLessonScene(LessonDataAsset lesson)
        {
            if (lesson == null || string.IsNullOrWhiteSpace(lesson.sceneName))
            {
                Debug.LogWarning("[HomeSceneController] Lesson or sceneName is missing.");
                return;
            }

            if (_audio != null) _audio.PlayTap();
            SceneManager.LoadScene(lesson.sceneName);
        }

        public void RefreshStats()
        {
            var d = _progress.Data;
            if (_streakText != null) _streakText.text = $"STREAK  {d.streak}";
            if (_xpText != null) _xpText.text = $"XP  {d.xp}";
            if (_heartsText != null) _heartsText.text = $"HEARTS  {d.hearts}/{d.maxHearts}";
            if (_dailyGoalText != null) _dailyGoalText.text = $"Daily Goal: {d.dailyXp} / {d.dailyXpGoal} XP";
            if (_dailyGoalFill != null) _dailyGoalFill.fillAmount = Mathf.Clamp01((float)d.dailyXp / Mathf.Max(1, d.dailyXpGoal));
        }

        private void RebuildPath()
        {
            _pulsingNodes.Clear();
            if (_pathContent == null || _catalog == null || _catalog.lessons == null)
            {
                return;
            }

            for (int i = _pathContent.childCount - 1; i >= 0; i--)
            {
                Destroy(_pathContent.GetChild(i).gameObject);
            }

            float y = -20f;
            int lastUnitIndex = -999;
            int nodeCounter = 0;
            bool foundFirstIncomplete = false;

            for (int i = 0; i < _catalog.lessons.Count; i++)
            {
                var lesson = _catalog.lessons[i];
                if (lesson == null) continue;

                // Spawn UnitBanner when entering a new unit
                if (lesson.unitIndex != lastUnitIndex)
                {
                    lastUnitIndex = lesson.unitIndex;
                    if (y < -25f) y -= 20f;

                    if (_unitBannerPrefab != null)
                    {
                        var banner = Instantiate(_unitBannerPrefab, _pathContent, false);
                        banner.name = $"UnitBanner_{lesson.unitIndex + 1}";
                        var brt = banner.GetComponent<RectTransform>();
                        brt.anchoredPosition = new Vector2(0f, y);
                        banner.Configure(lesson.unitTitle, lesson.unitDescription, lesson.accentColor);
                    }

                    y -= 118f;
                }

                bool completed = _progress.IsLessonCompleted(lesson.id);
                bool isCurrent = !completed && !foundFirstIncomplete;
                if (isCurrent) foundFirstIncomplete = true;

                Color face = completed ? DuolingoUITheme.Gold : (isCurrent ? lesson.accentColor : DuolingoUITheme.Surface);
                Color lip = completed ? DuolingoUITheme.GoldLip : (isCurrent ? lesson.accentLipColor : DuolingoUITheme.Border);
                Color textCol = (completed || isCurrent) ? Color.white : DuolingoUITheme.TextMuted;
                string badgeLabel = completed ? "DONE" : (isCurrent ? "START" : $"{i + 1}");

                float xOffset = (nodeCounter % 2 == 0) ? -_nodeStaggerX : _nodeStaggerX;
                nodeCounter++;

                if (_lessonNodePrefab != null)
                {
                    var node = Instantiate(_lessonNodePrefab, _pathContent, false);
                    node.name = $"LessonNode_{lesson.sceneName}";
                    var nrt = node.GetComponent<RectTransform>();
                    nrt.anchoredPosition = new Vector2(0f, y - 42f);

                    node.ConfigureLayout(xOffset);
                    if (node.titleText != null) node.titleText.text = lesson.title;
                    if (node.subtitleText != null) node.subtitleText.text = lesson.subtitle;

                    if (node.nodeButton != null)
                    {
                        node.nodeButton.SetStyle(badgeLabel, face, lip, textCol);
                        var captured = lesson;
                        node.nodeButton.button.onClick.AddListener(() => LoadLessonScene(captured));

                        if (isCurrent)
                        {
                            _pulsingNodes.Add(node.nodeButton.GetComponent<RectTransform>());
                        }
                    }
                }

                y -= 132f;
            }

            _pathContent.sizeDelta = new Vector2(_pathContent.sizeDelta.x, Mathf.Abs(y) + 80f);
        }
    }
}
