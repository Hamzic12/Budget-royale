using ClashRoyale.Core;
using ClashRoyale.Grid;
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

        private static readonly Color RegulationTimerColor = new Color(0.05f, 0.08f, 0.14f, 0.88f);
        private static readonly Color OvertimeTimerColor = new Color(0.76f, 0.10f, 0.12f, 0.95f);
        private static readonly Color PlayerWinBannerColor = new Color(0.10f, 0.36f, 0.86f, 0.94f);
        private static readonly Color EnemyWinBannerColor = new Color(0.82f, 0.14f, 0.16f, 0.94f);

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
            if (doubleElixirBadge != null) doubleElixirBadge.SetActive(false);

            if (restartButton != null)
            {
                restartButton.onClick.AddListener(RestartMatch);
                Text restartText = restartButton.GetComponentInChildren<Text>(true);
                if (restartText != null) restartText.text = "Play Again";

                if (menuButton == null)
                {
                    // The banner only authors one button - clone it beside the restart
                    // button as "Back to Menu", both centred inside the banner area.
                    GameObject clone = Instantiate(restartButton.gameObject, restartButton.transform.parent);
                    clone.name = "BackToMenuButton";
                    var cloneRt = clone.GetComponent<RectTransform>();
                    var restartRt = restartButton.GetComponent<RectTransform>();
                    if (cloneRt != null && restartRt != null)
                    {
                        float step = restartRt.sizeDelta.x + 16f;
                        restartRt.anchoredPosition -= new Vector2(step * 0.5f, 0f);
                        cloneRt.anchoredPosition = restartRt.anchoredPosition + new Vector2(step, 0f);
                    }
                    Text cloneText = clone.GetComponentInChildren<Text>(true);
                    if (cloneText != null) cloneText.text = "Back to Menu";
                    Button backButton = clone.GetComponent<Button>();
                    if (backButton != null)
                    {
                        backButton.onClick.RemoveAllListeners();
                        backButton.onClick.AddListener(ReturnToMenu);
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
            if (timerText != null) timerText.fontSize = Mathf.RoundToInt(timerText.fontSize * uiScale);
            if (scoreText != null) scoreText.fontSize = Mathf.RoundToInt(scoreText.fontSize * uiScale);

            RectTransform leaveRt = leaveButton != null ? leaveButton.GetComponent<RectTransform>() : null;
            if (leaveRt != null)
            {
                // Pivot is centred: grow the button while keeping its right edge in place.
                float rightEdge = leaveRt.anchoredPosition.x + leaveRt.sizeDelta.x * 0.5f;
                float newW = leaveRt.sizeDelta.x * uiScale;
                float newH = leaveRt.sizeDelta.y * uiScale;
                leaveRt.sizeDelta = new Vector2(newW, newH);
                leaveRt.anchoredPosition = new Vector2(rightEdge - newW * 0.5f, leaveRt.anchoredPosition.y);
                Text leaveText = leaveButton.GetComponentInChildren<Text>(true);
                if (leaveText != null) leaveText.fontSize = Mathf.RoundToInt(leaveText.fontSize * uiScale);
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
        /// Pink elixir droplet under the timer/score row showing the current elixir
        /// multiplier (1x normal, 2x in the last minute/overtime, 3x tiebreaker). Replaces
        /// the old centre-screen 2x banner.
        /// </summary>
        private void CreateElixirMultiplierDrop()
        {
            Transform parent = scoreText != null ? scoreText.transform.parent.parent : null;
            if (parent == null) return;

            Font font = scoreText != null ? scoreText.font : null;

            GameObject drop = new GameObject("ElixirMultiplierDrop", typeof(RectTransform));
            drop.transform.SetParent(parent, false);
            var dropRt = drop.GetComponent<RectTransform>();
            dropRt.anchorMin = new Vector2(1f, 1f);
            dropRt.anchorMax = new Vector2(1f, 1f);
            dropRt.pivot = new Vector2(0.5f, 0.5f);
            dropRt.sizeDelta = new Vector2(70f, 55f);
            // Centred under the score panel wherever LayoutTopBarNextToLeave parked it.
            var scoreRt = scoreText != null ? scoreText.transform.parent as RectTransform : null;
            float dropX = scoreRt != null ? scoreRt.anchoredPosition.x : -235f;
            float dropY = scoreRt != null
                ? scoreRt.anchoredPosition.y - scoreRt.sizeDelta.y * 0.5f - 8f - 31f
                : -93f;
            dropRt.anchoredPosition = new Vector2(dropX, dropY);

            // Pink droplet: rotated square (diamond) with a little tip on top.
            GameObject diamond = new GameObject("DropBody", typeof(RectTransform), typeof(Image));
            diamond.transform.SetParent(drop.transform, false);
            var dRt = diamond.GetComponent<RectTransform>();
            dRt.anchorMin = new Vector2(0.5f, 0.5f);
            dRt.anchorMax = new Vector2(0.5f, 0.5f);
            dRt.pivot = new Vector2(0.5f, 0.5f);
            dRt.sizeDelta = new Vector2(33f, 33f);
            dRt.anchoredPosition = new Vector2(0f, -5f);
            dRt.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var dImg = diamond.GetComponent<Image>();
            dImg.color = new Color(0.95f, 0.30f, 0.75f, 0.95f);
            dImg.raycastTarget = false;

            GameObject tip = new GameObject("DropTip", typeof(RectTransform), typeof(Image));
            tip.transform.SetParent(drop.transform, false);
            var tRt = tip.GetComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0.5f, 0.5f);
            tRt.anchorMax = new Vector2(0.5f, 0.5f);
            tRt.pivot = new Vector2(0.5f, 0.5f);
            tRt.sizeDelta = new Vector2(14f, 14f);
            tRt.anchoredPosition = new Vector2(0f, 13f);
            tRt.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var tImg = tip.GetComponent<Image>();
            tImg.color = new Color(0.95f, 0.30f, 0.75f, 0.95f);
            tImg.raycastTarget = false;

            GameObject label = new GameObject("DropLabel", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(drop.transform, false);
            var lRt = label.GetComponent<RectTransform>();
            lRt.anchorMin = new Vector2(0.5f, 0.5f);
            lRt.anchorMax = new Vector2(0.5f, 0.5f);
            lRt.pivot = new Vector2(0.5f, 0.5f);
            lRt.sizeDelta = new Vector2(70f, 35f);
            lRt.anchoredPosition = new Vector2(0f, -5f);
            _elixirDropText = label.GetComponent<Text>();
            _elixirDropText.font = font;
            _elixirDropText.fontSize = 25;
            _elixirDropText.fontStyle = FontStyle.Bold;
            _elixirDropText.alignment = TextAnchor.MiddleCenter;
            _elixirDropText.color = Color.white;
            _elixirDropText.raycastTarget = false;
            _elixirDropText.text = "1x";

            // Whole droplet (body, tip and label) 12% bigger.
            drop.transform.localScale = Vector3.one * 1.12f;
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
            bool isOvertimeOrTiebreaker = phase == MatchPhase.Overtime || phase == MatchPhase.Tiebreaker;

            if (timerBackground != null)
            {
                timerBackground.color = isOvertimeOrTiebreaker ? OvertimeTimerColor : RegulationTimerColor;
            }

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
            // shows the current elixir multiplier instead (1x / 2x / 3x tiebreaker).
            if (_elixirDropText != null)
            {
                _elixirDropText.text = phase == MatchPhase.Tiebreaker ? "3x" : isDoubleElixir ? "2x" : "1x";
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

        private void HandleMatchEnded(TeamSide winner, int playerScore, int enemyScore)
        {
            if (endBannerPanel == null) return;

            endBannerPanel.SetActive(true);
            bool playerWon = winner == TeamSide.Player;

            if (endBannerBackground != null)
            {
                endBannerBackground.color = playerWon ? PlayerWinBannerColor : EnemyWinBannerColor;
            }

            if (endBannerTitleText != null)
            {
                endBannerTitleText.text = playerWon ? "You win" : "You lost";
            }

            if (endBannerScoreText != null)
            {
                endBannerScoreText.text = $"Score: {playerScore} - {enemyScore}";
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
            if (modeHintText == null) return;

            if (matchManager != null && matchManager.Phase == MatchPhase.Ended)
            {
                modeHintText.text = "Match Over";
                return;
            }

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
                modeHintText.text = $"FIRST PERSON ({unit.Stats.unitName}) | WASD = Move | Mouse = Look | Wheel = Zoom | LMB = Attack | RMB / ESC = Detach";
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
                modeHintText.text = card.category == ClashRoyale.Units.CardCategory.Troop
                    ? $"SELECTED CARD: {card.unitName} ({card.elixirCost} Elixir) | LMB = Deploy | RMB = Deploy + take control | ESC = Cancel"
                    : $"SELECTED CARD: {card.unitName} ({card.elixirCost} Elixir) | LMB on your half = Deploy | RMB / ESC = Cancel";
            }
            else
            {
                modeHintText.text = "Select a card below (Click / 1-4) to deploy | Click a blue unit -> [E] to control";
            }
        }

        private static void RestartMatch()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        private static void ReturnToMenu()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Time.timeScale = 1f;
            GameSession.OpenLevelsOnMenuLoad = false;
            SceneManager.LoadScene("MainMenu");
        }

        private static void LeaveToLevels()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Time.timeScale = 1f;
            GameSession.OpenLevelsOnMenuLoad = true;
            SceneManager.LoadScene("MainMenu");
        }
    }
}
