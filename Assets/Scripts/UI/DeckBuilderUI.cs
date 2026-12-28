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
        private Image _filterButtonImage;
        private static Sprite _pillSprite;
        private static Sprite _pillActiveSprite;
        private static Sprite _cardFrameSprite;
        private static Sprite _slotSprite;
        private static Sprite _elixirSprite;
        private static readonly Color LabelOutlineColor = new Color(0.03f, 0.05f, 0.16f, 0.98f);
        private static readonly Color LabelShadowColor = new Color(0.031f, 0.071f, 0.188f, 0.98f); // #081230
        private const float PillDesignHeight = 96f; // native height of UI_Filter_Pill (256x96)
        private const int PillFontSize = 13;
        private const float PillLabelY = 1.5f;
        private const int CatalogBadgeFontSize = 16;
        private Font _uiFont;
        private bool _pausedGame;
        private float _previousTimeScale = 1f;

        public bool IsOpen => windowRoot != null && windowRoot.activeSelf;

        private void Awake()
        {
            _uiFont = Resources.Load<Font>("Fonts/PressStart2P-Regular");
            if (_uiFont == null) _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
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

            CreateCatalogButton(panel, new Vector2(192f, -263f), new Vector2(176f, 28f), CycleCostFilter, out _costFilterText, out _filterButtonImage);
            CreateCatalogButton(panel, new Vector2(377f, -263f), new Vector2(146f, 28f), ToggleSortDirection, out _sortText, out Image _);
            UpdateFilterLabels();
        }

        private void CreateCatalogButton(Transform parent, Vector2 anchoredPos, Vector2 size, Action onClick, out Text label, out Image img)
        {
            GameObject go = new GameObject("CatalogFilterButton", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            img = go.GetComponent<Image>();
            _pillSprite ??= Resources.Load<Sprite>("UI/UI_Filter_Pill");
            if (_pillSprite != null)
            {
                img.sprite = _pillSprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = PillDesignHeight / Mathf.Max(1f, size.y);
                img.color = Color.white;
            }
            else
            {
                img.color = new Color(0.16f, 0.2f, 0.3f, 1f);
            }
            Button btn = go.GetComponent<Button>();
            btn.onClick.AddListener(() => onClick());
            label = null;
            AddLabel(go.transform, "", PillFontSize, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one,
                new Vector2(0f, PillLabelY), Color.white, LabelShadowColor, false, 1.5f);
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
                _costFilterText.text = !_categoryFilter.HasValue ? "ALL" : _categoryFilter.Value.ToString().ToUpperInvariant();
                _costFilterText.color = _categoryFilter.HasValue ? Color.white : new Color(0.81f, 0.88f, 1f);
            }
            if (_filterButtonImage != null)
            {
                _pillActiveSprite ??= Resources.Load<Sprite>("UI/UI_Filter_Pill_Active");
                Sprite pill = _categoryFilter.HasValue ? (_pillActiveSprite ?? _pillSprite) : _pillSprite;
                if (pill != null)
                {
                    _filterButtonImage.sprite = pill;
                    _filterButtonImage.type = Image.Type.Sliced;
                }
            }
            if (_sortText != null)
            {
                _sortText.text = _sortAscending ? "COST: ^" : "COST: v";
            }
        }

        public void Open()
        {
            if (windowRoot == null) return;

            if (possessionController != null && possessionController.IsPossessing)
            {
                possessionController.ReleasePossession();
            }

            // Pause gameplay when opened inside a match context (deckManager present).
            // Remember the pre-pause scale only the first time so a re-Open can't
            // overwrite it with 0.
            if (deckManager != null && !_pausedGame)
            {
                _previousTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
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
            // ActiveDeck/CustomDeck are EMPTY lists (not null) until the player confirms
            // a deck once - fall back through both, then to the current working deck's
            // preset, instead of presenting an empty 0/8 editor that looks broken.
            List<UnitStats> source = null;
            if (GameSession.CustomDeck != null && GameSession.CustomDeck.Count > 0) source = GameSession.CustomDeck;
            else if (GameSession.ActiveDeck != null && GameSession.ActiveDeck.Count > 0) source = GameSession.ActiveDeck;
            else if (cardDatabase != null)
            {
                var preset = cardDatabase.GetPreset("Hog 2.6");
                if (preset != null) source = preset.cards;
            }
            if (source != null) _workingDeck.AddRange(source);
            RefreshUI();
        }

        private void OnActiveCardClicked(UnitStats card)
        {
            // Edits live ONLY in _workingDeck until Confirm - Cancel must discard them.
            // (Writing GameSession.CustomDeck here made "Cancel" silently keep the edits.)
            if (_workingDeck.Remove(card))
            {
                RefreshUI();
            }
        }

        private void OnCatalogCardClicked(UnitStats card)
        {
            if (card == null || _workingDeck.Count >= 8 || _workingDeck.Contains(card)) return;

            _workingDeck.Add(card);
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

            // Always restore when we paused (even if _pausedGame was somehow lost):
            // a builder closed with timeScale 0 leaves the game frozen on a black frame.
            if (_pausedGame || Time.timeScale == 0f)
            {
                Time.timeScale = _previousTimeScale > 0f ? _previousTimeScale : 1f;
                _pausedGame = false;
            }
        }

        public void RefreshUI()
        {
            if (activeDeckHeaderText != null)
            {
                activeDeckHeaderText.text = $"ACTIVE DECK ({_workingDeck.Count}/8)";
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
                averageElixirText.text = $"AVG ELIXIR: {avg:F1}";
            }

            if (confirmButton != null)
            {
                confirmButton.interactable = _workingDeck.Count == 8;
                Image btnImg = confirmButton.GetComponent<Image>();
                if (btnImg != null)
                {
                    btnImg.color = _workingDeck.Count == 8
                        ? Color.white
                        : new Color(0.46f, 0.48f, 0.54f, 0.75f);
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

            int created = 0;
            if (source != null)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    UnitStats card = source[i];
                    if (card == null) continue;

                    bool alreadyInDeck = !isActiveDeck && _workingDeck.Contains(card);
                    CreateCardTile(container, card, isActiveDeck, alreadyInDeck);
                    created++;
                }
            }

            // Always show 8 recessed slots in the active deck (empty ones fill the remaining spaces).
            if (isActiveDeck)
            {
                for (int i = created; i < 8; i++) CreateEmptySlot(container);
            }
        }

        /// <summary>Pixels-per-unit multiplier that keeps the 9-slice borders of a 256x320 slot/frame in proportion to the grid cell.</summary>
        private static float TilePixelsPerUnitMultiplier(Transform container)
        {
            GridLayoutGroup grid = container != null ? container.GetComponent<GridLayoutGroup>() : null;
            if (grid != null && grid.cellSize.x > 0f && grid.cellSize.y > 0f)
            {
                return Mathf.Min(256f / grid.cellSize.x, 320f / grid.cellSize.y);
            }
            return 1f;
        }

        private void CreateEmptySlot(Transform parent)
        {
            GameObject go = new GameObject("EmptySlot");
            go.transform.SetParent(parent, false);
            Image img = go.AddComponent<Image>();
            _slotSprite ??= Resources.Load<Sprite>("UI/UI_CardSlot_Empty");
            if (_slotSprite != null)
            {
                img.sprite = _slotSprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = TilePixelsPerUnitMultiplier(parent);
                img.color = new Color(0.72f, 0.76f, 0.86f, 0.8f);
            }
            else
            {
                img.color = new Color(0.06f, 0.09f, 0.16f, 0.6f);
            }
            img.raycastTarget = false;
        }

        private void CreateCardTile(Transform parent, UnitStats card, bool isActiveDeck, bool dimmedInCatalog)
        {
            GameObject go = new GameObject($"Card_{card.unitName}");
            go.transform.SetParent(parent, false);

            float tilePpm = TilePixelsPerUnitMultiplier(parent);

            // Neutral recessed card slot instead of the old coloured square.
            Image bg = go.AddComponent<Image>();
            _slotSprite ??= Resources.Load<Sprite>("UI/UI_CardSlot_Empty");
            if (_slotSprite != null)
            {
                bg.sprite = _slotSprite;
                bg.type = Image.Type.Sliced;
                bg.pixelsPerUnitMultiplier = tilePpm;
                bg.color = dimmedInCatalog ? new Color(0.45f, 0.48f, 0.55f, 0.9f) : Color.white;
            }
            else
            {
                bg.color = dimmedInCatalog ? new Color(0.08f, 0.10f, 0.15f, 0.75f) : new Color(0.05f, 0.08f, 0.14f, 1f);
            }

            Button btn = go.AddComponent<Button>();
            btn.interactable = isActiveDeck || (!dimmedInCatalog && _workingDeck.Count < 8);
            btn.onClick.AddListener(() =>
            {
                if (isActiveDeck) OnActiveCardClicked(card);
                else OnCatalogCardClicked(card);
            });

            // Icon art fills the frame window (frame window is x 9%..91%, y 7.2%..92.8%).
            Sprite icon = FbxModels.LoadCardIcon(card);
            if (icon != null)
            {
                GameObject iconGo = new GameObject("CardIcon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(go.transform, false);
                var irt = iconGo.GetComponent<RectTransform>();
                irt.anchorMin = new Vector2(0.09f, 0.072f);
                irt.anchorMax = new Vector2(0.91f, 0.928f);
                irt.offsetMin = Vector2.zero;
                irt.offsetMax = Vector2.zero;
                Image img = iconGo.GetComponent<Image>();
                img.sprite = icon;
                // Stretch the square icon art to fill the whole portrait frame window
                // (no empty bars above/below the art).
                img.preserveAspect = false;
                img.raycastTarget = false;
                img.color = dimmedInCatalog ? new Color(0.52f, 0.52f, 0.58f, 0.85f) : Color.white;
            }
            else
            {
                AddLabel(go.transform, card.unitName.ToUpperInvariant(), 10, TextAnchor.MiddleCenter, new Vector2(0.09f, 0.15f), new Vector2(0.91f, 0.85f),
                    Vector2.zero, Color.white, LabelShadowColor, false, 1.5f);
            }

            // Metal card frame over the icon art (transparent centre window).
            _cardFrameSprite ??= Resources.Load<Sprite>("UI/UI_CardFrame_Metal");
            if (_cardFrameSprite != null)
            {
                GameObject frameGo = new GameObject("CardFrame", typeof(RectTransform), typeof(Image));
                frameGo.transform.SetParent(go.transform, false);
                var frt = frameGo.GetComponent<RectTransform>();
                frt.anchorMin = Vector2.zero;
                frt.anchorMax = Vector2.one;
                frt.offsetMin = Vector2.zero;
                frt.offsetMax = Vector2.zero;
                Image fimg = frameGo.GetComponent<Image>();
                fimg.sprite = _cardFrameSprite;
                fimg.type = Image.Type.Sliced;
                fimg.pixelsPerUnitMultiplier = tilePpm;
                fimg.preserveAspect = false;
                fimg.raycastTarget = false;
                fimg.color = dimmedInCatalog ? new Color(0.45f, 0.47f, 0.54f, 0.85f) : Color.white;
            }

            // Elixir drop cost badge in the top-left corner, above the frame.
            GameObject badge = new GameObject("CostBadge", typeof(RectTransform), typeof(Image));
            badge.transform.SetParent(go.transform, false);
            var brt = badge.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(0f, 1f);
            brt.anchorMax = new Vector2(0f, 1f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.anchoredPosition = new Vector2(17f, -17f);
            brt.sizeDelta = new Vector2(30f, 30f);
            Image bImg = badge.GetComponent<Image>();
            _elixirSprite ??= Resources.Load<Sprite>("UI/UI_Icon_ElixirDrop");
            if (_elixirSprite != null)
            {
                bImg.sprite = _elixirSprite;
                bImg.preserveAspect = true;
                bImg.color = dimmedInCatalog ? new Color(0.55f, 0.55f, 0.6f, 0.9f) : Color.white;
            }
            else
            {
                bImg.sprite = cardSprite;
                bImg.color = new Color(0.75f, 0.16f, 0.85f, 1f);
            }
            bImg.raycastTarget = false;

            // Cost digits keep the Outline so they stay readable on top of the elixir drop.
            AddLabel(badge.transform, card.elixirCost.ToString(), CatalogBadgeFontSize, TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one, new Vector2(0f, -2.5f), Color.white, LabelOutlineColor, true, 1.5f);
            badge.transform.SetAsLastSibling();
        }

        /// <summary>Creates a crisp pixel-font label. outline = true adds a 4-way Outline, otherwise a single offset Shadow (matches the UI sheet).</summary>
        private void AddLabel(Transform parent, string text, int fontSize, TextAnchor align, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 offset, Color color, Color effectColor, bool outline, float effectDistance)
        {
            GameObject tGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            tGo.transform.SetParent(parent, false);
            RectTransform rt = tGo.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.anchoredPosition = offset;
            Text txt = tGo.GetComponent<Text>();
            txt.font = _uiFont;
            txt.text = text;
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Normal;
            txt.alignment = align;
            txt.color = color;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            if (outline)
            {
                Outline ol = tGo.AddComponent<Outline>();
                ol.effectColor = effectColor;
                ol.effectDistance = new Vector2(effectDistance, -effectDistance);
                ol.useGraphicAlpha = true;
            }
            else
            {
                Shadow sh = tGo.AddComponent<Shadow>();
                sh.effectColor = effectColor;
                sh.effectDistance = new Vector2(effectDistance, -effectDistance);
                sh.useGraphicAlpha = true;
            }
        }
    }
}
