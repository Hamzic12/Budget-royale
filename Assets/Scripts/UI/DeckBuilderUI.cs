using System;
using System.Collections.Generic;
using ClashRoyale.Core;
using ClashRoyale.Player;
using ClashRoyale.Units;
using UnityEngine;
using UnityEngine.UI;

namespace ClashRoyale.UI
{
    /// <summary>
    /// Reusable Deck Builder overlay (works both in MainMenu and mid-match with Time.timeScale pause).
    /// Supports 3 presets ("Hog 2.6", "Classic LogBait", "Mid-Ladder MK"), Custom Deck, and 8/8 validation.
    /// </summary>
    public class DeckBuilderUI : MonoBehaviour
    {
        [Header("Data & Controllers")]
        [SerializeField] private CardDatabase cardDatabase;
        [SerializeField] private CardDeckManager deckManager;
        [SerializeField] private PossessionController possessionController;

        [Header("UI References")]
        [SerializeField] private GameObject windowRoot;
        [SerializeField] private Button presetHogButton;
        [SerializeField] private Button presetLogBaitButton;
        [SerializeField] private Button presetMidLadderButton;
        [SerializeField] private Button customDeckButton;
        [SerializeField] private Text activeDeckHeaderText;
        [SerializeField] private Text averageElixirText;
        [SerializeField] private Transform activeDeckContainer;
        [SerializeField] private Transform catalogContainer;
        [SerializeField] private Button confirmButton;
        [SerializeField] private Button cancelButton;

        [Header("Styling")]
        [SerializeField] private Sprite cardSprite;

        private readonly List<UnitStats> _workingDeck = new List<UnitStats>();
        // Catalog filter/sort: category filter (null = all) and elixir sort direction.
        private CardCategory? _categoryFilter;
        private bool _sortAscending = true;
        private Text _costFilterText;
        private Text _sortText;
        private Font _uiFont;
        private bool _pausedGame;
        private float _previousTimeScale = 1f;

        public bool IsOpen => windowRoot != null && windowRoot.activeSelf;

        private void Awake()
        {
            _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();
            if (possessionController == null) possessionController = FindAnyObjectByType<PossessionController>();

            if (cardDatabase != null && GameSession.Database == null)
            {
                GameSession.Database = cardDatabase;
            }
            else if (cardDatabase == null && GameSession.Database != null)
            {
                cardDatabase = GameSession.Database;
            }

            if (presetHogButton != null) presetHogButton.onClick.AddListener(() => LoadPreset("Hog 2.6"));
            if (presetLogBaitButton != null) presetLogBaitButton.onClick.AddListener(() => LoadPreset("Classic LogBait"));
            if (presetMidLadderButton != null) presetMidLadderButton.onClick.AddListener(() => LoadPreset("Mid-Ladder MK"));
            if (customDeckButton != null) customDeckButton.onClick.AddListener(LoadCustomDeck);
            if (confirmButton != null) confirmButton.onClick.AddListener(ConfirmAndClose);
            if (cancelButton != null) cancelButton.onClick.AddListener(CloseWithoutSaving);

            if (windowRoot != null)
            {
                windowRoot.SetActive(false);
            }

            CreateCatalogFilterControls();
        }

        /// <summary>
        /// Runtime-built controls next to the catalog header: a type filter button
        /// (cycles All -> Troop -> Spell -> Building) and a cost sort toggle whose
        /// arrow flips between ascending and descending elixir cost.
        /// </summary>
        private void CreateCatalogFilterControls()
        {
            Transform panel = windowRoot != null ? windowRoot.transform.Find("Panel") : null;
            if (panel == null) return;

            CreateCatalogButton(panel, new Vector2(185f, -222f), new Vector2(150f, 28f), CycleCostFilter, out _costFilterText);
            CreateCatalogButton(panel, new Vector2(345f, -222f), new Vector2(120f, 28f), ToggleSortDirection, out _sortText);
            UpdateFilterLabels();
        }

        private void CreateCatalogButton(Transform parent, Vector2 anchoredPos, Vector2 size, Action onClick, out Text label)
        {
            GameObject go = new GameObject("CatalogFilterButton", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            Image img = go.GetComponent<Image>();
            img.color = new Color(0.16f, 0.2f, 0.3f, 1f);
            Button btn = go.GetComponent<Button>();
            btn.onClick.AddListener(() => onClick());
            label = null;
            AddLabel(go.transform, "", 13, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
            label = go.GetComponentInChildren<Text>();
        }

        private void CycleCostFilter()
        {
            var steps = new CardCategory?[] { null, CardCategory.Troop, CardCategory.Spell, CardCategory.Building };
            int idx = System.Array.IndexOf(steps, _categoryFilter);
            _categoryFilter = steps[(idx + 1) % steps.Length];
            UpdateFilterLabels();
            RefreshUI();
        }

        private void ToggleSortDirection()
        {
            _sortAscending = !_sortAscending;
            UpdateFilterLabels();
            RefreshUI();
        }

        private void UpdateFilterLabels()
        {
            if (_costFilterText != null)
            {
                _costFilterText.text = !_categoryFilter.HasValue ? "Type: All" : $"Type: {_categoryFilter.Value}";
            }
            if (_sortText != null)
            {
                _sortText.text = _sortAscending ? "Cost: ^" : "Cost: v";
            }
        }

        public void Open()
        {
            if (windowRoot == null) return;

            if (possessionController != null && possessionController.IsPossessing)
            {
                possessionController.ReleasePossession();
            }

            // Pause gameplay when opened inside a match
            if (deckManager != null)
            {
                _previousTimeScale = Time.timeScale;
                Time.timeScale = 0f;
                _pausedGame = true;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            LoadInitialWorkingDeck();
            windowRoot.SetActive(true);
            RefreshUI();
        }

        private void LoadInitialWorkingDeck()
        {
            _workingDeck.Clear();

            if (GameSession.ActiveDeck != null && GameSession.ActiveDeck.Count > 0)
            {
                _workingDeck.AddRange(GameSession.ActiveDeck);
            }
            else if (deckManager != null)
            {
                // Pull from current level / CardDeckManager if active
                var preset = cardDatabase != null ? cardDatabase.GetPreset("Hog 2.6") : null;
                if (preset != null) _workingDeck.AddRange(preset.cards);
            }
            else if (cardDatabase != null && cardDatabase.presets.Count > 0)
            {
                _workingDeck.AddRange(cardDatabase.presets[0].cards);
            }
        }

        public void LoadPreset(string presetName)
        {
            if (cardDatabase == null) return;
            DeckPreset preset = cardDatabase.GetPreset(presetName);
            if (preset == null) return;

            _workingDeck.Clear();
            _workingDeck.AddRange(preset.cards);
            RefreshUI();
        }

        public void LoadCustomDeck()
        {
            _workingDeck.Clear();
            if (GameSession.CustomDeck != null && GameSession.CustomDeck.Count > 0)
            {
                _workingDeck.AddRange(GameSession.CustomDeck);
            }
            RefreshUI();
        }

        private void OnActiveCardClicked(UnitStats card)
        {
            if (_workingDeck.Remove(card))
            {
                GameSession.CustomDeck = new List<UnitStats>(_workingDeck);
                RefreshUI();
            }
        }

        private void OnCatalogCardClicked(UnitStats card)
        {
            if (card == null || _workingDeck.Count >= 8 || _workingDeck.Contains(card)) return;

            _workingDeck.Add(card);
            GameSession.CustomDeck = new List<UnitStats>(_workingDeck);
            RefreshUI();
        }

        public void ConfirmAndClose()
        {
            if (_workingDeck.Count != 8) return;

            GameSession.ActiveDeck = new List<UnitStats>(_workingDeck);
            GameSession.CustomDeck = new List<UnitStats>(_workingDeck);

            if (deckManager != null)
            {
                deckManager.ApplyNewDeck(_workingDeck);
            }

            CloseInternal();
        }

        public void CloseWithoutSaving()
        {
            CloseInternal();
        }

        private void CloseInternal()
        {
            if (windowRoot != null)
            {
                windowRoot.SetActive(false);
            }

            if (_pausedGame)
            {
                Time.timeScale = _previousTimeScale > 0f ? _previousTimeScale : 1f;
                _pausedGame = false;
            }
        }

        public void RefreshUI()
        {
            if (activeDeckHeaderText != null)
            {
                activeDeckHeaderText.text = $"Active Deck ({_workingDeck.Count}/8)";
            }

            if (averageElixirText != null)
            {
                float avg = 0f;
                if (_workingDeck.Count > 0)
                {
                    int sum = 0;
                    for (int i = 0; i < _workingDeck.Count; i++) sum += _workingDeck[i].elixirCost;
                    avg = sum / (float)_workingDeck.Count;
                }
                averageElixirText.text = $"Average Elixir Cost: {avg:F1}";
            }

            if (confirmButton != null)
            {
                confirmButton.interactable = _workingDeck.Count == 8;
                Image btnImg = confirmButton.GetComponent<Image>();
                if (btnImg != null)
                {
                    btnImg.color = _workingDeck.Count == 8
                        ? new Color(0.18f, 0.62f, 0.28f, 1f)
                        : new Color(0.28f, 0.30f, 0.36f, 0.85f);
                }
            }

            RebuildCardList(activeDeckContainer, _workingDeck, true);
            if (cardDatabase != null)
            {
                // Catalog filtered by category and sorted by elixir cost in the chosen direction.
                var catalog = new List<UnitStats>();
                foreach (UnitStats card in cardDatabase.allCards)
                {
                    if (card == null) continue;
                    if (_categoryFilter.HasValue && card.category != _categoryFilter.Value) continue;
                    catalog.Add(card);
                }
                catalog.Sort((a, b) =>
                {
                    int byCost = _sortAscending
                        ? a.elixirCost.CompareTo(b.elixirCost)
                        : b.elixirCost.CompareTo(a.elixirCost);
                    return byCost != 0 ? byCost : string.Compare(a.unitName, b.unitName, StringComparison.Ordinal);
                });
                RebuildCardList(catalogContainer, catalog, false);
            }
        }

        private void RebuildCardList(Transform container, List<UnitStats> source, bool isActiveDeck)
        {
            if (container == null) return;

            for (int i = container.childCount - 1; i >= 0; i--)
            {
                Transform child = container.GetChild(i);
                child.SetParent(null);
                Destroy(child.gameObject);
            }

            if (source == null) return;

            for (int i = 0; i < source.Count; i++)
            {
                UnitStats card = source[i];
                if (card == null) continue;

                bool alreadyInDeck = !isActiveDeck && _workingDeck.Contains(card);
                CreateCardTile(container, card, isActiveDeck, alreadyInDeck);
            }
        }

        private void CreateCardTile(Transform parent, UnitStats card, bool isActiveDeck, bool dimmedInCatalog)
        {
            GameObject go = new GameObject($"Card_{card.unitName}");
            go.transform.SetParent(parent, false);
            Image bg = go.AddComponent<Image>();
            bg.sprite = cardSprite;
            Color c = card.cardTint;
            bg.color = dimmedInCatalog ? new Color(c.r * 0.35f, c.g * 0.35f, c.b * 0.35f, 0.75f) : c;

            Button btn = go.AddComponent<Button>();
            btn.interactable = isActiveDeck || (!dimmedInCatalog && _workingDeck.Count < 8);
            btn.onClick.AddListener(() =>
            {
                if (isActiveDeck) OnActiveCardClicked(card);
                else OnCatalogCardClicked(card);
            });

            // Cost badge
            GameObject badge = new GameObject("CostBadge");
            badge.transform.SetParent(go.transform, false);
            RectTransform brt = badge.AddComponent<RectTransform>();
            brt.anchorMin = new Vector2(0f, 1f);
            brt.anchorMax = new Vector2(0f, 1f);
            brt.anchoredPosition = new Vector2(11f, -11f);
            brt.sizeDelta = new Vector2(18f, 18f);
            Image bImg = badge.AddComponent<Image>();
            bImg.sprite = cardSprite;
            bImg.color = new Color(0.75f, 0.16f, 0.85f, 1f);

            AddLabel(badge.transform, card.elixirCost.ToString(), 11, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);

            // Icon only (no name/role text): the card art fills the tile.
            Sprite icon = FbxModels.LoadCardIcon(card);
            if (icon != null)
            {
                GameObject iconGo = new GameObject("CardIcon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(go.transform, false);
                var irt = iconGo.GetComponent<RectTransform>();
                irt.anchorMin = new Vector2(0.04f, 0.05f);
                irt.anchorMax = new Vector2(0.96f, 0.96f);
                irt.offsetMin = Vector2.zero;
                irt.offsetMax = Vector2.zero;
                Image img = iconGo.GetComponent<Image>();
                img.sprite = icon;
                img.preserveAspect = false;
                img.raycastTarget = false;
                img.color = dimmedInCatalog ? new Color(0.45f, 0.45f, 0.45f, 0.85f) : Color.white;
                // Cost badge was created before the icon: keep it on top.
                badge.transform.SetAsLastSibling();
            }
            else
            {
                AddLabel(go.transform, card.unitName, 10, TextAnchor.MiddleCenter, new Vector2(0.05f, 0.15f), new Vector2(0.95f, 0.78f));
            }
        }

        private void AddLabel(Transform parent, string text, int fontSize, TextAnchor align, Vector2 anchorMin, Vector2 anchorMax)
        {
            GameObject tGo = new GameObject("Label");
            tGo.transform.SetParent(parent, false);
            RectTransform rt = tGo.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.sizeDelta = Vector2.zero;
            Text txt = tGo.AddComponent<Text>();
            txt.font = _uiFont;
            txt.text = text;
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = align;
            txt.color = Color.white;
        }
    }
}
