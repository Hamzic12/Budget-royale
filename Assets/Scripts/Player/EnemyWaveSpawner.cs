using System.Collections.Generic;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Multiplayer;
using ClashRoyale.Units;
using UnityEngine;
using UnityEngine.AI;

namespace ClashRoyale.Player
{
    /// <summary>
    /// Spawns opposing AI units from the active level's AI deck (or fallback unit stats).
    /// </summary>
    public class EnemyWaveSpawner : MonoBehaviour
    {
        [SerializeField] private MatchManager matchManager;
        [SerializeField] private ArenaGrid arenaGrid;
        [SerializeField] private UnitController unitPrefab;
        [SerializeField] private UnitStats enemyUnitStats;
        [SerializeField] private List<UnitStats> enemyDeck = new List<UnitStats>();
        [SerializeField] private float spawnInterval = 8f;
        [SerializeField] private float initialDelay = 2f;

        private float _timer;
        private bool _spawnLeftNext = true;
        private int _deckIndex;

        private void Awake()
        {
            // PvP: the guest player replaces scripted enemy waves.
            if (NetworkMatchController.IsNetworkMatch)
            {
                enabled = false;
                return;
            }

            if (matchManager == null) matchManager = FindAnyObjectByType<MatchManager>();
            if (arenaGrid == null) arenaGrid = FindAnyObjectByType<ArenaGrid>();

            if (GameSession.CurrentLevel != null)
            {
                spawnInterval = GameSession.CurrentLevel.enemySpawnInterval;
                initialDelay = GameSession.CurrentLevel.enemyInitialDelay;
                if (GameSession.CurrentLevel.enemyDeck.Count > 0)
                {
                    enemyDeck = new List<UnitStats>(GameSession.CurrentLevel.enemyDeck);
                }
            }

            _timer = initialDelay;
        }

        private void Update()
        {
            if (NetworkMatchController.IsNetworkMatch) return;
            if (matchManager != null && !matchManager.IsMatchActive) return;
            if (unitPrefab == null || arenaGrid == null) return;

            UnitStats nextStats = GetNextEnemyStats();
            if (nextStats == null) return;

            _timer -= Time.deltaTime;
            if (_timer <= 0f)
            {
                _timer = spawnInterval;
                SpawnEnemyUnit(nextStats);
            }
        }

        private UnitStats GetNextEnemyStats()
        {
            if (enemyDeck != null && enemyDeck.Count > 0)
            {
                UnitStats s = enemyDeck[_deckIndex % enemyDeck.Count];
                if (s != null) return s;
            }
            return enemyUnitStats;
        }

        private void SpawnEnemyUnit(UnitStats stats)
        {
            _deckIndex++;
            int col = _spawnLeftNext ? 3 : 14;
            _spawnLeftNext = !_spawnLeftNext;
            int row = 22;

            Vector3 pos = arenaGrid.GridToWorld(new Vector2Int(col, row), 0.04f);
            if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 1.5f, NavMesh.AllAreas))
            {
                UnitController enemy = Instantiate(unitPrefab, hit.position, Quaternion.Euler(0f, 180f, 0f));
                enemy.name = $"Enemy_{stats.unitName}";
                enemy.Initialize(TeamSide.Enemy, stats);
            }
        }
    }
}
