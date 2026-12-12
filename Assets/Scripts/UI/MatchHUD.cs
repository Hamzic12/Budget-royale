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

        private static readonly Color RegulationTimerColor = new Color(0.05f, 0.08f, 0.14f, 0.88f);
        private static readonly Color OvertimeTimerColor = new Color(0.76f, 0.10f, 0.12f, 0.95f);
        private static readonly Color PlayerWinBannerColor = new Color(0.10f, 0.36f, 0.86f, 0.94f);
        private static readonly Color EnemyWinBannerColor = new Color(0.82f, 0.14f, 0.16f, 0.94f);

        private void Awake()
        {
            if (matchManager == null) matchManager = FindAnyObjectByType<MatchManager>();
            if (possessionController == null) possessionController = FindAnyObjectByType<PossessionController>();
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();

            if (restartButton != null)
            {
                restartButton.onClick.AddListener(RestartMatch);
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
            if (doubleElixirBadge == null) return;

            if (phase == MatchPhase.Tiebreaker)
            {
                doubleElixirBadge.SetActive(true);
                if (doubleElixirBadgeText != null) doubleElixirBadgeText.text = "TIEBREAKER!";
            }
            else if (phase == MatchPhase.Overtime)
            {
                doubleElixirBadge.SetActive(true);
                if (doubleElixirBadgeText != null) doubleElixirBadgeText.text = "OVERTIME - SUDDEN DEATH!";
            }
            else if (isDoubleElixir)
            {
                doubleElixirBadge.SetActive(true);
                if (doubleElixirBadgeText != null) doubleElixirBadgeText.text = "2x ELIXIR!";
            }
            else
            {
                doubleElixirBadge.SetActive(false);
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
                firstPersonCrosshair.SetActive(possessionController != null && possessionController.IsPossessing);
            }

            if (possessionController != null && possessionController.IsPossessing)
            {
                var unit = possessionController.PossessedUnit;
                modeHintText.text = $"FIRST PERSON ({unit.Stats.unitName} | {Mathf.CeilToInt(unit.CurrentHealth)}/{Mathf.CeilToInt(unit.MaxHealth)} HP) | WASD = Move | Mouse = Look | LMB = Attack | RMB / ESC = Detach";
            }
            else if (possessionController != null && possessionController.HasSelectedUnit)
            {
                var unit = possessionController.SelectedUnit;
                modeHintText.text = $"UNIT SELECTED ({unit.Stats.unitName}) | Press [E] to Take Control | RMB = Cancel";
            }
            else if (deckManager != null && deckManager.HasSelection)
            {
                var card = deckManager.SelectedCard;
                modeHintText.text = $"SELECTED CARD: {card.unitName} ({card.elixirCost} Elixir) | LMB on your half = Deploy | RMB / ESC = Cancel";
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
