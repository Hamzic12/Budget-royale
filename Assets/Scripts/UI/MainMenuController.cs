using System.Collections.Generic;
using ClashRoyale.Core;
using ClashRoyale.Units;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ClashRoyale.UI
{
    /// <summary>
    /// Controls the Budget Royale main menu, Levels page (3 levels + bottom-right card Deck Builder button), and Exit.
    /// </summary>
    public class MainMenuController : MonoBehaviour
    {
        [Header("Panels")]
        [SerializeField] private GameObject mainPanel;
        [SerializeField] private GameObject levelsPanel;

        [Header("Main Menu Buttons")]
        [SerializeField] private Button startButton;
        [SerializeField] private Button exitButton;

        [Header("Multiplayer")]
        [SerializeField] private Button multiplayerButton;
        [SerializeField] private LobbyUIController lobbyController;

        [Header("Settings (authored in scene)")]
        [SerializeField] private Button settingsButton;
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private Slider sensitivitySlider;
        [SerializeField] private Text sensitivityValueText;
        [SerializeField] private Button displayWindowedButton;
        [SerializeField] private Button displayFullscreenButton;
        [SerializeField] private Button displayFullscreenWindowedButton;

        [Header("Levels Page")]
        [SerializeField] private LevelData level1Data;
        [SerializeField] private LevelData level2Data;
        [SerializeField] private LevelData level3Data;
        [SerializeField] private Button level1Button;
        [SerializeField] private Button level2Button;
        [SerializeField] private Button level3Button;
        [SerializeField] private Button levelsBackButton;

        [Header("Deck Builder (Levels Page Card Button)")]
        [SerializeField] private Button levelsDeckCardButton;
        [SerializeField] private Text levelsDeckCardAvgText;
        [SerializeField] private DeckBuilderUI deckBuilderUI;

        private void Awake()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Time.timeScale = 1f;

            if (startButton != null) startButton.onClick.AddListener(ShowLevels);
            if (exitButton != null) exitButton.onClick.AddListener(QuitGame);
            if (settingsButton != null) settingsButton.onClick.AddListener(OpenSettings);
            if (multiplayerButton != null) multiplayerButton.onClick.AddListener(OpenMultiplayerLobby);

            // Settings panel + slider are authored in the scene; just wire the slider
            // and start hidden.
            if (sensitivitySlider != null)
            {
                sensitivitySlider.minValue = 0.25f;
                sensitivitySlider.maxValue = 3f;
                sensitivitySlider.value = GameSettings.MouseSensitivityMultiplier;
                sensitivitySlider.onValueChanged.AddListener(OnSensitivityChanged);
            }
            if (displayWindowedButton != null)
                displayWindowedButton.onClick.AddListener(() => SetDisplayMode(GameDisplayMode.Windowed));
            if (displayFullscreenButton != null)
                displayFullscreenButton.onClick.AddListener(() => SetDisplayMode(GameDisplayMode.Fullscreen));
            if (displayFullscreenWindowedButton != null)
                displayFullscreenWindowedButton.onClick.AddListener(() => SetDisplayMode(GameDisplayMode.FullscreenWindowed));
            if (settingsPanel != null) settingsPanel.SetActive(false);
            RefreshSensitivityLabel();
            RefreshDisplayModeButtons();
            if (levelsBackButton != null) levelsBackButton.onClick.AddListener(ShowMain);
            if (levelsDeckCardButton != null) levelsDeckCardButton.onClick.AddListener(OpenDeckBuilder);

            if (level1Button != null) level1Button.onClick.AddListener(() => LaunchLevel(level1Data));
            if (level2Button != null) level2Button.onClick.AddListener(() => LaunchLevel(level2Data));
            if (level3Button != null) level3Button.onClick.AddListener(() => LaunchLevel(level3Data));

            if (GameSession.OpenLevelsOnMenuLoad)
            {
                GameSession.OpenLevelsOnMenuLoad = false;
                ShowLevels();
            }
            else
            {
                ShowMain();
            }
        }

        private void Update()
        {
            UpdateDeckCardSummary();
        }

        private void OnSensitivityChanged(float value)
        {
            GameSettings.MouseSensitivityMultiplier = value;
            RefreshSensitivityLabel();
        }

        private void RefreshSensitivityLabel()
        {
            if (sensitivityValueText != null)
                sensitivityValueText.text = GameSettings.MouseSensitivityMultiplier.ToString("F2") + "x";
        }

        private void SetDisplayMode(GameDisplayMode mode)
        {
            GameSettings.DisplayMode = mode;
            GameSettings.ApplyDisplayMode();
            RefreshDisplayModeButtons();
        }

        private void RefreshDisplayModeButtons()
        {
            GameDisplayMode mode = GameSettings.DisplayMode;
            StyleDisplayButton(displayWindowedButton, mode == GameDisplayMode.Windowed);
            StyleDisplayButton(displayFullscreenButton, mode == GameDisplayMode.Fullscreen);
            StyleDisplayButton(displayFullscreenWindowedButton, mode == GameDisplayMode.FullscreenWindowed);
        }

        private static void StyleDisplayButton(Button button, bool selected)
        {
            if (button == null) return;
            Image image = button.targetGraphic as Image;
            if (image == null) image = button.GetComponent<Image>();
            if (image != null)
                image.color = selected ? new Color(0.35f, 0.75f, 1f, 1f) : new Color(0.10f, 0.22f, 0.42f, 1f);
            Text label = button.GetComponentInChildren<Text>(true);
            if (label != null)
                label.color = selected ? new Color(0.03f, 0.06f, 0.14f, 1f) : new Color(1f, 0.941f, 0.910f, 1f);
        }

        public void OpenSettings()
        {
            if (settingsPanel != null)
            {
                settingsPanel.SetActive(true);
                if (sensitivitySlider != null)
                    sensitivitySlider.value = GameSettings.MouseSensitivityMultiplier;
                RefreshSensitivityLabel();
                RefreshDisplayModeButtons();
            }
        }

        public void CloseSettings()
        {
            if (settingsPanel != null) settingsPanel.SetActive(false);
        }

        public void OpenMultiplayerLobby()
        {
            if (lobbyController != null) lobbyController.Open();
        }

        public void ShowMain()
        {
            if (lobbyController != null) lobbyController.Close();
            if (mainPanel != null) mainPanel.SetActive(true);
            if (levelsPanel != null) levelsPanel.SetActive(false);
            CloseSettings();
        }

        public void ShowLevels()
        {
            if (lobbyController != null) lobbyController.Close();
            if (mainPanel != null) mainPanel.SetActive(false);
            if (levelsPanel != null) levelsPanel.SetActive(true);
            UpdateDeckCardSummary();
        }

        public void OpenDeckBuilder()
        {
            if (deckBuilderUI != null)
            {
                deckBuilderUI.Open();
            }
        }

        private void UpdateDeckCardSummary()
        {
            if (levelsDeckCardAvgText == null) return;

            List<UnitStats> active = GameSession.ActiveDeck;
            if (active == null || active.Count == 0)
            {
                active = level1Data != null ? level1Data.playerDeck : null;
            }

            if (active != null && active.Count > 0)
            {
                int sum = 0;
                for (int i = 0; i < active.Count; i++)
                {
                    if (active[i] != null) sum += active[i].elixirCost;
                }
                levelsDeckCardAvgText.text = $"{(sum / (float)active.Count):F1}";
            }
        }

        public void LaunchLevel(LevelData level)
        {
            GameSession.CurrentLevel = level;
            if ((GameSession.ActiveDeck == null || GameSession.ActiveDeck.Count != 8) && level != null && level.playerDeck.Count == 8)
            {
                GameSession.ActiveDeck = new List<UnitStats>(level.playerDeck);
            }

            string sceneName = level != null && !string.IsNullOrEmpty(level.arenaSceneName)
                ? level.arenaSceneName
                : "SampleScene";
            SceneManager.LoadScene(sceneName);
        }

        public static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
