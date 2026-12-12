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

        public void ShowMain()
        {
            if (mainPanel != null) mainPanel.SetActive(true);
            if (levelsPanel != null) levelsPanel.SetActive(false);
        }

        public void ShowLevels()
        {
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
