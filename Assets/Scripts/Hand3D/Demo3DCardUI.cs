using SignLanguageLearner.Duolingo;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SignLanguageLearner.Hand3D
{
    /// <summary>
    /// Prefab-friendly UI controller for the reusable Demo3DCard.prefab.
    /// All visual elements are assigned in the Inspector so you can restyle them in the Prefab Editor.
    /// </summary>
    public class Demo3DCardUI : MonoBehaviour
    {
        [Header("Core References")]
        [SerializeField] private Hand3DDemoPlayer _demoPlayer;
        [SerializeField] private DuolingoAudioFX _audio;

        [Header("UI Bindings (Editable in Prefab)")]
        [SerializeField] private RawImage _previewImage;
        [SerializeField] private Hand3DDragOrbit _dragOrbit;
        [SerializeField] private TextMeshProUGUI _wordTitle;
        [SerializeField] private TextMeshProUGUI _badgeText;
        [SerializeField] private Image _loopFill;

        [Header("Control Buttons")]
        [SerializeField] private Button _slowBtn;
        [SerializeField] private Image _slowBtnFace;
        [SerializeField] private TextMeshProUGUI _slowBtnText;

        [SerializeField] private Button _pauseBtn;
        [SerializeField] private TextMeshProUGUI _pauseBtnText;

        [SerializeField] private Button _mirrorBtn;
        [SerializeField] private Image _mirrorBtnFace;
        [SerializeField] private TextMeshProUGUI _mirrorBtnText;

        [SerializeField] private Button _viewAngleBtn;
        [SerializeField] private TextMeshProUGUI _viewAngleBtnText;

        private bool _listenersWired;

        public Hand3DDemoPlayer DemoPlayer => _demoPlayer;

        public void BindServices(Hand3DDemoPlayer demoPlayer, DuolingoAudioFX audio)
        {
            _demoPlayer = demoPlayer;
            _audio = audio;

            if (_dragOrbit != null)
            {
                _dragOrbit.Initialize(_demoPlayer);
            }

            if (_previewImage != null && _demoPlayer != null)
            {
                _previewImage.texture = _demoPlayer.OutputTexture;
            }

            WireButtonListeners();
            RefreshControls();
        }

        private void Awake()
        {
            WireButtonListeners();
        }

        private void Start()
        {
            if (_dragOrbit != null && _demoPlayer != null)
            {
                _dragOrbit.Initialize(_demoPlayer);
            }
            RefreshControls();
        }

        private void Update()
        {
            if (_demoPlayer == null) return;

            if (_loopFill != null)
            {
                _loopFill.fillAmount = _demoPlayer.LoopProgress;
            }

            if (_previewImage != null && _previewImage.texture != _demoPlayer.OutputTexture)
            {
                _previewImage.texture = _demoPlayer.OutputTexture;
            }
        }

        public void ShowSign(string signLabel, bool showWordTitle, string badgeWhenRecorded = "3D LOOP")
        {
            if (_demoPlayer != null)
            {
                _demoPlayer.PlaySign(signLabel);
            }

            if (_wordTitle != null)
            {
                _wordTitle.gameObject.SetActive(showWordTitle);
                _wordTitle.text = showWordTitle ? DefaultCurriculum.Cap(signLabel) : "???";
            }

            if (_badgeText != null)
            {
                bool fallback = _demoPlayer != null && _demoPlayer.IsPlayingFallback;
                int hands = _demoPlayer != null ? _demoPlayer.CurrentHandCount : 1;
                if (fallback)
                {
                    _badgeText.text = "HINT POSE";
                }
                else if (hands >= 2)
                {
                    _badgeText.text = "2 HANDS";
                }
                else
                {
                    _badgeText.text = badgeWhenRecorded;
                }

                var bg = _badgeText.transform.parent != null ? _badgeText.transform.parent.GetComponent<Image>() : null;
                if (bg != null)
                {
                    bg.color = hands >= 2 ? DuolingoUITheme.Orange : DuolingoUITheme.Blue;
                }
            }

            RefreshControls();
        }

        public void RefreshControls()
        {
            if (_demoPlayer == null) return;

            if (_slowBtnText != null)
            {
                _slowBtnText.text = _demoPlayer.IsSlowMotion ? "0.5x ON" : "0.5x SLOW";
                _slowBtnText.color = _demoPlayer.IsSlowMotion ? DuolingoUITheme.BgDark : DuolingoUITheme.TextPrimary;
            }
            if (_slowBtnFace != null)
            {
                _slowBtnFace.color = _demoPlayer.IsSlowMotion ? DuolingoUITheme.Gold : DuolingoUITheme.SurfaceAlt;
            }

            if (_pauseBtnText != null)
            {
                _pauseBtnText.text = _demoPlayer.IsPaused ? "PLAY" : "PAUSE";
            }

            if (_mirrorBtnText != null)
            {
                _mirrorBtnText.text = _demoPlayer.IsMirrored ? "MIRROR: ON" : "MIRROR: OFF";
            }
            if (_mirrorBtnFace != null)
            {
                _mirrorBtnFace.color = _demoPlayer.IsMirrored ? DuolingoUITheme.Blue : DuolingoUITheme.SurfaceAlt;
            }

            if (_viewAngleBtn != null)
            {
                _viewAngleBtn.gameObject.SetActive(!_demoPlayer.IsFrontLocked);
            }

            if (_viewAngleBtnText != null)
            {
                _viewAngleBtnText.text = $"VIEW: {_demoPlayer.GetViewAngleShortLabel()}";
            }
        }

        private void WireButtonListeners()
        {
            if (_listenersWired) return;
            _listenersWired = true;

            if (_slowBtn != null)
            {
                _slowBtn.onClick.AddListener(() =>
                {
                    if (_audio != null) _audio.PlayTap();
                    if (_demoPlayer != null) _demoPlayer.ToggleSlowMotion();
                    RefreshControls();
                });
            }

            if (_pauseBtn != null)
            {
                _pauseBtn.onClick.AddListener(() =>
                {
                    if (_audio != null) _audio.PlayTap();
                    if (_demoPlayer != null) _demoPlayer.TogglePause();
                    RefreshControls();
                });
            }

            if (_mirrorBtn != null)
            {
                _mirrorBtn.onClick.AddListener(() =>
                {
                    if (_audio != null) _audio.PlayTap();
                    if (_demoPlayer != null) _demoPlayer.ToggleMirror();
                    RefreshControls();
                });
            }

            if (_viewAngleBtn != null)
            {
                _viewAngleBtn.onClick.AddListener(() =>
                {
                    if (_audio != null) _audio.PlayTap();
                    if (_demoPlayer != null) _demoPlayer.CycleViewAngle();
                    RefreshControls();
                });
            }
        }
    }
}
