using System.Collections.Generic;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Core
{
    /// <summary>
    /// Level definition holding predetermined player and AI decks plus wave pacing.
    /// </summary>
    [CreateAssetMenu(fileName = "LevelData", menuName = "ClashRoyale/Level Data")]
    public class LevelData : ScriptableObject
    {
        public int levelNumber = 1;
        public string levelName = "Level 1";
        public string description = "Arena 1 — Starter Clash";
        public string arenaSceneName = "SampleScene";

        [Header("Decks")]
        public List<UnitStats> playerDeck = new List<UnitStats>();
        public List<UnitStats> enemyDeck = new List<UnitStats>();

        [Header("AI Pacing")]
        public float enemySpawnInterval = 8f;
        public float enemyInitialDelay = 2f;
    }
}
