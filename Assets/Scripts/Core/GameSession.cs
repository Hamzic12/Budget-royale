using System.Collections.Generic;
using ClashRoyale.Units;

namespace ClashRoyale.Core
{
    /// <summary>
    /// Carries the selected level, active 8-card deck, custom deck, and menu return state across scenes.
    /// </summary>
    public static class GameSession
    {
        public static LevelData CurrentLevel { get; set; }
        public static List<UnitStats> ActiveDeck { get; set; } = new List<UnitStats>();
        public static List<UnitStats> CustomDeck { get; set; } = new List<UnitStats>();
        public static CardDatabase Database { get; set; }
        public static bool OpenLevelsOnMenuLoad { get; set; }
    }
}
