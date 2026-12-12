using System;
using System.Collections.Generic;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Core
{
    [Serializable]
    public class DeckPreset
    {
        public string presetName;
        public List<UnitStats> cards = new List<UnitStats>();
    }

    /// <summary>
    /// Central card catalog (all playable cards) and the 3 preset 8-card decks.
    /// </summary>
    [CreateAssetMenu(fileName = "CardDatabase", menuName = "ClashRoyale/Card Database")]
    public class CardDatabase : ScriptableObject
    {
        public List<UnitStats> allCards = new List<UnitStats>();
        public List<DeckPreset> presets = new List<DeckPreset>();

        public DeckPreset GetPreset(string presetName)
        {
            for (int i = 0; i < presets.Count; i++)
            {
                if (presets[i] != null && presets[i].presetName == presetName)
                {
                    return presets[i];
                }
            }
            return null;
        }
    }
}
