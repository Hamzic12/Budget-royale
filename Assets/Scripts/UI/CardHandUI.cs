using System.Collections.Generic;
using ClashRoyale.Core;
using ClashRoyale.Player;
using ClashRoyale.Units;
using UnityEngine;
using UnityEngine.UI;

namespace ClashRoyale.UI
{
    /// <summary>
    /// Renders the 4 playable placeholder cards in hand + the next card preview and handles mouse clicks.
    /// </summary>
    public class CardHandUI : MonoBehaviour
    {
        [System.Serializable]
        public class CardSlotElements
        {
            public Button button;
            public Image background;
            public GameObject selectedHighlight;
            public Text nameText;
            public Text costText;
            public Text statsText;
            // Created at runtime when the scene slot has none; shows the card icon sprite.
            public Image iconImage;
        }

        [Header("References")]
        [SerializeField] private CardDeckManager deckManager;
        [SerializeField] private MatchManager matchManager;

        [Header("4 Hand Slots")]
        [SerializeField] private CardSlotElements[] slots = new CardSlotElements[CardDeckManager.HandSize];

        [Header("Next Card Preview")]
        [SerializeField] private Text nextCardNameText;
        [SerializeField] private Text nextCardCostText;

        private Image _nextCardIcon;

        private static Sprite LoadCardIcon(UnitStats card) => FbxModels.LoadCardIcon(card);

        /// <summary>Moves the cost text (or its badge ancestor under the slot root) to the front.</summary>
        private static void BringToFrontWithinSlot(Transform costTransform, Transform slotRoot)
        {
            if (costTransform == null) return;
            Transform node = costTransform;
            while (node.parent != null && node.parent != slotRoot) node = node.parent;
            node.SetAsLastSibling();
        }

        private static Image EnsureIconImage(Transform parent, Image existing)
        {
            if (existing != null) return existing;
            if (parent == null) return null;

            GameObject go = new GameObject("CardIcon", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            // Full-bleed with a slight zoom-in. Keep the overflow under ~2px so it
            // never covers the 3px gold selection border peeking around the slot
            // (at 110% the opaque icon ate the border when the card was affordable).
            rt.anchorMin = new Vector2(-0.02f, -0.03f);
            rt.anchorMax = new Vector2(1.02f, 1.03f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            Image img = go.GetComponent<Image>();
            // Fill the whole field edge-to-edge (background behind the icon is exactly
            // the icon's rect, so the two always match in size).
            img.preserveAspect = false;
            img.raycastTarget = false;
            // Icon goes to the very back of its parent so the elixir cost always
            // renders on top of it, whatever the slot hierarchy looks like.
            go.transform.SetSiblingIndex(0);
            return img;
        }

        private void Awake()
        {
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();
            if (matchManager == null) matchManager = FindAnyObjectByType<MatchManager>();

            for (int i = 0; i < slots.Length; i++)
            {
                int slotIndex = i;
                if (slots[i] != null && slots[i].button != null)
                {
                    slots[i].button.onClick.AddListener(() => OnSlotClicked(slotIndex));
                }
                if (slots[i] != null) ConfigureNameText(slots[i].nameText);
            }
            ConfigureNameText(nextCardNameText);

            // Cards show only their icon (plus the elixir cost number): the word/HP/DMG
            // texts are retired. Icons are created at runtime so no scene wiring is needed.
            for (int i = 0; i < slots.Length; i++)
            {
                CardSlotElements view = slots[i];
                if (view == null) continue;
                if (view.nameText != null) view.nameText.gameObject.SetActive(false);
                if (view.statsText != null) view.statsText.gameObject.SetActive(false);
                Transform iconParent = view.background != null ? view.background.transform
                    : (view.button != null ? view.button.transform : null);
                view.iconImage = EnsureIconImage(iconParent, view.iconImage);
            }
            if (nextCardNameText != null) nextCardNameText.gameObject.SetActive(false);
            if (nextCardNameText != null)
            {
                // Parent to the preview panel itself (not the tiny cost badge).
                _nextCardIcon = EnsureIconImage(nextCardNameText.transform.parent, _nextCardIcon);
            }

            // Elixir cost sits ON TOP of the icon: bring the cost badge above the icon
            // in sibling order and make the number big and readable.
            RectTransform handBadgeTemplate = null;
            for (int i = 0; i < slots.Length; i++)
            {
                CardSlotElements view = slots[i];
                if (view == null) continue;
                if (view.costText != null)
                {
                    BringToFrontWithinSlot(view.costText.transform, view.button != null ? view.button.transform : null);
                    if (view.costText.fontSize > 0)
                    {
                        view.costText.fontSize = Mathf.RoundToInt(view.costText.fontSize * 1.5f);
                    }

                    // Badge sized to the number (top-left corner badges only), a touch
                    // smaller than the number's visual weight so the icon reads first.
                    var badge = view.costText.transform.parent as RectTransform;
                    if (badge != null && badge.anchorMin == new Vector2(0f, 1f) && badge.anchorMax == new Vector2(0f, 1f))
                    {
                        badge.sizeDelta = new Vector2(21f, 21f);
                        badge.anchoredPosition = new Vector2(10.5f, -10.5f);
                        if (handBadgeTemplate == null) handBadgeTemplate = badge;
                    }
                }
            }
            if (nextCardCostText != null)
            {
                BringToFrontWithinSlot(nextCardCostText.transform, nextCardNameText != null ? nextCardNameText.transform.parent : null);
                if (nextCardCostText.fontSize > 0)
                {
                    nextCardCostText.fontSize = Mathf.RoundToInt(nextCardCostText.fontSize * 1.5f);
                }

                // Next-card cost badge goes to the SAME place as the hand cards' badges
                // (top-left corner), not bottom-centre of the preview.
                var nextBadge = nextCardCostText.transform.parent as RectTransform;
                if (nextBadge != null && handBadgeTemplate != null)
                {
                    nextBadge.anchorMin = handBadgeTemplate.anchorMin;
                    nextBadge.anchorMax = handBadgeTemplate.anchorMax;
                    nextBadge.pivot = handBadgeTemplate.pivot;
                    nextBadge.anchoredPosition = handBadgeTemplate.anchoredPosition;
                    nextBadge.sizeDelta = handBadgeTemplate.sizeDelta;
                }
            }

            // NEXT label on the next-card preview: nudged right (the cost badge in the
            // top-left corner covered its first letter) and restyled white with a black
            // outline so it reads over the icon art and the badge alike.
            Transform nextPanel = nextCardNameText != null ? nextCardNameText.transform.parent : null;
            if (nextPanel != null)
            {
                foreach (Text t in nextPanel.GetComponentsInChildren<Text>(true))
                {
                    if (t == null || t.text != "NEXT") continue;
                    var rt = t.rectTransform;
                    rt.anchoredPosition += new Vector2(10f, 0f);
                    t.horizontalOverflow = HorizontalWrapMode.Overflow;
                    t.color = Color.white;
                    if (t.GetComponent<Outline>() == null)
                    {
                        Outline outline = t.gameObject.AddComponent<Outline>();
                        outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
                        outline.effectDistance = new Vector2(1.5f, -1.5f);
                    }
                    t.transform.SetAsLastSibling();
                }
            }

            // Black outline on the 1-2-3-4 keyboard hints so they read over any card art.
            foreach (Text t in FindObjectsByType<Text>(FindObjectsInactive.Include))
            {
                if (t != null && t.name == "KeyHint" && t.GetComponent<Outline>() == null)
                {
                    Outline outline = t.gameObject.AddComponent<Outline>();
                    outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
                    outline.effectDistance = new Vector2(1.5f, -1.5f);
                }
            }
        }

        private static void ConfigureNameText(Text text)
        {
            if (text == null) return;

            // Long names like "Goblin Barrel" must fully fit the card slot instead of being cut off.
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 9;
            text.resizeTextMaxSize = Mathf.Max(10, text.fontSize);
        }

        private void OnEnable()
        {
            if (deckManager != null)
            {
                deckManager.OnHandChanged += RefreshAll;
                deckManager.OnSelectionChanged += HandleSelectionChanged;
            }
            if (matchManager != null)
            {
                matchManager.OnElixirChanged += HandleElixirChanged;
            }
        }

        private void OnDisable()
        {
            if (deckManager != null)
            {
                deckManager.OnHandChanged -= RefreshAll;
                deckManager.OnSelectionChanged -= HandleSelectionChanged;
            }
            if (matchManager != null)
            {
                matchManager.OnElixirChanged -= HandleElixirChanged;
            }
        }

        private void Start()
        {
            RefreshAll();
        }

        private void OnSlotClicked(int slotIndex)
        {
            if (deckManager != null)
            {
                deckManager.SelectSlot(slotIndex);
            }
        }

        private void HandleSelectionChanged(int _)
        {
            RefreshAll();
        }

        private void HandleElixirChanged(float _1, int _2, bool _3)
        {
            RefreshAll();
        }

        public void RefreshAll()
        {
            if (deckManager == null) return;

            for (int i = 0; i < slots.Length; i++)
            {
                CardSlotElements view = slots[i];
                if (view == null) continue;

                UnitStats card = deckManager.GetHandCard(i);
                bool hasCard = card != null;
                bool isSelected = deckManager.SelectedSlotIndex == i;
                bool affordable = hasCard && (matchManager == null || matchManager.CanAfford(card.elixirCost));

                if (view.costText != null)
                {
                    view.costText.text = hasCard ? card.elixirCost.ToString() : "";
                }

                if (view.iconImage != null)
                {
                    Sprite icon = hasCard ? LoadCardIcon(card) : null;
                    view.iconImage.sprite = icon;
                    view.iconImage.enabled = icon != null;
                    if (icon != null)
                    {
                        view.iconImage.color = affordable ? Color.white : new Color(0.45f, 0.45f, 0.45f, 0.85f);
                    }
                }

                if (view.selectedHighlight != null)
                {
                    view.selectedHighlight.SetActive(isSelected);
                }

                if (view.background != null && hasCard)
                {
                    Color c = card.cardTint;
                    view.background.color = affordable ? c : new Color(c.r * 0.45f, c.g * 0.45f, c.b * 0.45f, 0.9f);
                }
            }

            UnitStats next = deckManager.NextCard;
            if (nextCardCostText != null)
            {
                nextCardCostText.text = next != null ? next.elixirCost.ToString() : "";
            }
            if (_nextCardIcon != null)
            {
                Sprite icon = next != null ? LoadCardIcon(next) : null;
                _nextCardIcon.sprite = icon;
                _nextCardIcon.enabled = icon != null;
            }
        }
    }
}
