using System;
using System.Collections.Generic;
using ClashRoyale.Combat;
using ClashRoyale.Grid;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Core
{
    public enum MatchPhase
    {
        Regulation,
        Overtime,
        Tiebreaker,
        Ended
    }

    /// <summary>
    /// Manages match countdown (3:00), Elixir regen (2.8s / 1.4s), 2:00 Sudden Death Overtime,
    /// Tiebreaker HP drain, tower destruction scoring, and Win/Loss resolution.
    /// </summary>
    public class MatchManager : MonoBehaviour
    {
        [Header("Match Timers")]
        [SerializeField] private float matchDurationSeconds = 180f;
        [SerializeField] private float doubleElixirThresholdSeconds = 60f;
        [SerializeField] private float tripleElixirThresholdSeconds = 60f;
        [SerializeField] private float overtimeDurationSeconds = 120f;
        [SerializeField] private float tiebreakerDrainPerSecond = 150f;

        [Header("Elixir Settings")]
        [SerializeField] private int maxElixir = 10;
        [SerializeField] private float startingElixir = 5f;
        [SerializeField] private float normalRegenInterval = 2.8f;
        [SerializeField] private float doubleElixirRegenInterval = 1.4f;

        public MatchPhase Phase { get; private set; }
        public float RemainingTime { get; private set; }
        public float CurrentElixirFloat { get; private set; }
        public int CurrentElixir => Mathf.FloorToInt(CurrentElixirFloat);
        public int MaxElixir => maxElixir;
        public float StartingElixir => startingElixir;
        public bool IsNetworkPresentation => _networkPresentation;
        private bool _networkPresentation;
        public int PlayerScore { get; private set; }
        public int EnemyScore { get; private set; }
        public TeamSide? Winner { get; private set; }
        public bool IsDraw { get; private set; }

        // Tiebreaker is fully playable too (triple elixir + tower drain): units, towers,
        // AI and possession must keep working - only Ended stops the match.
        public bool IsMatchActive => Phase == MatchPhase.Regulation || Phase == MatchPhase.Overtime || Phase == MatchPhase.Tiebreaker;
        public bool IsDoubleElixir => Phase != MatchPhase.Regulation || RemainingTime <= doubleElixirThresholdSeconds;
        // Triple elixir: the whole Tiebreaker and the last minute of Overtime (right before
        // the Tiebreaker starts).
        public bool IsTripleElixir => Phase == MatchPhase.Tiebreaker ||
            (Phase == MatchPhase.Overtime && RemainingTime <= tripleElixirThresholdSeconds);
        public float ElixirRegenInterval => IsTripleElixir
            ? normalRegenInterval / 3f
            : IsDoubleElixir ? doubleElixirRegenInterval : normalRegenInterval;

        public event Action<float, bool> OnTimerChanged;
        public event Action<float, int, bool> OnElixirChanged;
        public event Action<MatchPhase> OnPhaseChanged;
        public event Action<int, int> OnScoreChanged;
        public event Action<TeamSide?, int, int> OnMatchEnded;

        /// <summary>Currently active MatchManager (used by in-flight combat effects to check match state).</summary>
        public static MatchManager Active { get; private set; }

        /// <summary>
        /// Bumped whenever in-flight combat effects must be discarded (Tiebreaker transition,
        /// match end). Effects capture it on spawn and cancel themselves if it changes, so a
        /// projectile that was already flying cannot damage towers after the phase changed.
        /// </summary>
        public static int CombatEffectEpoch { get; private set; }

        private void Awake()
        {
            Active = this;
            ResetMatch();
        }

        private void OnDestroy()
        {
            if (Active == this) Active = null;
        }

        public void ResetMatch()
        {
            Phase = MatchPhase.Regulation;
            RemainingTime = matchDurationSeconds;
            CurrentElixirFloat = Mathf.Clamp(startingElixir, 0f, maxElixir);
            PlayerScore = 0;
            EnemyScore = 0;
            Winner = null;
            IsDraw = false;

            OnPhaseChanged?.Invoke(Phase);
            OnScoreChanged?.Invoke(PlayerScore, EnemyScore);
            OnTimerChanged?.Invoke(RemainingTime, IsDoubleElixir);
            OnElixirChanged?.Invoke(CurrentElixirFloat, maxElixir, IsDoubleElixir);
        }

        private void Update()
        {
            // Client presentation: timer/elixir/phase come from host snapshots.
            if (_networkPresentation) return;
            if (Phase == MatchPhase.Ended) return;

            if (Phase == MatchPhase.Tiebreaker)
            {
                UpdateTiebreakerDrain();
                return;
            }

            RemainingTime = Mathf.Max(0f, RemainingTime - Time.deltaTime);
            OnTimerChanged?.Invoke(RemainingTime, IsDoubleElixir);

            if (CurrentElixirFloat < maxElixir)
            {
                float interval = ElixirRegenInterval;
                CurrentElixirFloat = Mathf.Min(maxElixir, CurrentElixirFloat + Time.deltaTime / interval);
                OnElixirChanged?.Invoke(CurrentElixirFloat, maxElixir, IsDoubleElixir);
            }

            if (RemainingTime <= 0f)
            {
                HandlePhaseTimerExpired();
            }
        }

        private void HandlePhaseTimerExpired()
        {
            if (Phase == MatchPhase.Regulation)
            {
                if (PlayerScore != EnemyScore)
                {
                    TeamSide winner = PlayerScore > EnemyScore ? TeamSide.Player : TeamSide.Enemy;
                    EndMatch(winner);
                }
                else
                {
                    EnterOvertime();
                }
            }
            else if (Phase == MatchPhase.Overtime)
            {
                EnterTiebreaker();
            }
        }

        public void EnterOvertime()
        {
            if (Phase != MatchPhase.Regulation) return;
            Phase = MatchPhase.Overtime;
            RemainingTime = overtimeDurationSeconds;
            OnPhaseChanged?.Invoke(Phase);
            OnTimerChanged?.Invoke(RemainingTime, IsDoubleElixir);
        }

        public void EnterTiebreaker()
        {
            if (Phase == MatchPhase.Ended || Phase == MatchPhase.Tiebreaker) return;
            Phase = MatchPhase.Tiebreaker;
            RemainingTime = 0f;
            RemoveAllTroopsForTiebreaker();
            // Spells, projectiles and death bombs still in flight from Overtime must not
            // land during the Tiebreaker (they could damage towers and decide the drain).
            CancelInFlightEffects();
            OnPhaseChanged?.Invoke(Phase);
            OnTimerChanged?.Invoke(RemainingTime, true);
        }

        /// <summary>
        /// Tiebreaker starts with an empty arena: every deployed troop (both teams, incl.
        /// summoned minions) is deleted. Buildings (e.g. Cannon) and Princess/King towers stay,
        /// and the tower HP drain keeps running as before.
        /// </summary>
        private static void RemoveAllTroopsForTiebreaker()
        {
            var possession = ClashRoyale.Player.PossessionController.Active;
            if (possession != null)
            {
                if (possession.IsPossessing && IsTroop(possession.PossessedUnit))
                {
                    possession.ReleasePossession();
                }
                if (possession.HasSelectedUnit && IsTroop(possession.SelectedUnit))
                {
                    possession.ClearSelection();
                }
            }

            List<UnitController> units = UnitController.ActiveUnits;
            for (int i = units.Count - 1; i >= 0; i--)
            {
                if (i >= units.Count) continue;
                UnitController unit = units[i];
                if (unit == null || !IsTroop(unit)) continue;
                unit.RemoveForTiebreaker();
            }
        }

        private static bool IsTroop(UnitController unit)
        {
            return unit != null && unit.Stats != null && unit.Stats.category == CardCategory.Troop;
        }

        private void UpdateTiebreakerDrain()
        {
            // Tiebreaker elixir regenerates at triple rate (the 3x on the HUD drop).
            if (CurrentElixirFloat < maxElixir)
            {
                CurrentElixirFloat = Mathf.Min(maxElixir, CurrentElixirFloat + Time.deltaTime / ElixirRegenInterval);
                OnElixirChanged?.Invoke(CurrentElixirFloat, maxElixir, true);
            }

            float drain = tiebreakerDrainPerSecond * Time.deltaTime;
            if (drain <= 0f) return;

            var activeTowers = TowerController.ActiveTowers;
            if (activeTowers.Count == 0) return;

            // Snapshot the towers first: destroying one mutates ActiveTowers.
            var towers = new List<TowerController>(activeTowers.Count);
            TowerController lowestTower = null;
            float lowestHp = float.MaxValue;
            bool playerTowerWillFall = false;
            bool enemyTowerWillFall = false;
            for (int i = 0; i < activeTowers.Count; i++)
            {
                TowerController t = activeTowers[i];
                if (t == null || !t.IsAlive) continue;
                towers.Add(t);
                float hp = t.Health.CurrentHealth;
                if (hp < lowestHp)
                {
                    lowestHp = hp;
                    lowestTower = t;
                }
                if (hp <= drain + 0.0001f)
                {
                    if (t.Team == TeamSide.Player) playerTowerWillFall = true;
                    else enemyTowerWillFall = true;
                }
            }
            if (towers.Count == 0) return;

            // Apply the drain to every tower. Death callbacks are deferred until the whole
            // tick is resolved: if a tower from each side falls on the exact same drain tick
            // (e.g. both lowest towers had the same HP), the match is a DRAW.
            _tiebreakerDrainInProgress = true;
            _tiebreakerDrainFirstScorer = null;
            if (lowestTower != null && lowestTower.IsAlive)
            {
                lowestTower.Health.TakeDamage(drain);
            }
            for (int i = 0; i < towers.Count; i++)
            {
                TowerController t = towers[i];
                if (t == null || t == lowestTower || !t.IsAlive) continue;
                t.Health.TakeDamage(drain);
            }
            _tiebreakerDrainInProgress = false;

            var firstScorer = _tiebreakerDrainFirstScorer;
            _tiebreakerDrainFirstScorer = null;

            if (playerTowerWillFall && enemyTowerWillFall)
            {
                EndMatch(null);
            }
            else if (firstScorer.HasValue)
            {
                EndMatch(firstScorer.Value);
            }
        }

        private bool _tiebreakerDrainInProgress;
        private TeamSide? _tiebreakerDrainFirstScorer;

        public void RegisterTowerDeath(TowerController destroyedTower)
        {
            if (_networkPresentation) return;
            if (destroyedTower == null || Phase == MatchPhase.Ended) return;

            TeamSide scoringTeam = destroyedTower.Team == TeamSide.Player
                ? TeamSide.Enemy
                : TeamSide.Player;

            if (destroyedTower.IsKingTower)
            {
                if (scoringTeam == TeamSide.Player) PlayerScore = 3;
                else EnemyScore = 3;

                OnScoreChanged?.Invoke(PlayerScore, EnemyScore);
                if (_tiebreakerDrainInProgress)
                {
                    if (!_tiebreakerDrainFirstScorer.HasValue) _tiebreakerDrainFirstScorer = scoringTeam;
                    return;
                }
                EndMatch(scoringTeam);
                return;
            }

            if (scoringTeam == TeamSide.Player) PlayerScore = Mathf.Min(3, PlayerScore + 1);
            else EnemyScore = Mathf.Min(3, EnemyScore + 1);

            OnScoreChanged?.Invoke(PlayerScore, EnemyScore);

            if (Phase == MatchPhase.Overtime || Phase == MatchPhase.Tiebreaker)
            {
                if (_tiebreakerDrainInProgress)
                {
                    if (!_tiebreakerDrainFirstScorer.HasValue) _tiebreakerDrainFirstScorer = scoringTeam;
                    return;
                }
                EndMatch(scoringTeam);
            }
        }

        /// <summary>
        /// Networked host: ends the match with a forced winner (e.g. guest abandoned after the
        /// reconnect window expired). Safe to call when the match already ended.
        /// </summary>
        public void ForceEnd(TeamSide? winner)
        {
            EndMatch(winner);
        }

        private void EndMatch(TeamSide? winner)
        {
            if (Phase == MatchPhase.Ended) return;
            Phase = MatchPhase.Ended;
            Winner = winner;
            IsDraw = !winner.HasValue;
            CancelInFlightEffects();
            CleanupEndedMatchModels();
            OnPhaseChanged?.Invoke(Phase);
            OnMatchEnded?.Invoke(winner, PlayerScore, EnemyScore);
        }

        private static void CancelInFlightEffects()
        {
            CombatEffectEpoch++;

            SpellEffect[] spells = FindObjectsByType<SpellEffect>();
            for (int i = 0; i < spells.Length; i++)
                if (spells[i] != null) Destroy(spells[i].gameObject);

            BalloonDeathBomb[] bombs = FindObjectsByType<BalloonDeathBomb>();
            for (int i = 0; i < bombs.Length; i++)
                if (bombs[i] != null) Destroy(bombs[i].gameObject);

            WeaponProjectile[] weapons = FindObjectsByType<WeaponProjectile>();
            for (int i = 0; i < weapons.Length; i++)
                if (weapons[i] != null) Destroy(weapons[i].gameObject);

            SimpleProjectile[] simple = FindObjectsByType<SimpleProjectile>();
            for (int i = 0; i < simple.Length; i++)
                if (simple[i] != null) Destroy(simple[i].gameObject);

            SplashProjectile[] splash = FindObjectsByType<SplashProjectile>();
            for (int i = 0; i < splash.Length; i++)
                if (splash[i] != null) Destroy(splash[i].gameObject);
        }

        private void CleanupEndedMatchModels()
        {
            // Match is over: delete generated unit/building models and free their shared materials.
            List<UnitController> units = UnitController.ActiveUnits;
            for (int i = 0; i < units.Count; i++)
            {
                UnitController unit = units[i];
                if (unit != null) unit.DestroyVisualModels();
            }

            TroopVisuals.ClearMaterialCaches();
            BuildingVisuals.ClearMaterialCache();
        }

        /// <summary>Client-side presentation mode (networked match): stops local timer/elixir/tiebreaker simulation.</summary>
        public void EnableNetworkPresentation()
        {
            _networkPresentation = true;
            Phase = MatchPhase.Regulation;
            RemainingTime = matchDurationSeconds;
            CurrentElixirFloat = Mathf.Clamp(startingElixir, 0f, maxElixir);
            PlayerScore = 0;
            EnemyScore = 0;
            Winner = null;
            IsDraw = false;

            OnPhaseChanged?.Invoke(Phase);
            OnScoreChanged?.Invoke(PlayerScore, EnemyScore);
            OnTimerChanged?.Invoke(RemainingTime, IsDoubleElixir);
            OnElixirChanged?.Invoke(CurrentElixirFloat, maxElixir, IsDoubleElixir);
        }

        /// <summary>Applies authoritative host match state on the client (local player's perspective).</summary>
        public void ApplyNetworkState(MatchPhase phase, float remaining, int playerScore, int enemyScore, float elixir)
        {
            if (!_networkPresentation) return;

            if (Phase != phase)
            {
                Phase = phase;
                OnPhaseChanged?.Invoke(Phase);
            }

            RemainingTime = Mathf.Max(0f, remaining);
            OnTimerChanged?.Invoke(RemainingTime, IsDoubleElixir);

            playerScore = Mathf.Max(0, playerScore);
            enemyScore = Mathf.Max(0, enemyScore);
            if (PlayerScore != playerScore || EnemyScore != enemyScore)
            {
                PlayerScore = playerScore;
                EnemyScore = enemyScore;
                OnScoreChanged?.Invoke(PlayerScore, EnemyScore);
            }

            CurrentElixirFloat = Mathf.Clamp(elixir, 0f, maxElixir);
            OnElixirChanged?.Invoke(CurrentElixirFloat, maxElixir, IsDoubleElixir);
        }

        /// <summary>Applies authoritative match end on the client; localWinner uses local perspective (local win = Player).</summary>
        public void ApplyNetworkEnded(TeamSide? localWinner, int playerScore, int enemyScore)
        {
            if (Phase == MatchPhase.Ended) return;

            _networkPresentation = true;
            Phase = MatchPhase.Ended;
            RemainingTime = 0f;
            Winner = localWinner;
            IsDraw = !localWinner.HasValue;
            PlayerScore = Mathf.Max(0, playerScore);
            EnemyScore = Mathf.Max(0, enemyScore);
            CancelInFlightEffects();

            OnPhaseChanged?.Invoke(Phase);
            OnScoreChanged?.Invoke(PlayerScore, EnemyScore);
            OnMatchEnded?.Invoke(localWinner, PlayerScore, EnemyScore);
        }

        public bool CanAfford(int cost)
        {
            return IsMatchActive && CurrentElixir >= cost;
        }

        public bool TrySpendElixir(int cost)
        {
            if (!CanAfford(cost)) return false;

            CurrentElixirFloat = Mathf.Max(0f, CurrentElixirFloat - cost);
            OnElixirChanged?.Invoke(CurrentElixirFloat, maxElixir, IsDoubleElixir);
            return true;
        }
    }
}
