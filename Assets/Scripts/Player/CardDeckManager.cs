using System;
using System.Collections.Generic;
using ClashRoyale.Core;
using GInput = ClashRoyale.InputSystem.GameInput;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Player
{
    /// <summary>
    /// Manages an 8-card deck with a 4-card active hand and Clash Royale-style card cycling.
    /// </summary>
    public class CardDeckManager : MonoBehaviour
    {
        public const int HandSize = 4;

        [SerializeField] private List<UnitStats> deck = new List<UnitStats>();
        [SerializeField] private bool shuffleOnStart = true;
        [SerializeField] private PossessionController possessionController;
        [SerializeField] private UnitSpawner _spawner;

        private readonly UnitStats[] _hand = new UnitStats[HandSize];
        private readonly Queue<UnitStats> _drawQueue = new Queue<UnitStats>();

        public int SelectedSlotIndex { get; private set; } = -1;
        public bool HasSelection => SelectedSlotIndex >= 0 && SelectedSlotIndex < HandSize && _hand[SelectedSlotIndex] != null;
        public UnitStats SelectedCard => HasSelection ? _hand[SelectedSlotIndex] : null;
        public UnitStats NextCard => _drawQueue.Count > 0 ? _drawQueue.Peek() : null;

        public event Action OnHandChanged;
        public event Action<int> OnSelectionChanged;

        private void Awake()
        {
            if (possessionController == null)
            {
                possessionController = FindAnyObjectByType<PossessionController>();
            }

            // _spawner is not serialized in the scene - resolve it so pending-possession
            // cancellation (SelectSlot/ClearSelection) actually fires.
            if (_spawner == null) _spawner = FindAnyObjectByType<UnitSpawner>();

            if (GameSession.ActiveDeck != null && GameSession.ActiveDeck.Count == 8)
            {
                deck = new List<UnitStats>(GameSession.ActiveDeck);
            }
            else if (GameSession.CurrentLevel != null && GameSession.CurrentLevel.playerDeck.Count > 0)
            {
                deck = new List<UnitStats>(GameSession.CurrentLevel.playerDeck);
            }

            InitializeDeck();
        }

        private void Update()
        {
            if (Time.timeScale == 0f) return;

            // Optional quick number keys 1-4 alongside mouse clicking
            if (GInput.Alpha1Down) SelectSlot(0);
            else if (GInput.Alpha2Down) SelectSlot(1);
            else if (GInput.Alpha3Down) SelectSlot(2);
            else if (GInput.Alpha4Down) SelectSlot(3);

            // RMB cancels the selection - except for troops, where RMB means
            // "deploy and take control after the spawn stun" (handled in UnitSpawner).
            if (HasSelection && GInput.EscapeDown)
            {
                ClearSelection();
            }
            else if (HasSelection && GInput.MouseButtonDown(1)
                && SelectedCard != null && SelectedCard.category != CardCategory.Troop)
            {
                ClearSelection();
            }
        }

        public void ApplyNewDeck(List<UnitStats> newDeck)
        {
            if (newDeck == null || newDeck.Count != 8) return;
            deck = new List<UnitStats>(newDeck);
            GameSession.ActiveDeck = new List<UnitStats>(newDeck);
            InitializeDeck();
        }

        public void InitializeDeck()
        {
            _drawQueue.Clear();
            SelectedSlotIndex = -1;

            if (deck.Count == 0) return;

            List<UnitStats> working = new List<UnitStats>(deck);
            if (shuffleOnStart)
            {
                for (int i = working.Count - 1; i > 0; i--)
                {
                    int j = UnityEngine.Random.Range(0, i + 1);
                    (working[i], working[j]) = (working[j], working[i]);
                }
            }

            for (int i = 0; i < HandSize; i++)
            {
                _hand[i] = i < working.Count ? working[i] : working[i % working.Count];
            }

            for (int i = HandSize; i < working.Count; i++)
            {
                _drawQueue.Enqueue(working[i]);
            }

            OnHandChanged?.Invoke();
            OnSelectionChanged?.Invoke(SelectedSlotIndex);
        }

        /// <summary>Network client: replaces the hand with the host-authoritative hand + next card.</summary>
        public void ApplyNetworkHand(UnitStats[] hand, UnitStats next)
        {
            if (hand == null || hand.Length < HandSize) return;

            _drawQueue.Clear();
            for (int i = 0; i < HandSize; i++)
            {
                _hand[i] = hand[i];
            }
            if (next != null) _drawQueue.Enqueue(next);

            SelectedSlotIndex = -1;
            OnHandChanged?.Invoke();
            OnSelectionChanged?.Invoke(SelectedSlotIndex);
        }

        public UnitStats GetHandCard(int slotIndex)
        {
            return (slotIndex >= 0 && slotIndex < HandSize) ? _hand[slotIndex] : null;
        }

        public void SelectSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= HandSize || _hand[slotIndex] == null) return;

            // Clicking the already-selected card does NOT unselect it: selection only
            // ends by playing the card, picking another one, or an explicit cancel (RMB/Esc).
            if (SelectedSlotIndex == slotIndex) return;

            // Selecting a card detaches from any possessed unit so the player can place immediately,
            // and drops a click-selected troop so its [E] prompt can't linger behind the card.
            if (possessionController != null)
            {
                if (possessionController.IsPossessing)
                {
                    possessionController.ReleasePossession();
                }
                else if (possessionController.HasSelectedUnit)
                {
                    possessionController.ClearSelection();
                }
            }

            // ...and cancels a queued RMB-deploy possession so it cannot hijack the
            // cursor into that troop once the player has moved on to another card.
            if (_spawner != null) _spawner.CancelPendingPossess();

            SelectedSlotIndex = slotIndex;
            OnSelectionChanged?.Invoke(SelectedSlotIndex);
        }

        public void ClearSelection()
        {
            if (SelectedSlotIndex == -1) return;
            SelectedSlotIndex = -1;
            if (_spawner != null) _spawner.CancelPendingPossess();
            OnSelectionChanged?.Invoke(SelectedSlotIndex);
        }

        public void ConsumeSelectedCard()
        {
            if (!HasSelection) return;

            UnitStats played = _hand[SelectedSlotIndex];
            if (_drawQueue.Count > 0)
            {
                _hand[SelectedSlotIndex] = _drawQueue.Dequeue();
                _drawQueue.Enqueue(played);
            }

            SelectedSlotIndex = -1;
            OnHandChanged?.Invoke();
            OnSelectionChanged?.Invoke(SelectedSlotIndex);
        }
    }
}
