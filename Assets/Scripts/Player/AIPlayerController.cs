using System.Collections.Generic;
using ClashRoyale.Combat;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Multiplayer;
using ClashRoyale.Units;
using UnityEngine;
using UnityEngine.AI;

namespace ClashRoyale.Player
{
    /// <summary>
    /// AI opponent following the exact same rules as the player:
    /// 5 starting elixir, max 10, 2.8s / 1.4s regen, 8-card deck cycled through a 4-card hand,
    /// and valid Enemy-half / Spell deployment.
    /// </summary>
    public class AIPlayerController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private MatchManager matchManager;
        [SerializeField] private ArenaGrid arenaGrid;
        [SerializeField] private UnitController unitPrefab;

        [Header("Fallback AI Deck (8 Cards)")]
        [SerializeField] private List<UnitStats> fallbackDeck = new List<UnitStats>();

        [Header("Elixir Rules (Match Player)")]
        [SerializeField] private int maxElixir = 10;
        [SerializeField] private float startingElixir = 5f;
        [SerializeField] private float normalRegenInterval = 2.8f;
        [SerializeField] private float doubleElixirRegenInterval = 1.4f;

        [Header("Decision Pacing")]
        [SerializeField] private float thinkInterval = 1.2f;
        [SerializeField] private float initialThinkDelay = 2.0f;

        private readonly UnitStats[] _hand = new UnitStats[4];
        private readonly Queue<UnitStats> _drawQueue = new Queue<UnitStats>();

        private float _currentElixirFloat;
        private float _thinkTimer;
        private bool _preferLeftLane = true;

        public float CurrentElixirFloat => _currentElixirFloat;
        public int CurrentElixir => Mathf.FloorToInt(_currentElixirFloat);

        private void Awake()
        {
            // PvP: the guest player replaces the AI opponent.
            if (NetworkMatchController.IsNetworkMatch)
            {
                enabled = false;
                return;
            }

            if (matchManager == null) matchManager = FindAnyObjectByType<MatchManager>();
            if (arenaGrid == null) arenaGrid = FindAnyObjectByType<ArenaGrid>();

            List<UnitStats> sourceDeck = (GameSession.CurrentLevel != null && GameSession.CurrentLevel.enemyDeck.Count > 0)
                ? new List<UnitStats>(GameSession.CurrentLevel.enemyDeck)
                : new List<UnitStats>(fallbackDeck);

            InitializeDeck(sourceDeck);
            _currentElixirFloat = Mathf.Clamp(startingElixir, 0f, maxElixir);
            _thinkTimer = initialThinkDelay;
        }

        private void InitializeDeck(List<UnitStats> sourceDeck)
        {
            _drawQueue.Clear();
            if (sourceDeck == null || sourceDeck.Count == 0) return;

            for (int i = sourceDeck.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (sourceDeck[i], sourceDeck[j]) = (sourceDeck[j], sourceDeck[i]);
            }

            for (int i = 0; i < 4; i++)
            {
                _hand[i] = sourceDeck[i % sourceDeck.Count];
            }

            for (int i = 4; i < sourceDeck.Count; i++)
            {
                _drawQueue.Enqueue(sourceDeck[i]);
            }
        }

        private void Update()
        {
            if (NetworkMatchController.IsNetworkMatch) return;
            if (matchManager != null && !matchManager.IsMatchActive) return;

            RegenerateElixir();

            _thinkTimer -= Time.deltaTime;
            if (_thinkTimer <= 0f)
            {
                _thinkTimer = thinkInterval;
                TryPlayCardFromHand();
            }
        }

        private void RegenerateElixir()
        {
            if (_currentElixirFloat >= maxElixir) return;

            float interval = matchManager != null
                ? matchManager.ElixirRegenInterval
                : normalRegenInterval;
            _currentElixirFloat = Mathf.Min(maxElixir, _currentElixirFloat + Time.deltaTime / interval);
        }

        private void TryPlayCardFromHand()
        {
            if (unitPrefab == null || arenaGrid == null) return;

            // Pick an affordable card from the 4-card hand
            List<int> affordableSlots = new List<int>();
            for (int i = 0; i < 4; i++)
            {
                UnitStats c = _hand[i];
                if (c != null && CurrentElixir >= c.elixirCost)
                {
                    affordableSlots.Add(i);
                }
            }

            if (affordableSlots.Count == 0) return;

            // Slight preference to wait occasionally if holding low elixir unless near cap
            if (CurrentElixir < 7 && Random.value < 0.35f) return;

            int chosenSlot = affordableSlots[Random.Range(0, affordableSlots.Count)];
            UnitStats card = _hand[chosenSlot];

            if (!TryFindDeployPosition(card, out Vector3 deployPos))
            {
                return;
            }

            // Spend elixir & cycle card just like the player
            _currentElixirFloat = Mathf.Max(0f, _currentElixirFloat - card.elixirCost);
            DeployCard(card, deployPos);
            CycleSlot(chosenSlot);
        }

        private void CycleSlot(int slotIndex)
        {
            UnitStats played = _hand[slotIndex];
            if (_drawQueue.Count > 0)
            {
                _hand[slotIndex] = _drawQueue.Dequeue();
                _drawQueue.Enqueue(played);
            }
        }

        private bool TryFindDeployPosition(UnitStats card, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;

            if (card.category == CardCategory.Spell)
            {
                if (card.isRageSpell)
                {
                    // Rage own units if any, else in front of bridge
                    for (int i = 0; i < UnitController.ActiveUnits.Count; i++)
                    {
                        UnitController u = UnitController.ActiveUnits[i];
                        if (u != null && u.IsAlive && u.Team == TeamSide.Enemy)
                        {
                            worldPos = u.transform.position;
                            return true;
                        }
                    }
                    return false;
                }

                // Offensive spells (Fireball, Rocket, The Log, Goblin Barrel) target player units or towers
                for (int i = 0; i < UnitController.ActiveUnits.Count; i++)
                {
                    UnitController u = UnitController.ActiveUnits[i];
                    if (u == null || !u.IsAlive || u.Team != TeamSide.Player) continue;
                    if (card.isLineKnockbackSpell && u.Stats != null && u.Stats.isFlying) continue;

                    if (card.isLineKnockbackSpell)
                    {
                        // The Log can only be cast from the Enemy's own half (z >= 1.5)
                        Vector3 p = u.transform.position;
                        float spawnZ = Mathf.Clamp(p.z + 4.5f, 1.5f, 14.5f);
                        if (spawnZ - p.z > card.lineLength) continue;
                        worldPos = new Vector3(p.x, 0.04f, spawnZ);
                        return true;
                    }

                    worldPos = u.transform.position;
                    return true;
                }

                for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
                {
                    TowerController t = TowerController.ActiveTowers[i];
                    if (t == null || !t.IsAlive || t.Team != TeamSide.Player) continue;

                    if (card.isLineKnockbackSpell)
                    {
                        Vector3 tp = t.transform.position;
                        float spawnZ = Mathf.Clamp(tp.z + 8.5f, 1.5f, 14.5f);
                        if (spawnZ - tp.z > card.lineLength) continue;
                        worldPos = new Vector3(tp.x, 0.04f, spawnZ);
                        return true;
                    }

                    worldPos = t.transform.position;
                    return true;
                }
                return false;
            }

            if (card.category == CardCategory.Building)
            {
                // Cannon placed centrally in front of King Tower (around col 8, row 23).
                // Try a small neighbourhood of origins so an already-deployed Cannon (or
                // another occupant) doesn't block the AI from ever playing the card.
                int baseCol = Random.value < 0.5f ? 8 : 9;
                int[] colOffsets = { 0, -1, 1, -2, 2, -3, 3 };
                int[] rowOffsets = { 0, -1, 1, -2, 2 };
                foreach (int ro in rowOffsets)
                {
                    foreach (int co in colOffsets)
                    {
                        Vector2Int cannonTile = new Vector2Int(baseCol + co, 23 + ro);
                        if (!arenaGrid.CanDeployFootprint(cannonTile, TeamSide.Enemy, card.footprintTiles)) continue;
                        worldPos = arenaGrid.GetFootprintCenter(cannonTile, card.footprintTiles, 0.04f);
                        return true;
                    }
                }
                return false;
            }

            // Troops: defend if player unit is on enemy side, else push left/right lane
            int laneCol = _preferLeftLane ? 3 : 14;
            _preferLeftLane = !_preferLeftLane;
            // Ranged troops stay one row behind the melee line (row 23, just in front of the Princess Tower).
            int row = card.IsRanged ? 23 : 20;

            // Defend the lane of the DEEPEST player intruder (largest z on enemy side),
            // not merely the first unit in spawn order that crossed the river.
            float deepestZ = 0f;
            for (int i = 0; i < UnitController.ActiveUnits.Count; i++)
            {
                UnitController u = UnitController.ActiveUnits[i];
                if (u != null && u.IsAlive && u.Team == TeamSide.Player && u.transform.position.z > deepestZ)
                {
                    deepestZ = u.transform.position.z;
                    laneCol = u.transform.position.x < 0f ? 3 : 14;
                    row = 23;
                }
            }

            Vector2Int coords = new Vector2Int(laneCol, row);
            if (!arenaGrid.CanDeployAt(coords, TeamSide.Enemy)) return false;
            worldPos = arenaGrid.GridToWorld(coords, 0.04f);
            return true;
        }

        private void DeployCard(UnitStats card, Vector3 centerWorld)
        {
            if (card.category == CardCategory.Spell)
            {
                SpellEffect.Cast(card, centerWorld, TeamSide.Enemy, unitPrefab);
                return;
            }

            // Goblin Gang mirrors the player's two-row deploy (3 stabbers + 3 spears behind),
            // with spawn-parent set so the spears don't body-block the stabbers.
            if (card.unitName == "Goblin Gang" && card.secondarySpawnUnit != null && card.secondarySpawnCount > 0)
            {
                var primary = SpawnGroup(card, card.spawnCount, centerWorld, 0f);
                var secondary = SpawnGroup(card.secondarySpawnUnit, card.secondarySpawnCount, centerWorld - Vector3.forward * 0.85f, 0.25f);
                if (primary.Count > 0)
                {
                    for (int i = 0; i < secondary.Count; i++) secondary[i].SetSpawnParent(primary[0]);
                }
                return;
            }

            SpawnGroup(card, card.spawnCount, centerWorld, 0f);
            // Periodic spawners (Witch) spawn their minions on their own timer, not at deploy.
            if (card.secondarySpawnUnit != null && card.secondarySpawnCount > 0 && card.periodicSpawnInterval <= 0f)
            {
                SpawnGroup(card.secondarySpawnUnit, card.secondarySpawnCount, centerWorld + Vector3.forward * 0.85f, 0.25f);
            }
        }

        private System.Collections.Generic.List<UnitController> SpawnGroup(UnitStats stats, int count, Vector3 center, float ringOffset)
        {
            var spawnedList = new System.Collections.Generic.List<UnitController>();
            for (int i = 0; i < count; i++)
            {
                Vector3 offset = Vector3.zero;
                if (count > 1)
                {
                    float angle = (i / (float)count) * Mathf.PI * 2f + ringOffset;
                    offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.65f;
                }

                Vector3 pos = center + offset;
                if (!stats.isFlying && stats.category != CardCategory.Building &&
                    (NavMesh.SamplePosition(pos, out NavMeshHit hit, 1.5f, NavMesh.AllAreas) ||
                     NavMesh.SamplePosition(pos, out hit, 3.0f, NavMesh.AllAreas)))
                {
                    pos = hit.position;
                }

                UnitController spawned = Instantiate(unitPrefab, pos, Quaternion.Euler(0f, 180f, 0f));
                spawned.name = $"Enemy_{stats.unitName}";
                spawned.Initialize(TeamSide.Enemy, stats, i == 0);
                spawnedList.Add(spawned);
            }
            return spawnedList;
        }
    }
}
