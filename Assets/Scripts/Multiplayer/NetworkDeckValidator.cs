using System;
using System.Collections.Generic;
using System.Text;
using ClashRoyale.Core;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Multiplayer
{
    /// <summary>
    /// Validates and resolves networked 8-card decks against the CardDatabase.
    /// Card IDs are UnitStats.unitName (unique per card asset).
    /// </summary>
    public static class NetworkDeckValidator
    {
        public const int DeckSize = 8;
        public const int MaxPlayerNameLength = 16;
        public const string FallbackPlayerName = "PLAYER";
        public const string FallbackGuestName = "GUEST";
        public const string FallbackHostName = "HOST";

        public static Dictionary<string, UnitStats> BuildCatalogMap(CardDatabase database)
        {
            var map = new Dictionary<string, UnitStats>(StringComparer.Ordinal);
            if (database == null || database.allCards == null) return map;

            for (int i = 0; i < database.allCards.Count; i++)
            {
                UnitStats card = database.allCards[i];
                if (card == null || string.IsNullOrEmpty(card.unitName)) continue;
                if (!map.ContainsKey(card.unitName)) map.Add(card.unitName, card);
            }

            return map;
        }

        public static string[] GetDeckIds(IList<UnitStats> deck)
        {
            if (deck == null) return Array.Empty<string>();
            var ids = new string[deck.Count];
            for (int i = 0; i < deck.Count; i++)
            {
                ids[i] = deck[i] != null ? deck[i].unitName : string.Empty;
            }
            return ids;
        }

        public static bool TryValidateDeckIds(string[] deckCardIds, CardDatabase database, out string error)
        {
            error = null;

            if (database == null || database.allCards == null || database.allCards.Count == 0)
            {
                error = "CARD DATABASE MISSING.";
                return false;
            }

            if (deckCardIds == null || deckCardIds.Length != DeckSize)
            {
                error = $"DECK MUST HAVE EXACTLY {DeckSize} CARDS.";
                return false;
            }

            Dictionary<string, UnitStats> catalog = BuildCatalogMap(database);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < deckCardIds.Length; i++)
            {
                string id = deckCardIds[i];

                if (string.IsNullOrEmpty(id))
                {
                    error = "DECK CONTAINS AN EMPTY CARD.";
                    return false;
                }

                if (!catalog.ContainsKey(id))
                {
                    error = $"UNKNOWN CARD: {SanitizeForDisplay(id)}.";
                    return false;
                }

                if (!seen.Add(id))
                {
                    error = $"DUPLICATE CARD: {SanitizeForDisplay(id)}.";
                    return false;
                }
            }

            return true;
        }

        public static bool TryResolveDeck(string[] deckCardIds, CardDatabase database, out List<UnitStats> cards, out string error)
        {
            cards = null;
            if (!TryValidateDeckIds(deckCardIds, database, out error)) return false;

            Dictionary<string, UnitStats> catalog = BuildCatalogMap(database);
            cards = new List<UnitStats>(DeckSize);
            for (int i = 0; i < deckCardIds.Length; i++)
            {
                cards.Add(catalog[deckCardIds[i]]);
            }
            return true;
        }

        /// <summary>
        /// Keeps only uppercase ASCII letters, digits, spaces and a few safe symbols.
        /// The UI font (PressStart2P) has no Czech diacritics or lowercase glyphs.
        /// </summary>
        public static string SanitizePlayerName(string raw, string fallback = FallbackPlayerName)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return fallback;
            }

            var sb = new StringBuilder(MaxPlayerNameLength);
            bool lastWasSpace = true;

            for (int i = 0; i < raw.Length && sb.Length < MaxPlayerNameLength; i++)
            {
                char c = raw[i];
                if (c >= 'a' && c <= 'z')
                {
                    c = (char)(c - 32);
                }

                bool allowed = (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9')
                    || c == ' '
                    || c == '_'
                    || c == '-'
                    || c == '.';

                if (!allowed) continue;

                if (c == ' ')
                {
                    if (lastWasSpace) continue;
                    lastWasSpace = true;
                }
                else
                {
                    lastWasSpace = false;
                }

                sb.Append(c);
            }

            string cleaned = sb.ToString().Trim();
            return cleaned.Length > 0 ? cleaned : fallback;
        }

        /// <summary>
        /// Escapes or strips any non-ASCII / control characters from short strings shown in UI.
        /// </summary>
        public static string SanitizeForDisplay(string raw, int maxLength = 32)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;

            var sb = new StringBuilder(Mathf.Min(raw.Length, maxLength));
            for (int i = 0; i < raw.Length && sb.Length < maxLength; i++)
            {
                char c = raw[i];
                if (c >= 32 && c <= 126) sb.Append(char.ToUpperInvariant(c));
            }
            return sb.ToString();
        }
    }
}
