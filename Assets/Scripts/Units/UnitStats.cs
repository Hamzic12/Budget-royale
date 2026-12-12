using UnityEngine;

namespace ClashRoyale.Units
{
    public enum CardCategory
    {
        Troop,
        Building,
        Spell
    }

    public enum TargetType
    {
        Ground,
        AirAndGround,
        BuildingsOnly
    }

    public enum MoveSpeedTier
    {
        None = 0,
        Slow = 45,
        Medium = 60,
        Fast = 90,
        VeryFast = 120
    }

    /// <summary>
    /// Data-driven card and unit definition for Troops, Buildings (Cannon), and Spells.
    /// </summary>
    [CreateAssetMenu(fileName = "UnitStats", menuName = "ClashRoyale/Unit Stats")]
    public class UnitStats : ScriptableObject
    {
        [Header("Identity & Category")]
        public string unitName = "Knight";
        [Min(1)] public int elixirCost = 3;
        public CardCategory category = CardCategory.Troop;

        [Header("Combat Stats")]
        [Min(0f)] public float maxHealth = 1766f;
        [Min(0f)] public float damage = 202f;
        [Tooltip("Seconds between attacks (0 = single-use suicide attack)")]
        [Min(0f)] public float hitSpeed = 1.2f;
        [Min(0f)] public float attackRange = 1.2f;
        [Min(0f)] public float sightRange = 5.5f;
        public TargetType targetType = TargetType.Ground;
        [Min(0f)] public float splashRadius = 0f;

        [Header("Movement & Spawn")]
        public MoveSpeedTier moveSpeedTier = MoveSpeedTier.Medium;
        [Min(1)] public int spawnCount = 1;
        public bool isFlying;
        public bool canJumpRiver;
        public bool canDeployAnywhere;
        [Tooltip("Building lifetime in seconds (0 = permanent)")]
        public float lifetimeSeconds;

        [Header("Special Behaviors")]
        public bool isSuicideAttack;
        public float freezeDuration;
        public float deathDamage;
        public float deathSlowDuration;
        [Range(0f, 0.9f)] public float deathSlowAmount = 0.35f;
        public float spawnOrJumpDamage;
        public float minJumpRange;
        public float maxJumpRange;

        [Header("Secondary / Periodic Spawns")]
        public UnitStats secondarySpawnUnit;
        public int secondarySpawnCount;
        public float periodicSpawnInterval;

        [Header("Spell Properties")]
        public float spellRadius = 2.5f;
        public bool isLineKnockbackSpell;
        public float lineLength = 10.1f;
        public bool isRageSpell;
        public float rageDuration = 6f;
        public float rageSpeedMultiplier = 1.35f;

        [Header("Placeholder Visuals")]
        [Range(0.55f, 1.6f)] public float visualScale = 1f;
        public Color cardTint = new Color(0.28f, 0.52f, 0.92f, 1f);

        // Legacy/compatibility accessors
        public float aggroRange => sightRange;
        public float attackSpeed => hitSpeed > 0f ? 1f / hitSpeed : 1f;
        public float AttackCooldown => hitSpeed > 0f ? hitSpeed : 0.1f;
        public bool IsPossessable => category == CardCategory.Troop;
        public bool IsRanged => attackRange >= 2.2f && !isSuicideAttack;

        public float movementSpeed
        {
            get
            {
                switch (moveSpeedTier)
                {
                    case MoveSpeedTier.Slow: return 1.9f;
                    case MoveSpeedTier.Medium: return 2.5f;
                    case MoveSpeedTier.Fast: return 3.8f;
                    case MoveSpeedTier.VeryFast: return 5.0f;
                    default: return 0f;
                }
            }
        }
    }
}
