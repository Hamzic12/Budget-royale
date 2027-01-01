using ClashRoyale.Combat;
using ClashRoyale.Core;
using GInput = ClashRoyale.InputSystem.GameInput;
using ClashRoyale.Grid;
using ClashRoyale.Multiplayer;
using ClashRoyale.Units;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;

namespace ClashRoyale.Player
{
    /// <summary>
    /// Spawns Troops (single/multi-count + secondary), Buildings (Cannon), and Spells from the selected card.
    /// Runs BEFORE PossessionController so an LMB deploy consumes the card selection
    /// first and the same click can't also select the just-spawned troop for possession.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class UnitSpawner : MonoBehaviour
    {
        [SerializeField] private MatchManager matchManager;
        [SerializeField] private ArenaGrid arenaGrid;
        [SerializeField] private CardDeckManager deckManager;
        [SerializeField] private PossessionController possessionController;
        [SerializeField] private Camera mainCamera;

        [Header("Unit Prefab")]
        [SerializeField] private UnitController unitPrefab;

        public UnitController UnitPrefab => unitPrefab;

        private void Awake()
        {
            if (mainCamera == null) mainCamera = Camera.main;
            if (matchManager == null) matchManager = FindAnyObjectByType<MatchManager>();
            if (arenaGrid == null) arenaGrid = FindAnyObjectByType<ArenaGrid>();
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();
            if (possessionController == null) possessionController = FindAnyObjectByType<PossessionController>();
        }

        // RMB-deploy: the spawned troop is queued for takeover (FP) only once its
        // deploy cooldown/stun has finished, so right-click deploy follows the same
        // deployment beat as a normal deploy before the camera enters first person.
        private UnitController _pendingPossessUnit;
        private float _pendingPossessAt;

        /// <summary>PvP guest without an active match session (reconnecting / host left) cannot deploy.</summary>
        private static bool IsNetworkClientBlocked()
        {
            if (!NetworkMatchController.IsClient) return false;
            NetworkSessionManager session = NetworkSessionManager.Instance;
            return session != null && session.State != SessionState.InMatch;
        }

        private void Update()
        {
            if (Time.timeScale == 0f) return;

            bool networkMatch = NetworkMatchController.IsNetworkMatch;
            if (networkMatch)
            {
                // PvP: RMB-deploy possession stays local-only; guest possession goes through
                // PossessionController's host-authoritative request flow.
                _pendingPossessUnit = null;
            }
            else
            {
                ProcessPendingPossess();
            }

            if (IsNetworkClientBlocked())
            {
                if (deckManager != null && deckManager.HasSelection) deckManager.ClearSelection();
                return;
            }

            if (possessionController != null && possessionController.IsPossessing) return;
            if (deckManager == null || !deckManager.HasSelection) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;

            // Right-click on a selected TROOP card: deploy normally, then take control
            // of the spawned troop after its spawn stun (spells/buildings keep the
            // usual RMB-cancel behaviour in CardDeckManager).
            if (!networkMatch && GInput.MouseButtonDown(1))
            {
                UnitStats card = deckManager.SelectedCard;
                if (card != null && card.category == CardCategory.Troop)
                {
                    TrySpawnSelectedCardAtMouse(true);
                }
                return;
            }

            if (!GInput.MouseButtonDown(0)) return;
            TrySpawnSelectedCardAtMouse(false);
        }

        private void ProcessPendingPossess()
        {
            if (_pendingPossessUnit == null) return;
            if (!_pendingPossessUnit.IsAlive)
            {
                _pendingPossessUnit = null;
                return;
            }
            if (Time.time < _pendingPossessAt) return;
            UnitController unit = _pendingPossessUnit;
            _pendingPossessUnit = null;
            if (possessionController != null) possessionController.PossessUnit(unit);
        }

        /// <summary>Cancels a queued RMB-deploy possession (e.g. player selects another card).</summary>
        public void CancelPendingPossess()
        {
            _pendingPossessUnit = null;
        }

        private void QueuePossessAfterDeploy(UnitController unit)
        {
            if (unit == null) return;
            _pendingPossessUnit = unit;
            // Wait out the unit's deploy stun/cooldown (0.7 s for normal troops, plus the
            // landing drop for Mega Knight) before taking control. Possession only starts
            // after that timer expires, exactly like a player who deploys and then clicks
            // the unit for [E] once it becomes controllable.
            _pendingPossessAt = Time.time + Mathf.Max(0f, unit.FreezeRemaining);
        }

        public bool TrySpawnSelectedCardAtMouse(bool possessAfterDeploy = false)
        {
            if (IsNetworkClientBlocked()) return false;
            UnitStats card = deckManager.SelectedCard;
            if (card == null || mainCamera == null || arenaGrid == null || matchManager == null || unitPrefab == null)
            {
                return false;
            }

            if (!matchManager.CanAfford(card.elixirCost)) return false;

            bool networkMatch = NetworkMatchController.IsNetworkMatch;
            TeamSide localTeam = networkMatch ? NetworkMatchController.LocalTeam : TeamSide.Player;

            Ray ray = mainCamera.ScreenPointToRay(GInput.MousePosition);
            Plane arenaPlane = new Plane(arenaGrid.transform.up, arenaGrid.transform.position + Vector3.up * 0.04f);
            if (!arenaPlane.Raycast(ray, out float enter)) return false;

            Vector3 hitPoint = ray.GetPoint(enter);
            if (!arenaGrid.TryWorldToGrid(hitPoint, out Vector2Int coords)) return false;

            // Same Clash Royale clamp as the placement ghost: troops/buildings (and the
            // Log, which follows troop placement rules) deploy at the nearest deployable
            // tile (own side, or an unlocked pocket), not the raw mouse tile.
            if (!card.canDeployAnywhere && (card.category != CardCategory.Spell || card.isLineKnockbackSpell))
            {
                int fp = card.category == CardCategory.Building ? card.footprintTiles : 1;
                coords = ArenaGrid.FootprintOriginAtMouse(coords, fp);
                coords = arenaGrid.ClampToDeployableCoords(coords, localTeam, fp);
            }

            bool validPlacement;
            if (card.canDeployAnywhere)
            {
                validPlacement = true;
            }
            else if (card.category == CardCategory.Spell)
            {
                validPlacement = card.isLineKnockbackSpell
                    ? arenaGrid.CanDeployAt(coords, localTeam)
                    : arenaGrid.CanCastOwnSideSpell(coords, localTeam);
            }
            else if (card.category == CardCategory.Building)
            {
                validPlacement = arenaGrid.CanDeployFootprint(coords, localTeam, card.footprintTiles);
            }
            else
            {
                validPlacement = arenaGrid.CanDeployAt(coords, localTeam);
            }

            if (!validPlacement)
            {
                return false;
            }

            Vector3 centerWorld = card.category == CardCategory.Building
                ? arenaGrid.GetFootprintCenter(coords, card.footprintTiles, 0.04f)
                : arenaGrid.GridToWorld(coords, 0.04f);

            if (NetworkMatchController.IsClient)
            {
                // Guest is presentation-only: ask the host to validate and deploy the card.
                // coords are already the final footprint origin / spell target tile.
                if (NetworkMatchController.Instance == null) return false;
                NetworkMatchController.Instance.SendDeployRequest(deckManager.SelectedSlotIndex, card, coords);
                deckManager.ClearSelection();
                return true;
            }

            if (card.category == CardCategory.Spell)
            {
                if (!matchManager.TrySpendElixir(card.elixirCost)) return false;
                SpellEffect.Cast(card, centerWorld, localTeam, unitPrefab);
                deckManager.ConsumeSelectedCard();
                return false;
            }

            // Freed tower spots have a baked NavMesh hole - fall back to a wider sample.
            if (!card.isFlying &&
                !NavMesh.SamplePosition(centerWorld, out NavMeshHit navHit, 1.0f, NavMesh.AllAreas) &&
                !NavMesh.SamplePosition(centerWorld, out navHit, 3.0f, NavMesh.AllAreas))
            {
                return false;
            }

            if (!matchManager.TrySpendElixir(card.elixirCost)) return false;

            System.Collections.Generic.List<UnitController> primary;
            if (card.unitName == "Goblin Gang" && card.secondarySpawnUnit != null && card.secondarySpawnCount > 0)
            {
                // Goblin Gang deploys as two rows: 3 stab goblins in front, 3 spear goblins behind.
                primary = SpawnGang(card, centerWorld, localTeam);
                deckManager.ConsumeSelectedCard();
                if (possessAfterDeploy && !networkMatch && primary.Count > 0) QueuePossessAfterDeploy(primary[0]);
                return true;
            }

            primary = SpawnGroup(card, card.spawnCount, centerWorld, localTeam, 0f);
            // Periodic spawners (Witch) must NOT also get their minions instantly at
            // deploy - their _periodicSpawnTimer produces them on its own interval.
            if (card.secondarySpawnUnit != null && card.secondarySpawnCount > 0 && card.periodicSpawnInterval <= 0f)
            {
                Vector3 forwardDir = localTeam == TeamSide.Player ? Vector3.forward : Vector3.back;
                var secondary = SpawnGroup(card.secondarySpawnUnit, card.secondarySpawnCount, centerWorld - forwardDir * 0.85f, localTeam, 0.25f);
                if (primary.Count > 0)
                {
                    for (int i = 0; i < secondary.Count; i++)
                    {
                        secondary[i].SetSpawnParent(primary[0]);
                    }
                }
            }

            deckManager.ConsumeSelectedCard();
            if (possessAfterDeploy && !networkMatch && primary.Count > 0) QueuePossessAfterDeploy(primary[0]);
            return true;
        }

        /// <summary>
        /// Formation offset for multi-troop spawns (hover ghost uses the same layout):
        /// Skeletons form an equilateral triangle at ~1.15 tile spacing, pairs stand side
        /// by side (Elite Barbarians at 1.5 tile spacing, others 0.55).
        /// Index 0 is the front/left slot.
        /// </summary>
        public static Vector3 GetFormationOffset(UnitStats stats, int index, int count, TeamSide team)
        {
            float spacing = 0.55f;
            if (stats != null && stats.unitName == "Elite Barbarians") spacing = 1.5f;
            else if (stats != null && stats.unitName == "Skeletons") spacing = 1.15f;
            float fwd = team == TeamSide.Player ? 1f : -1f;
            if (count == 2)
            {
                return new Vector3(index == 0 ? -spacing * 0.5f : spacing * 0.5f, 0f, 0f);
            }
            if (count == 3)
            {
                float frontZ = spacing * 0.577f;  // centroid of an equilateral triangle
                float backZ = -spacing * 0.289f;
                if (index == 0) return new Vector3(0f, 0f, frontZ * fwd);
                if (index == 1) return new Vector3(-spacing * 0.5f, 0f, backZ * fwd);
                return new Vector3(spacing * 0.5f, 0f, backZ * fwd);
            }
            if (count > 1)
            {
                float angle = (index / (float)count) * Mathf.PI * 2f;
                return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * spacing;
            }
            return Vector3.zero;
        }

        /// <summary>
        /// Goblin Gang hexagon: all six goblins on a ring of radius 1.15 tiles around the
        /// deploy point (regular hexagon, so neighbour spacing equals the radius). The 3
        /// stab goblins take the front semicircle (front-middle + both front sides), the
        /// 3 spear goblins the back semicircle (both back sides + back-middle).
        /// </summary>
        public static Vector3 GetGoblinGangOffset(int index, bool frontRow, TeamSide team)
        {
            const float radius = 1.15f;
            float fwd = team == TeamSide.Player ? 1f : -1f;
            float deg = frontRow
                ? new[] { -60f, 0f, 60f }[Mathf.Clamp(index, 0, 2)]
                : new[] { 120f, 180f, 240f }[Mathf.Clamp(index, 0, 2)];
            float rad = deg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad) * radius, 0f, Mathf.Cos(rad) * radius * fwd);
        }

        private System.Collections.Generic.List<UnitController> SpawnGang(UnitStats card, Vector3 center, TeamSide team)
        {
            var frontOffsets = new System.Collections.Generic.List<Vector3>();
            var backOffsets = new System.Collections.Generic.List<Vector3>();
            for (int i = 0; i < card.spawnCount; i++) frontOffsets.Add(GetGoblinGangOffset(i, true, team));
            for (int i = 0; i < card.secondarySpawnCount; i++) backOffsets.Add(GetGoblinGangOffset(i, false, team));

            var primary = SpawnGroupWithOffsets(card, frontOffsets, center, team, true);
            var secondary = SpawnGroupWithOffsets(card.secondarySpawnUnit, backOffsets, center, team, false);
            if (primary.Count > 0)
            {
                for (int i = 0; i < secondary.Count; i++) secondary[i].SetSpawnParent(primary[0]);
            }
            return primary;
        }

        private System.Collections.Generic.List<UnitController> SpawnGroupWithOffsets(UnitStats stats, System.Collections.Generic.IReadOnlyList<Vector3> offsets, Vector3 center, TeamSide team, bool triggerSpawnEffectsOnFirst)
        {
            var spawnedList = new System.Collections.Generic.List<UnitController>();
            for (int i = 0; i < offsets.Count; i++)
            {
                Vector3 pos = center + offsets[i];
                if (!stats.isFlying && stats.category != CardCategory.Building &&
                    (NavMesh.SamplePosition(pos, out NavMeshHit hit, 1.5f, NavMesh.AllAreas) ||
                     NavMesh.SamplePosition(pos, out hit, 3.0f, NavMesh.AllAreas)))
                {
                    pos = hit.position;
                }

                UnitController spawned = Instantiate(unitPrefab, pos, TeamSpawnRotation(team));
                spawned.name = $"{team}_{stats.unitName}";
                spawned.Initialize(team, stats, triggerSpawnEffectsOnFirst && i == 0);
                spawnedList.Add(spawned);
            }
            return spawnedList;
        }

        private System.Collections.Generic.List<UnitController> SpawnGroup(UnitStats stats, int count, Vector3 center, TeamSide team, float ringOffset)
        {
            var spawnedList = new System.Collections.Generic.List<UnitController>();
            for (int i = 0; i < count; i++)
            {
                Vector3 offset = GetFormationOffset(stats, i, count, team);

                Vector3 pos = center + offset;
                if (!stats.isFlying && stats.category != CardCategory.Building &&
                    (NavMesh.SamplePosition(pos, out NavMeshHit hit, 1.5f, NavMesh.AllAreas) ||
                     NavMesh.SamplePosition(pos, out hit, 3.0f, NavMesh.AllAreas)))
                {
                    pos = hit.position;
                }

                UnitController spawned = Instantiate(unitPrefab, pos, TeamSpawnRotation(team));
                spawned.name = $"{team}_{stats.unitName}";
                spawned.Initialize(team, stats, i == 0);
                spawnedList.Add(spawned);
            }
            return spawnedList;
        }

        private static Quaternion TeamSpawnRotation(TeamSide team)
        {
            return team == TeamSide.Enemy ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
        }
    }
}
