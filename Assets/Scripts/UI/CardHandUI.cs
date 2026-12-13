using ClashRoyale.Combat;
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
        }

        [Header("References")]
        [SerializeField] private CardDeckManager deckManager;
        [SerializeField] private MatchManager matchManager;

        [Header("4 Hand Slots")]
        [SerializeField] private CardSlotElements[] slots = new CardSlotElements[CardDeckManager.HandSize];

        [Header("Next Card Preview")]
        [SerializeField] private Text nextCardNameText;
        [SerializeField] private Text nextCardCostText;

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

                if (view.nameText != null)
                {
                    view.nameText.text = hasCard ? card.unitName : "-";
                }

                if (view.costText != null)
                {
                    view.costText.text = hasCard ? card.elixirCost.ToString() : "";
                }

                if (view.statsText != null)
                {
                    // Spells have no health pool (maxHealth is a dummy 1) - never show "HP 1" for them.
                    if (!hasCard)
                    {
                        view.statsText.text = "";
                    }
                    else if (card.category == CardCategory.Spell)
                    {
                        // Spells hit crown towers for a reduced share of their damage - show both numbers.
                        view.statsText.text = card.damage > 0f
                            ? $"DMG {(int)card.damage}\nTWR DMG {(int)(card.damage * SimpleProjectile.SpellTowerDamageMultiplier)}"
                            : "";
                    }
                    else
                    {
                        view.statsText.text = $"HP {(int)card.maxHealth}\nDMG {(int)card.damage}";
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
            if (nextCardNameText != null)
            {
                nextCardNameText.text = next != null ? next.unitName : "-";
            }
            if (nextCardCostText != null)
            {
                nextCardCostText.text = next != null ? next.elixirCost.ToString() : "";
            }
        }
    }
}
