using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Multiplayer;
using ClashRoyale.Player;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ClashRoyale.UI
{
    /// <summary>
    /// Displays match countdown timer (turns red in Overtime/Tiebreaker), tower score,
    /// elixir bar + value, control hints, and the final Win/Lose banner.
    /// </summary>
    public class MatchHUD : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private MatchManager matchManager;
        [SerializeField] private PossessionController possessionController;
        [SerializeField] private CardDeckManager deckManager;

        [Header("Timer & Score UI")]
        [SerializeField] private Image timerBackground;
        [SerializeField] private Text timerText;
        [SerializeField] private Text overtimeLabel;
        [SerializeField] private GameObject doubleElixirBadge;
        [SerializeField] private Text doubleElixirBadgeText;
        [SerializeField] private Text scoreText;

        [Header("Elixir & Hint UI")]
        [SerializeField] private Text elixirValueText;
        [SerializeField] private Image elixirFillBar;
        [SerializeField] private Text modeHintText;
        [SerializeField] private GameObject firstPersonCrosshair;

        [Header("End Match Banner")]
        [SerializeField] private GameObject endBannerPanel;
        [SerializeField] private Image endBannerBackground;
        [SerializeField] private Text endBannerTitleText;
        [SerializeField] private Text endBannerScoreText;
        [SerializeField] private Button restartButton;
        [SerializeField] private Button menuButton;

        [Header("Navigation")]
        [SerializeField] private Button leaveButton;

        private Text _elixirDropText;
        private Image[] _crosshairImages;
        private Button _backToMenuButton;
        private bool _isNetworkMatch;
        private bool _matchEndedShown;
        private bool _hostLeftModalShown;
        private GameObject _networkStatusRoot;
        private Text _networkStatusText;

        // FP health bar shown above the hand cards while possessing (replaces the
        // HP numbers in the hint text). Size is set via SetFpHpBarSize.
        private GameObject _fpHpBarRoot;
        private RectTransform _fpHpFrame;
        private Image _fpHpFill;
        // Full-screen translucent wash while the possessed unit is frozen/slowed/
        // raged: vision takes the status tint but everything stays visible.
        private Image _fpVisionTint;
        private bool _fpHpAnchoredToCards;
        private float _fpHpBarWidth = 260f;
        private float _fpHpBarHeight = 18f;

        // Overtime/Tiebreaker timer digits turn light red (no background box).
        private static readonly Color OvertimeTimerTextColor = new Color(1f, 0.45f, 0.45f, 1f);
        private static readonly Color PlayerWinBannerColor = new Color(0.80f, 0.90f, 1.00f, 1.00f);
        private static readonly Color EnemyWinBannerColor = new Color(1.00f, 0.78f, 0.78f, 1.00f);
        private static readonly Color PlayerWinTitleColor = new Color(1.00f, 0.86f, 0.26f, 1.00f);
        private static readonly Color EnemyWinTitleColor = new Color(1.00f, 0.52f, 0.52f, 1.00f);

        private static Font _pixelFont;
        private static Sprite _whiteSprite;
        private static Sprite _elixirDropSprite;
        private static Sprite _btnGoldSprite;
        private static Sprite _btnRedSprite;
        private static Sprite _panelDarkSprite;

        private static Font PixelFont => _pixelFont != null
            ? _pixelFont
            : (_pixelFont = Resources.Load<Font>("Fonts/PressStart2P-Regular"));

        private static Sprite WhiteSprite
        {
            get
            {
                if (_whiteSprite == null)
                {
                    Texture2D tex = Texture2D.whiteTexture;
                    _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                }
                return _whiteSprite;
            }
        }

        private static Sprite LoadUiSprite(ref Sprite cache, string name)
        {
            if (cache == null) cache = Resources.Load<Sprite>("UI/" + name);
            return cache;
        }

        private void Awake()
        {
            if (matchManager == null) matchManager = FindAnyObjectByType<MatchManager>();
            if (possessionController == null) possessionController = FindAnyObjectByType<PossessionController>();
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();

            // No background panels behind timer/score, and both sit next to the Leave button
            // on the top-right instead of floating over the arena.
            LayoutTopBarNextToLeave();
            CreateElixirMultiplierDrop();
            CreateFpHpBar();
            CreateFpVisionTint();

            // Cache crosshair images + force raycast OFF on decorative full-screen /
            // crosshair graphics so they can never block world clicks (possession
            // selection uses EventSystem.IsPointerOverGameObject).
            if (firstPersonCrosshair != null)
            {
                _crosshairImages = firstPersonCrosshair.GetComponentsInChildren<Image>(true);
                foreach (Image img in _crosshairImages)
                    if (img != null) img.raycastTarget = false;
            }
            if (doubleElixirBadge != null) doubleElixirBadge.SetActive(false);

            Button backToMenuButton = menuButton;
            if (restartButton != null)
            {
                restartButton.onClick.AddListener(RestartMatch);
                if (menuButton == null)
                {
                    // The banner only authors one button - clone it beside the restart
                    // button as "Back to Menu", both centred inside the banner area.
                    GameObject clone = Instantiate(restartButton.gameObject, restartButton.transform.parent);
                    clone.name = "BackToMenuButton";
                    Button backButton = clone.GetComponent<Button>();
                    if (backButton != null)
                    {
                        backButton.onClick.RemoveAllListeners();
                        backButton.onClick.AddListener(ReturnToMenu);
                        backToMenuButton = backButton;
                    }
                }
            }
            if (menuButton != null)
            {
                menuButton.onClick.AddListener(ReturnToMenu);
            }
            if (leaveButton != null)
            {
                leaveButton.onClick.AddListener(LeaveToLevels);
            }

            // Restyle the whole HUD (pixel font everywhere, UI pack buttons/icons, new
            // win/lose banner). modeHintText is explicitly left on its original font.
            StyleHud();
            StyleOvertimeVisuals();
            StyleEndBanner(backToMenuButton);
            _backToMenuButton = backToMenuButton;
            _isNetworkMatch = NetworkMatchController.IsNetworkMatch;
            if (_isNetworkMatch) ApplyNetworkBannerLayout();
        }

        /// <summary>PvP: no local restart - only a centred Back to Menu button (leaves the session).</summary>
        private void ApplyNetworkBannerLayout()
        {
            if (restartButton != null) restartButton.gameObject.SetActive(false);
            StyleBannerButton(_backToMenuButton, "BACK TO MENU", 15, "UI_Btn_Red",
                new Color(0.30f, 0.05f, 0.07f, 0.98f), new Vector2(0f, -88f), 260f, 64f, ref _btnRedSprite);
        }

        /// <summary>Top-centre transient network status (reconnect countdown / reconnecting).</summary>
        public void ShowNetworkStatus(string message)
        {
            if (_hostLeftModalShown) return;
            if (string.IsNullOrEmpty(message))
            {
                HideNetworkStatus();
                return;
            }
            if (_networkStatusRoot == null) CreateNetworkStatusLabel();
            if (_networkStatusRoot == null || _networkStatusText == null) return;
            _networkStatusText.text = message;
            _networkStatusRoot.SetActive(true);
            _networkStatusRoot.transform.SetAsLastSibling();
        }

        public void HideNetworkStatus()
        {
            if (_networkStatusRoot != null) _networkStatusRoot.SetActive(false);
        }

        private void CreateNetworkStatusLabel()
        {
            Transform parent = endBannerPanel != null && endBannerPanel.transform.parent != null
                ? endBannerPanel.transform.parent
                : transform;
            if (parent == null) return;

            var go = new GameObject("NetworkStatus", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -18f);
            rt.sizeDelta = new Vector2(780f, 46f);
            var bg = go.GetComponent<Image>();
            bg.color = new Color(0.06f, 0.05f, 0.10f, 0.86f);
            bg.raycastTarget = false;

            var textGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(go.transform, false);
            var trt = textGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;
            _networkStatusText = textGo.GetComponent<Text>();
            _networkStatusText.alignment = TextAnchor.MiddleCenter;
            _networkStatusText.raycastTarget = false;
            StyleHudText(_networkStatusText, 15, new Color(1f, 0.93f, 0.55f, 1f), true, new Color(0.05f, 0.03f, 0.02f, 0.98f), 1.8f);

            _networkStatusRoot = go;
            go.SetActive(false);
        }

        /// <summary>Phase 4 client: the host left the game; only a MAIN MENU button remains.</summary>
        public void ShowHostLeftModal()
        {
            if (_hostLeftModalShown) return;
            _hostLeftModalShown = true;
            _matchEndedShown = true;
            HideNetworkStatus();
            HideFirstPersonOverlays();
            if (modeHintText != null) modeHintText.text = string.Empty;

            if (endBannerPanel == null) return;
            endBannerPanel.SetActive(true);

            if (endBannerBackground != null) endBannerBackground.color = EnemyWinBannerColor;
            if (endBannerTitleText != null)
            {
                endBannerTitleText.text = "HOST LEFT THE GAME";
                endBannerTitleText.color = EnemyWinTitleColor;
                endBannerTitleText.fontSize = 30;
            }
            if (endBannerScoreText != null) endBannerScoreText.text = string.Empty;
            if (restartButton != null) restartButton.gameObject.SetActive(false);
            StyleBannerButton(_backToMenuButton, "MAIN MENU", 17, "UI_Btn_Red",
                new Color(0.30f, 0.05f, 0.07f, 0.98f), new Vector2(0f, -88f), 260f, 64f, ref _btnRedSprite);
        }

        /// <summary>Phase 4 host: the guest did not return in time - win banner replacing the normal end banner.</summary>
        public void ShowGuestAbandonedWin()
        {
            if (_hostLeftModalShown) return;
            _matchEndedShown = true;
            HideNetworkStatus();
            HideFirstPersonOverlays();

            if (endBannerPanel == null) return;
            endBannerPanel.SetActive(true);

            if (endBannerBackground != null) endBannerBackground.color = PlayerWinBannerColor;
            if (endBannerTitleText != null)
            {
                endBannerTitleText.text = "WIN - USER ABANDONED";
                endBannerTitleText.color = PlayerWinTitleColor;
                endBannerTitleText.fontSize = 26;
            }
            if (endBannerScoreText != null) endBannerScoreText.text = string.Empty;
            ApplyNetworkBannerLayout();
        }

        /// <summary>
        /// Overtime look: no box behind the timer - only the timer digits in light red
        /// with the white label ("OVERTIME" / "TIEBREAKER") right underneath.
        /// Hidden during regulation and after the match ends.
        /// </summary>
        private void StyleOvertimeVisuals()
        {
            // The rectangle behind the timer is never used anymore.
            if (timerBackground != null)
            {
                timerBackground.enabled = false;
                timerBackground.raycastTarget = false;
            }
            if (overtimeLabel != null)
            {
                overtimeLabel.text = "OVERTIME";
                overtimeLabel.alignment = TextAnchor.MiddleCenter;
                overtimeLabel.raycastTarget = false;
                StyleHudText(overtimeLabel, 13, Color.white, true, new Color(0.25f, 0.04f, 0.12f, 0.98f), 1.5f);
            }
        }

        private void ApplyOvertimeVisuals(MatchPhase phase)
        {
            bool isOvertimeOrTiebreaker = phase == MatchPhase.Overtime || phase == MatchPhase.Tiebreaker;

            if (timerBackground != null) timerBackground.enabled = false;
            if (timerText != null)
            {
                timerText.color = isOvertimeOrTiebreaker ? OvertimeTimerTextColor : Color.white;
            }
            if (overtimeLabel != null)
            {
                // Only Overtime shows the white "OVERTIME" word under the timer; in the
                // Tiebreaker only the light-red "TIEBREAK" timer text remains.
                bool showLabel = phase == MatchPhase.Overtime;
                if (showLabel) overtimeLabel.text = "OVERTIME";
                overtimeLabel.gameObject.SetActive(showLabel);
            }
        }

        /// <summary>Adds a dark outline to a HUD text and switches it to the pixel font.</summary>
        private static void StyleHudText(Text text, int fontSize, Color color, bool outline = true, Color? outlineColor = null, float outlineDistance = 1.6f)
        {
            if (text == null) return;
            Font pixel = PixelFont;
            if (pixel != null) text.font = pixel;
            text.fontStyle = FontStyle.Normal;
            text.fontSize = fontSize;
            text.color = color;
            text.resizeTextForBestFit = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            if (outline)
            {
                Outline ol = text.GetComponent<Outline>();
                if (ol == null) ol = text.gameObject.AddComponent<Outline>();
                ol.effectColor = outlineColor ?? new Color(0.02f, 0.03f, 0.09f, 0.96f);
                ol.effectDistance = new Vector2(outlineDistance, -outlineDistance);
                ol.useGraphicAlpha = true;
            }
        }

        private void StyleHud()
        {
            // Everything on the HUD switches to the pixel font except the top-right
            // control hint, which keeps the original readable font.
            Transform hudRoot = modeHintText != null
                ? modeHintText.transform.parent
                : (timerText != null && timerText.transform.parent != null ? timerText.transform.parent.parent : null);
            if (hudRoot != null && PixelFont != null)
            {
                foreach (Text txt in hudRoot.GetComponentsInChildren<Text>(true))
                {
                    if (txt == null || txt == modeHintText) continue;
                    txt.font = PixelFont;
                    txt.fontStyle = FontStyle.Normal;
                }
            }

            StyleHudText(timerText, 24, Color.white, true, null, 1.8f);
            StyleHudText(scoreText, 20, Color.white, true, null, 1.8f);
            StyleHudText(doubleElixirBadgeText, 11, Color.white, true);
            StyleHudText(elixirValueText, 10, Color.white, true, new Color(0.16f, 0.03f, 0.26f, 0.96f), 1.4f);

            // Leave button: same pillowy pack button style as the menu, light red.
            if (leaveButton != null)
            {
                Image leaveImg = leaveButton.GetComponent<Image>();
                if (leaveImg != null)
                {
                    Sprite sprite = LoadUiSprite(ref _btnRedSprite, "UI_Btn_Red");
                    if (sprite != null)
                    {
                        leaveImg.sprite = sprite;
                        leaveImg.type = Image.Type.Sliced;
                        leaveImg.color = Color.white;
                        var leaveRt = leaveButton.GetComponent<RectTransform>();
                        if (leaveRt != null && leaveRt.rect.height > 0f)
                        {
                            leaveImg.pixelsPerUnitMultiplier = 180f / leaveRt.rect.height;
                        }
                    }
                }
                Text leaveText = leaveButton.GetComponentInChildren<Text>(true);
                if (leaveText != null)
                {
                    leaveText.text = "LEAVE";
                    leaveText.alignment = TextAnchor.MiddleCenter;
                    StyleHudText(leaveText, 15, Color.white, true, new Color(0.25f, 0.04f, 0.06f, 0.98f), 1.6f);
                }
            }

            if (endBannerTitleText != null)
            {
                StyleHudText(endBannerTitleText, 42, PlayerWinTitleColor, true, new Color(0.06f, 0.04f, 0.02f, 0.98f), 2.6f);
                Shadow shadow = endBannerTitleText.GetComponent<Shadow>();
                if (shadow == null) shadow = endBannerTitleText.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.45f);
                shadow.effectDistance = new Vector2(2.5f, -3.5f);
                shadow.useGraphicAlpha = true;
            }
            if (endBannerScoreText != null)
            {
                StyleHudText(endBannerScoreText, 20, new Color(1f, 0.95f, 0.76f, 1f), true, new Color(0.06f, 0.04f, 0.02f, 0.98f), 1.9f);
            }
        }

        private void StyleEndBanner(Button backButton)
        {
            if (endBannerBackground != null)
            {
                Sprite panel = LoadUiSprite(ref _panelDarkSprite, "UI_Panel_Dark");
                if (panel != null)
                {
                    endBannerBackground.sprite = panel;
                    endBannerBackground.type = Image.Type.Sliced;
                    endBannerBackground.pixelsPerUnitMultiplier = 1.5f;
                    endBannerBackground.color = PlayerWinBannerColor;
                }
                var boxRt = endBannerBackground.transform as RectTransform;
                if (boxRt != null)
                {
                    boxRt.anchorMin = boxRt.anchorMax = new Vector2(0.5f, 0.5f);
                    boxRt.pivot = new Vector2(0.5f, 0.5f);
                    boxRt.anchoredPosition = Vector2.zero;
                    boxRt.sizeDelta = new Vector2(840f, 330f);
                }
            }
            if (endBannerTitleText != null)
            {
                var rt = (RectTransform)endBannerTitleText.transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = new Vector2(0f, 82f);
                rt.sizeDelta = new Vector2(800f, 66f);
                endBannerTitleText.alignment = TextAnchor.MiddleCenter;
            }
            if (endBannerScoreText != null)
            {
                var rt = (RectTransform)endBannerScoreText.transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = new Vector2(0f, 16f);
                rt.sizeDelta = new Vector2(700f, 36f);
                endBannerScoreText.alignment = TextAnchor.MiddleCenter;
            }
            StyleBannerButton(restartButton, "PLAY AGAIN", 18, "UI_Btn_Gold",
                new Color(0.30f, 0.13f, 0.02f, 0.98f), new Vector2(-138f, -88f), 260f, 64f, ref _btnGoldSprite);
            StyleBannerButton(backButton, "BACK TO MENU", 15, "UI_Btn_Red",
                new Color(0.30f, 0.05f, 0.07f, 0.98f), new Vector2(138f, -88f), 260f, 64f, ref _btnRedSprite);
        }

        private static void StyleBannerButton(Button button, string label, int fontSize, string spriteName, Color outlineColor, Vector2 position, float width, float height, ref Sprite cache)
        {
            if (button == null) return;
            var rt = button.transform as RectTransform;
            if (rt != null)
            {
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = position;
                rt.sizeDelta = new Vector2(width, height);
            }
            Image img = button.GetComponent<Image>();
            Sprite sprite = LoadUiSprite(ref cache, spriteName);
            if (img != null && sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                img.color = Color.white;
                img.pixelsPerUnitMultiplier = 180f / height;
            }
            Text txt = button.GetComponentInChildren<Text>(true);
            if (txt != null)
            {
                txt.text = label;
                txt.alignment = TextAnchor.MiddleCenter;
                StyleHudText(txt, fontSize, new Color(1f, 0.98f, 0.92f, 1f), true, outlineColor, 1.7f);
            }
        }

        /// <summary>
        /// Removes the dark background images behind timer/score and parks both panels in a
        /// row to the left of the Leave button (top-right corner), off the arena entirely.
        /// </summary>
        private void LayoutTopBarNextToLeave()
        {
            Transform timerPanel = timerBackground != null ? timerBackground.transform : null;
            Transform scorePanel = null;
            if (leaveButton != null && leaveButton.transform.parent != null)
            {
                Transform found = leaveButton.transform.parent.Find("ScorePanel");
                if (found != null) scorePanel = found;
            }
            if (scorePanel == null && scoreText != null) scorePanel = scoreText.transform.parent;

            if (timerBackground != null) timerBackground.enabled = false;
            if (scorePanel != null)
            {
                Image scoreBg = scorePanel.GetComponent<Image>();
                if (scoreBg != null) scoreBg.enabled = false;
            }

            // Enlarge the whole top-right cluster (timer / score / Leave) by ~30 %.
            const float uiScale = 1.3f;
            RectTransform leaveRt = leaveButton != null ? leaveButton.GetComponent<RectTransform>() : null;
            if (leaveRt != null)
            {
                // Pivot is centred: grow the button while keeping its right edge in place.
                float rightEdge = leaveRt.anchoredPosition.x + leaveRt.sizeDelta.x * 0.5f;
                float newW = leaveRt.sizeDelta.x * uiScale;
                float newH = leaveRt.sizeDelta.y * uiScale;
                leaveRt.sizeDelta = new Vector2(newW, newH);
                leaveRt.anchoredPosition = new Vector2(rightEdge - newW * 0.5f, leaveRt.anchoredPosition.y);
            }

            float leaveCentreX = leaveRt != null ? leaveRt.anchoredPosition.x : -89f;
            float leaveHalfW = leaveRt != null ? leaveRt.sizeDelta.x * 0.5f : 75f;
            float cursorRight = leaveCentreX - leaveHalfW;

            const float gap = 10f;
            PlacePanelRightOf(scorePanel, cursorRight - gap, 124f);
            if (scorePanel != null)
            {
                RectTransform sRt = scorePanel as RectTransform;
                if (sRt != null) cursorRight = sRt.anchoredPosition.x - sRt.sizeDelta.x * 0.5f;
            }
            PlacePanelRightOf(timerPanel, cursorRight - gap, 214f);
        }

        private static void PlacePanelRightOf(Transform panel, float rightEdgeX, float width)
        {
            if (!(panel is RectTransform rt)) return;
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(width, 52f);
            rt.anchoredPosition = new Vector2(rightEdgeX - width * 0.5f, -28f);
        }

        /// <summary>
        /// Elixir droplet icon (UI pack / Blender) under the timer/score row showing the
        /// current elixir multiplier (1x normal, 2x in the last minute/overtime, 3x
        /// tiebreaker). Replaces the old centre-screen 2x banner.
        /// </summary>
        private void CreateElixirMultiplierDrop()
        {
            Transform parent = scoreText != null ? scoreText.transform.parent.parent : null;
            if (parent == null) return;

            GameObject drop = new GameObject("ElixirMultiplierDrop", typeof(RectTransform));
            drop.transform.SetParent(parent, false);
            var dropRt = drop.GetComponent<RectTransform>();
            dropRt.anchorMin = new Vector2(1f, 1f);
            dropRt.anchorMax = new Vector2(1f, 1f);
            dropRt.pivot = new Vector2(0.5f, 0.5f);
            dropRt.sizeDelta = new Vector2(64f, 64f);
            // Centred under the score panel wherever LayoutTopBarNextToLeave parked it.
            var scoreRt = scoreText != null ? scoreText.transform.parent as RectTransform : null;
            float dropX = scoreRt != null ? scoreRt.anchoredPosition.x : -235f;
            float dropY = scoreRt != null
                ? scoreRt.anchoredPosition.y - scoreRt.sizeDelta.y * 0.5f - 8f - 35f
                : -97f;
            dropRt.anchoredPosition = new Vector2(dropX, dropY);

            GameObject iconGo = new GameObject("DropIcon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(drop.transform, false);
            var iRt = iconGo.GetComponent<RectTransform>();
            iRt.anchorMin = iRt.anchorMax = new Vector2(0.5f, 0.5f);
            iRt.pivot = new Vector2(0.5f, 0.5f);
            iRt.sizeDelta = new Vector2(64f, 64f);
            iRt.anchoredPosition = Vector2.zero;
            var iImg = iconGo.GetComponent<Image>();
            iImg.sprite = LoadUiSprite(ref _elixirDropSprite, "UI_Icon_ElixirDrop");
            iImg.preserveAspect = true;
            iImg.raycastTarget = false;
            iImg.color = Color.white;

            GameObject label = new GameObject("DropLabel", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(drop.transform, false);
            var lRt = label.GetComponent<RectTransform>();
            lRt.anchorMin = lRt.anchorMax = new Vector2(0.5f, 0.5f);
            lRt.pivot = new Vector2(0.5f, 0.5f);
            lRt.sizeDelta = new Vector2(64f, 22f);
            lRt.anchoredPosition = new Vector2(-2f, -6f);
            _elixirDropText = label.GetComponent<Text>();
            _elixirDropText.text = "1X";
            _elixirDropText.alignment = TextAnchor.MiddleCenter;
            _elixirDropText.raycastTarget = false;
            StyleHudText(_elixirDropText, 13, Color.white, true, new Color(0.16f, 0.03f, 0.24f, 0.98f), 1.4f);

            drop.transform.localScale = Vector3.one * 1.1f;
        }

        private void OnEnable()
        {
            if (matchManager != null)
            {
                matchManager.OnTimerChanged += HandleTimerChanged;
                matchManager.OnElixirChanged += HandleElixirChanged;
                matchManager.OnPhaseChanged += HandlePhaseChanged;
                matchManager.OnScoreChanged += HandleScoreChanged;
                matchManager.OnMatchEnded += HandleMatchEnded;
            }
        }

        private void OnDisable()
        {
            if (matchManager != null)
            {
                matchManager.OnTimerChanged -= HandleTimerChanged;
                matchManager.OnElixirChanged -= HandleElixirChanged;
                matchManager.OnPhaseChanged -= HandlePhaseChanged;
                matchManager.OnScoreChanged -= HandleScoreChanged;
                matchManager.OnMatchEnded -= HandleMatchEnded;
            }
        }

        private void Start()
        {
            if (!_isNetworkMatch && NetworkMatchController.IsNetworkMatch)
            {
                _isNetworkMatch = true;
                ApplyNetworkBannerLayout();
            }

            if (endBannerPanel != null)
            {
                endBannerPanel.SetActive(false);
            }

            if (matchManager != null)
            {
                HandlePhaseChanged(matchManager.Phase);
                HandleScoreChanged(matchManager.PlayerScore, matchManager.EnemyScore);
                HandleTimerChanged(matchManager.RemainingTime, matchManager.IsDoubleElixir);
                HandleElixirChanged(matchManager.CurrentElixirFloat, matchManager.MaxElixir, matchManager.IsDoubleElixir);
            }
        }

        private void Update()
        {
            UpdateModeHint();
        }

        private void HandlePhaseChanged(MatchPhase phase)
        {
            ApplyOvertimeVisuals(phase);
            UpdateBadge(phase, matchManager != null && matchManager.IsDoubleElixir);
        }

        private void HandleTimerChanged(float remainingSeconds, bool isDoubleElixir)
        {
            MatchPhase phase = matchManager != null ? matchManager.Phase : MatchPhase.Regulation;

            if (timerText != null)
            {
                if (phase == MatchPhase.Tiebreaker)
                {
                    timerText.text = "TIEBREAK";
                }
                else
                {
                    int totalSeconds = Mathf.CeilToInt(remainingSeconds);
                    int minutes = totalSeconds / 60;
                    int seconds = totalSeconds % 60;
                    timerText.text = $"{minutes}:{seconds:00}";
                }
            }

            UpdateBadge(phase, isDoubleElixir);
        }

        private void UpdateBadge(MatchPhase phase, bool isDoubleElixir)
        {
            // The old centre banner is gone; the pink droplet under the timer/score row
            // shows the current elixir multiplier instead (1x / 2x / 3x).
            if (_elixirDropText != null)
            {
                // Keep the last multiplier on the end-of-match banner (no downgrade to 2X/1X
                // just because the phase switched to Ended).
                if (phase == MatchPhase.Ended) return;
                bool triple = matchManager != null
                    ? matchManager.IsTripleElixir
                    : phase == MatchPhase.Tiebreaker;
                bool dbl = matchManager != null
                    ? matchManager.IsDoubleElixir
                    : isDoubleElixir;
                _elixirDropText.text = triple ? "3X" : dbl ? "2X" : "1X";
            }
        }

        private void HandleScoreChanged(int playerScore, int enemyScore)
        {
            if (scoreText != null)
            {
                scoreText.text = $"{playerScore} : {enemyScore}";
            }
        }

        private void HandleElixirChanged(float currentElixir, int maxElixir, bool isDoubleElixir)
        {
            if (elixirValueText != null)
            {
                elixirValueText.text = $"{Mathf.FloorToInt(currentElixir)} / {maxElixir}";
            }

            if (elixirFillBar != null)
            {
                elixirFillBar.fillAmount = maxElixir > 0 ? Mathf.Clamp01(currentElixir / maxElixir) : 0f;
                elixirFillBar.color = isDoubleElixir
                    ? new Color(1f, 0.35f, 0.9f)
                    : new Color(0.82f, 0.22f, 0.88f);
            }
        }

        private void HideFirstPersonOverlays()
        {
            if (firstPersonCrosshair != null) firstPersonCrosshair.SetActive(false);
            if (_fpHpBarRoot != null) _fpHpBarRoot.SetActive(false);
            if (_fpVisionTint != null) _fpVisionTint.gameObject.SetActive(false);
        }

        private void HandleMatchEnded(TeamSide? winner, int playerScore, int enemyScore)
        {
            if (_hostLeftModalShown) return;
            _matchEndedShown = true;
            HideNetworkStatus();
            // Hide first-person HUD immediately even if the match ended while possessing.
            HideFirstPersonOverlays();

            if (endBannerPanel == null) return;

            endBannerPanel.SetActive(true);
            bool isDraw = !winner.HasValue;
            bool playerWon = winner == TeamSide.Player;

            if (endBannerBackground != null)
            {
                endBannerBackground.color = isDraw
                    ? new Color(0.88f, 0.90f, 0.94f, 1f)
                    : playerWon ? PlayerWinBannerColor : EnemyWinBannerColor;
            }

            if (endBannerTitleText != null)
            {
                endBannerTitleText.text = isDraw ? "DRAW" : playerWon ? "YOU WIN" : "YOU LOST";
                endBannerTitleText.fontSize = 42;
                endBannerTitleText.color = isDraw
                    ? new Color(0.95f, 0.93f, 0.80f, 1f)
                    : playerWon ? PlayerWinTitleColor : EnemyWinTitleColor;
            }

            if (endBannerScoreText != null)
            {
                endBannerScoreText.text = $"SCORE: {playerScore} - {enemyScore}";
            }
        }

        private void CreateFpVisionTint()
        {
            Transform parent = firstPersonCrosshair != null ? firstPersonCrosshair.transform.parent : transform;
            if (parent == null) return;
            var go = new GameObject("FP_VisionTint", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            _fpVisionTint = go.GetComponent<Image>();
            _fpVisionTint.color = new Color(0.55f, 0.85f, 1f, 0f);
            _fpVisionTint.raycastTarget = false;
            if (firstPersonCrosshair != null)
            {
                go.transform.SetSiblingIndex(firstPersonCrosshair.transform.GetSiblingIndex());
            }
            go.SetActive(false);
        }

        private void UpdateFpVisionTint(ClashRoyale.Units.UnitController unit)
        {
            if (_fpVisionTint == null || unit == null) return;
            Color? tint = null;
            if (unit.IsVisuallyFrozen) tint = new Color(0.55f, 0.85f, 1f, 0.20f);
            else if (unit.IsVisuallySlowed) tint = new Color(0.78f, 0.93f, 1f, 0.13f);
            else if (unit.IsRaged) tint = new Color(0.75f, 0.2f, 0.88f, 0.18f);
            _fpVisionTint.gameObject.SetActive(tint.HasValue);
            if (tint.HasValue) _fpVisionTint.color = tint.Value;
        }

        /// <summary>Runtime-built HP bar for the possessed unit, centred above the
        /// hand cards. Created once; shown only while possessing.</summary>
        private void CreateFpHpBar()
        {
            Transform parent = firstPersonCrosshair != null ? firstPersonCrosshair.transform.parent : transform;
            if (parent == null) return;

            _fpHpBarRoot = new GameObject("FP_HpBar", typeof(RectTransform));
            _fpHpBarRoot.transform.SetParent(parent, false);
            var rootRt = _fpHpBarRoot.GetComponent<RectTransform>();
            rootRt.anchorMin = new Vector2(0.5f, 0f);
            rootRt.anchorMax = new Vector2(0.5f, 0f);
            rootRt.pivot = new Vector2(0.5f, 0.5f);
            rootRt.anchoredPosition = new Vector2(0f, 178f);
            rootRt.sizeDelta = new Vector2(_fpHpBarWidth, _fpHpBarHeight);
            var bg = _fpHpBarRoot.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.08f, 0.1f, 0.85f);
            bg.raycastTarget = false;

            // Light frame peeking out behind the dark bar.
            var frameGo = new GameObject("Frame", typeof(RectTransform), typeof(Image));
            frameGo.transform.SetParent(_fpHpBarRoot.transform, false);
            frameGo.transform.SetSiblingIndex(0);
            _fpHpFrame = frameGo.GetComponent<RectTransform>();
            _fpHpFrame.anchorMin = new Vector2(0.5f, 0.5f);
            _fpHpFrame.anchorMax = new Vector2(0.5f, 0.5f);
            _fpHpFrame.sizeDelta = new Vector2(_fpHpBarWidth + 4f, _fpHpBarHeight + 4f);
            var frameImg = frameGo.GetComponent<Image>();
            frameImg.color = new Color(1f, 1f, 1f, 0.85f);
            frameImg.raycastTarget = false;

            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(_fpHpBarRoot.transform, false);
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = new Vector2(2f, 2f);
            fillRt.offsetMax = new Vector2(-2f, -2f);
            _fpHpFill = fillGo.GetComponent<Image>();
            _fpHpFill.type = Image.Type.Filled;
            _fpHpFill.fillMethod = Image.FillMethod.Horizontal;
            _fpHpFill.fillOrigin = 0;
            // Unity's Filled image type needs a sprite; without one fillAmount is ignored
            // and the bar never updates (it stayed full forever).
            _fpHpFill.sprite = WhiteSprite;
            _fpHpFill.color = new Color(0.9f, 0.2f, 0.15f, 0.95f);
            _fpHpFill.raycastTarget = false;

            _fpHpBarRoot.SetActive(false);
        }

        /// <summary>Resize the FP HP bar (width/height in canvas units). Used to
        /// preview size variants; the chosen size becomes the default fields.</summary>
        public void SetFpHpBarSize(float width, float height)
        {
            _fpHpBarWidth = width;
            _fpHpBarHeight = height;
            if (_fpHpBarRoot != null)
            {
                _fpHpBarRoot.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            }
            if (_fpHpFrame != null) _fpHpFrame.sizeDelta = new Vector2(width + 4f, height + 4f);
        }

        private void UpdateFpHpBar(ClashRoyale.Units.UnitController unit)
        {
            if (_fpHpBarRoot != null) _fpHpBarRoot.SetActive(true);
            StickFpHpBarToCards();
            if (unit == null) return;
            float frac = unit.MaxHealth > 0f ? Mathf.Clamp01(unit.CurrentHealth / unit.MaxHealth) : 0f;
            if (_fpHpFill != null)
            {
                _fpHpFill.fillAmount = frac;
                _fpHpFill.color = new Color(0.9f, 0.2f, 0.15f, 0.95f);
            }
        }

        /// <summary>One-time placement: stick the bar's bottom edge onto the top edge
        /// of the hand cards (no floating gap). Falls back to the placeholder
        /// position until the hand layout is available.</summary>
        private void StickFpHpBarToCards()
        {
            if (_fpHpAnchoredToCards || _fpHpBarRoot == null) return;
            var handUi = FindAnyObjectByType<CardHandUI>();
            if (handUi == null) return;
            var slotsField = typeof(CardHandUI).GetField("slots",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var slots = slotsField != null ? slotsField.GetValue(handUi) as System.Array : null;
            if (slots == null || slots.Length == 0) return;
            var slotObj = slots.GetValue(0);
            var button = slotObj != null
                ? slotObj.GetType().GetField("button")?.GetValue(slotObj) as Component
                : null;
            var cardRt = button != null ? button.GetComponent<RectTransform>() : null;
            if (cardRt == null) return;

            // Anchor to the black hand panel ("BottomTray"), not the cards
            // themselves: the white frame must not touch the panel.
            RectTransform anchorRt = cardRt;
            for (Transform node = cardRt.parent; node != null; node = node.parent)
            {
                if (node.name == "BottomTray") { anchorRt = node as RectTransform; break; }
            }

            var corners = new Vector3[4];
            anchorRt.GetWorldCorners(corners);
            float topY = corners[0].y;
            float centerX = corners[0].x;
            for (int i = 1; i < corners.Length; i++)
            {
                topY = Mathf.Max(topY, corners[i].y);
                centerX += corners[i].x;
            }
            centerX /= corners.Length;

            var parentRt = _fpHpBarRoot.transform.parent as RectTransform;
            if (parentRt == null) return;
            Vector2 screenPt = RectTransformUtility.WorldToScreenPoint(null, new Vector3(centerX, topY, 0f));
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRt, screenPt, null, out Vector2 localTop)) return;
            var barRt = _fpHpBarRoot.GetComponent<RectTransform>();
            // Local point origin is the parent pivot (centre); convert to the
            // bottom-centre anchor space, then lift by half the bar height plus
            // the frame overhang (2px) plus a 2px gap, so the white frame's bottom
            // edge floats 2px above the black panel - touching nothing.
            barRt.anchoredPosition = new Vector2(
                barRt.anchoredPosition.x,
                localTop.y + parentRt.rect.height * 0.5f + _fpHpBarHeight * 0.5f + 4f);
            _fpHpAnchoredToCards = true;
        }

        private void UpdateModeHint()
        {
            if (_hostLeftModalShown)
            {
                HideFirstPersonOverlays();
                if (modeHintText != null) modeHintText.text = string.Empty;
                return;
            }

            if (matchManager != null && matchManager.Phase == MatchPhase.Ended)
            {
                // Match over: also clear first-person overlays. This early return used to
                // skip the hide calls below, leaving the crosshair, FP HP bar and vision
                // tint on screen over the end banner when the match ended mid-possession.
                HideFirstPersonOverlays();
                if (modeHintText != null) modeHintText.text = "Match Over";
                return;
            }

            if (modeHintText == null) return;

            if (firstPersonCrosshair != null)
            {
                bool possessing = possessionController != null && possessionController.IsPossessing;
                firstPersonCrosshair.SetActive(possessing);
                if (possessing)
                {
                    // Green = a valid target is under the crosshair and LMB will fire
                    // (ranged troops are gated on exactly this); white otherwise.
                    if (_crosshairImages == null)
                    {
                        _crosshairImages = firstPersonCrosshair.GetComponentsInChildren<Image>(true);
                    }
                    bool onTarget = possessionController.PossessedUnit != null
                        && possessionController.PossessedUnit.IsManualTargetUnderCrosshair();
                    Color crosshairColor = onTarget
                        ? new Color(0.25f, 1f, 0.35f, 0.95f)
                        : new Color(1f, 1f, 1f, 0.9f);
                    foreach (Image img in _crosshairImages)
                    {
                        if (img != null) img.color = crosshairColor;
                    }
                }
            }

            if (_fpHpBarRoot != null) _fpHpBarRoot.SetActive(false);
            if (_fpVisionTint != null) _fpVisionTint.gameObject.SetActive(false);

            if (possessionController != null && possessionController.IsPossessing)
            {
                var unit = possessionController.PossessedUnit;
                modeHintText.text = $"FIRST PERSON ({unit.Stats.unitName}) | WASD = Move | Mouse = Look | LMB = Attack | RMB / ESC = Detach";
                UpdateFpHpBar(unit);
                UpdateFpVisionTint(unit);
            }
            else if (possessionController != null && possessionController.HasSelectedUnit)
            {
                var unit = possessionController.SelectedUnit;
                modeHintText.text = $"UNIT SELECTED ({unit.Stats.unitName}) | Press [E] to Take Control | RMB = Cancel";
            }
            else if (deckManager != null && deckManager.HasSelection)
            {
                var card = deckManager.SelectedCard;
                if (_isNetworkMatch)
                {
                    modeHintText.text = $"SELECTED CARD: {card.unitName} ({card.elixirCost} Elixir) | LMB = Deploy | RMB / ESC = Cancel";
                }
                else
                {
                    modeHintText.text = card.category == ClashRoyale.Units.CardCategory.Troop
                        ? $"SELECTED CARD: {card.unitName} ({card.elixirCost} Elixir) | LMB = Deploy | RMB = Deploy + take control | ESC = Cancel"
                        : $"SELECTED CARD: {card.unitName} ({card.elixirCost} Elixir) | LMB on your half = Deploy | RMB / ESC = Cancel";
                }
            }
            else
            {
                modeHintText.text = _isNetworkMatch
                    ? "Select a card below (Click / 1-4) to deploy"
                    : "Select a card below (Click / 1-4) to deploy | Click a blue unit or hover + [E] to control";
            }
        }

        private static void RestartMatch()
        {
            if (NetworkMatchController.IsNetworkMatch) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        private static void ReturnToMenu()
        {
            // Single-player "Back to Menu" lands on the level select; PvP returns to the
            // main menu root and closes the network session first.
            bool networkMatch = NetworkMatchController.IsNetworkMatch;
            if (networkMatch && NetworkSessionManager.Instance != null)
            {
                NetworkSessionManager.Instance.LeaveSession();
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Time.timeScale = 1f;
            GameSession.OpenLevelsOnMenuLoad = !networkMatch;
            SceneManager.LoadScene("MainMenu");
        }

        private static void LeaveToLevels()
        {
            bool networkMatch = NetworkMatchController.IsNetworkMatch;
            if (networkMatch && NetworkSessionManager.Instance != null)
            {
                NetworkSessionManager.Instance.LeaveSession();
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Time.timeScale = 1f;
            GameSession.OpenLevelsOnMenuLoad = !networkMatch;
            SceneManager.LoadScene("MainMenu");
        }
    }
}
