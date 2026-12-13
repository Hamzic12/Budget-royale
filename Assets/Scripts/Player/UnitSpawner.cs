using ClashRoyale.Combat;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Units;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;

namespace ClashRoyale.Player
{
    /// <summary>
    /// Spawns Troops (single/multi-count + secondary), Buildings (Cannon), and Spells from the selected card.
    /// </summary>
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

        private void Update()
        {
            if (Time.timeScale == 0f) return;
            if (!Input.GetMouseButtonDown(0)) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            if (possessionController != null && possessionController.IsPossessing) return;
            if (deckManager == null || !deckManager.HasSelection) return;

            TrySpawnSelectedCardAtMouse();
        }

        private void TrySpawnSelectedCardAtMouse()
        {
            UnitStats card = deckManager.SelectedCard;
            if (card == null || mainCamera == null || arenaGrid == null || matchManager == null || unitPrefab == null)
            {
                return;
            }

            if (!matchManager.CanAfford(card.elixirCost)) return;

            Ray ray = mainCamera.ScreenPointToRay(Input.mousePosition);
            Plane arenaPlane = new Plane(arenaGrid.transform.up, arenaGrid.transform.position + Vector3.up * 0.04f);
            if (!arenaPlane.Raycast(ray, out float enter)) return;

            Vector3 hitPoint = ray.GetPoint(enter);
            if (!arenaGrid.TryWorldToGrid(hitPoint, out Vector2Int coords)) return;

            // Same Clash Royale clamp as the placement ghost: troops/buildings deploy at the
            // nearest deployable tile (own side, or an unlocked pocket), not the raw mouse tile.
            if (!card.canDeployAnywhere && card.category != CardCategory.Spell)
            {
                int fp = card.category == CardCategory.Building ? card.footprintTiles : 1;
                coords = arenaGrid.ClampToDeployableCoords(coords, TeamSide.Player, fp);
            }

            bool validPlacement;
            if (card.canDeployAnywhere)
            {
                validPlacement = true;
            }
            else if (card.category == CardCategory.Spell)
            {
                validPlacement = arenaGrid.CanCastOwnSideSpell(coords, TeamSide.Player);
            }
            else if (card.category == CardCategory.Building)
            {
                validPlacement = arenaGrid.CanDeployFootprint(coords, TeamSide.Player, card.footprintTiles);
            }
            else
            {
                validPlacement = arenaGrid.CanDeployAt(coords, TeamSide.Player);
            }

            if (!validPlacement)
            {
                return;
            }

            Vector3 centerWorld = card.category == CardCategory.Building
                ? arenaGrid.GetFootprintCenter(coords, card.footprintTiles, 0.04f)
                : arenaGrid.GridToWorld(coords, 0.04f);
            if (card.category == CardCategory.Spell)
            {
                if (!matchManager.TrySpendElixir(card.elixirCost)) return;
                SpellEffect.Cast(card, centerWorld, TeamSide.Player, unitPrefab);
                deckManager.ConsumeSelectedCard();
                return;
            }

            if (!card.isFlying && !NavMesh.SamplePosition(centerWorld, out NavMeshHit navHit, 1.0f, NavMesh.AllAreas))
            {
                return;
            }

            if (!matchManager.TrySpendElixir(card.elixirCost)) return;

            var primary = SpawnGroup(card, card.spawnCount, centerWorld, TeamSide.Player, 0f);
            if (card.secondarySpawnUnit != null && card.secondarySpawnCount > 0)
            {
                var secondary = SpawnGroup(card.secondarySpawnUnit, card.secondarySpawnCount, centerWorld - Vector3.forward * 0.85f, TeamSide.Player, 0.25f);
                if (primary.Count > 0)
                {
                    for (int i = 0; i < secondary.Count; i++)
                    {
                        secondary[i].SetSpawnParent(primary[0]);
                    }
                }
            }

            deckManager.ConsumeSelectedCard();
        }

        private System.Collections.Generic.List<UnitController> SpawnGroup(UnitStats stats, int count, Vector3 center, TeamSide team, float ringOffset)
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
                    NavMesh.SamplePosition(pos, out NavMeshHit hit, 1.5f, NavMesh.AllAreas))
                {
                    pos = hit.position;
                }

                UnitController spawned = Instantiate(unitPrefab, pos, Quaternion.identity);
                spawned.name = $"{team}_{stats.unitName}";
                spawned.Initialize(team, stats, i == 0);
                spawnedList.Add(spawned);
            }
            return spawnedList;
        }
    }
}
