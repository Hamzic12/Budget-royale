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
        public int PlayerScore { get; private set; }
        public int EnemyScore { get; private set; }
        public TeamSide? Winner { get; private set; }

        // Tiebreaker is fully playable too (triple elixir + tower drain): units, towers,
        // AI and possession must keep working - only Ended stops the match.
        public bool IsMatchActive => Phase == MatchPhase.Regulation || Phase == MatchPhase.Overtime || Phase == MatchPhase.Tiebreaker;
        public bool IsDoubleElixir => Phase != MatchPhase.Regulation || RemainingTime <= doubleElixirThresholdSeconds;

        public event Action<float, bool> OnTimerChanged;
        public event Action<float, int, bool> OnElixirChanged;
        public event Action<MatchPhase> OnPhaseChanged;
        public event Action<int, int> OnScoreChanged;
        public event Action<TeamSide, int, int> OnMatchEnded;

        private void Awake()
        {
            ResetMatch();
        }

        public void ResetMatch()
        {
            Phase = MatchPhase.Regulation;
            RemainingTime = matchDurationSeconds;
            CurrentElixirFloat = Mathf.Clamp(startingElixir, 0f, maxElixir);
            PlayerScore = 0;
            EnemyScore = 0;
            Winner = null;

            OnPhaseChanged?.Invoke(Phase);
            OnScoreChanged?.Invoke(PlayerScore, EnemyScore);
            OnTimerChanged?.Invoke(RemainingTime, IsDoubleElixir);
            OnElixirChanged?.Invoke(CurrentElixirFloat, maxElixir, IsDoubleElixir);
        }

        private void Update()
        {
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
                float interval = IsDoubleElixir ? doubleElixirRegenInterval : normalRegenInterval;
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
            OnPhaseChanged?.Invoke(Phase);
            OnTimerChanged?.Invoke(RemainingTime, true);
        }

        private void UpdateTiebreakerDrain()
        {
            // Tiebreaker elixir regenerates at triple rate (the 3x on the HUD drop).
            if (CurrentElixirFloat < maxElixir)
            {
                CurrentElixirFloat = Mathf.Min(maxElixir, CurrentElixirFloat + Time.deltaTime / (normalRegenInterval / 3f));
                OnElixirChanged?.Invoke(CurrentElixirFloat, maxElixir, true);
            }

            float drain = tiebreakerDrainPerSecond * Time.deltaTime;
            if (drain <= 0f) return;

            // Find lowest-HP tower first so if two towers would hit 0 on the same frame,
            // the one that genuinely had lower HP dies first.
            var towers = TowerController.ActiveTowers;
            if (towers.Count == 0) return;

            TowerController lowestTower = null;
            float lowestHp = float.MaxValue;
            for (int i = 0; i < towers.Count; i++)
            {
                TowerController t = towers[i];
                if (t != null && t.IsAlive && t.Health.CurrentHealth < lowestHp)
                {
                    lowestHp = t.Health.CurrentHealth;
                    lowestTower = t;
                }
            }

            // Apply simultaneous drain to all towers, starting with the lowest-HP tower
            if (lowestTower != null)
            {
                lowestTower.Health.TakeDamage(drain);
                if (Phase == MatchPhase.Ended) return;
            }

            for (int i = towers.Count - 1; i >= 0; i--)
            {
                if (Phase == MatchPhase.Ended) return;
                if (i >= towers.Count) continue;

                TowerController t = towers[i];
                if (t == null || t == lowestTower || !t.IsAlive) continue;
                t.Health.TakeDamage(drain);
            }
        }

        public void RegisterTowerDeath(TowerController destroyedTower)
        {
            if (destroyedTower == null || Phase == MatchPhase.Ended) return;

            TeamSide scoringTeam = destroyedTower.Team == TeamSide.Player
                ? TeamSide.Enemy
                : TeamSide.Player;

            if (destroyedTower.IsKingTower)
            {
                if (scoringTeam == TeamSide.Player) PlayerScore = 3;
                else EnemyScore = 3;

                OnScoreChanged?.Invoke(PlayerScore, EnemyScore);
                EndMatch(scoringTeam);
                return;
            }

            if (scoringTeam == TeamSide.Player) PlayerScore = Mathf.Min(3, PlayerScore + 1);
            else EnemyScore = Mathf.Min(3, EnemyScore + 1);

            OnScoreChanged?.Invoke(PlayerScore, EnemyScore);

            if (Phase == MatchPhase.Overtime || Phase == MatchPhase.Tiebreaker)
            {
                EndMatch(scoringTeam);
            }
        }

        private void EndMatch(TeamSide winner)
        {
            if (Phase == MatchPhase.Ended) return;
            Phase = MatchPhase.Ended;
            Winner = winner;
            CleanupEndedMatchModels();
            OnPhaseChanged?.Invoke(Phase);
            OnMatchEnded?.Invoke(winner, PlayerScore, EnemyScore);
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
