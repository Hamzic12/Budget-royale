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

        [Header("Footprint & Attraction")]
        [Tooltip("Square footprint in tiles (1 = one tile, 2 = 2x2 tiles). Buildings only.")]
        [Min(1)] public int footprintTiles = 1;
        [Tooltip("Extra tiles beyond the attacker's sight range in which this building is considered as a target.")]
        [Min(0f)] public float attractRangeBonus;
        [Tooltip("Distance discount applied when building-targeting troops (e.g. Hog Rider) pick a target. 0 = none.")]
        [Range(0f, 0.85f)] public float attractStrength;

        [Header("Mass & Collision (Unit Pushing)")]
        [Tooltip("Soft-collision weight for unit pushing. 0 = default by unit name (see EffectiveMass). Buildings/towers use 999.")]
        [Min(0f)] public float mass;
        [Tooltip("Soft-collision radius in tiles. 0 = default by unit name (see EffectiveCollisionRadius).")]
        [Min(0f)] public float collisionRadius;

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
        [Tooltip("Multiplies both movement speed and attack rate while inside the Rage zone (1.30 = +30%).")]
        public float rageSpeedMultiplier = 1.30f;

        [Header("Placeholder Visuals")]
        [Range(0.55f, 1.6f)] public float visualScale = 1f;
        public Color cardTint = new Color(0.28f, 0.52f, 0.92f, 1f);

        // Legacy/compatibility accessors
        public float aggroRange => sightRange;
        public float attackSpeed => hitSpeed > 0f ? 1f / hitSpeed : 1f;
        public float AttackCooldown => hitSpeed > 0f ? hitSpeed : 0.1f;
        public bool IsPossessable => category == CardCategory.Troop;
        public bool IsRanged => attackRange >= 2.2f && !isSuicideAttack;

        public float EffectiveMass => mass > 0f ? mass : GetDefaultMass();

        public float EffectiveCollisionRadius
        {
            get
            {
                float baseRadius = collisionRadius > 0f ? collisionRadius : GetDefaultCollisionRadius();
                if (category == CardCategory.Building) return baseRadius;

                // Collision radius follows the unit's visual size: small troops (Skeletons, Ice Spirit,
                // goblins) collide tighter than their table radius, big troops keep the table radius.
                return baseRadius * Mathf.Min(1f, visualScale);
            }
        }

        private float GetDefaultMass()
        {
            switch (unitName)
            {
                case "Skeletons": return 1f;
                case "Goblin":
                case "Goblin Gang":
                case "Spear Goblin":
                case "Ice Spirit": return 2f;
                case "Musketeer":
                case "Wizard":
                case "Witch":
                case "Princess":
                case "Ice Golem": return 4f;
                case "Knight":
                case "Elite Barbarians": return 5f;
                case "Hog Rider": return 6f;
                case "Mega Knight": return 15f;
                case "P.E.K.K.A": return 18f;
                case "Balloon": return 5f;
                case "Cannon": return 999f;
                default:
                    return category == CardCategory.Troop ? 5f : 999f;
            }
        }

        private float GetDefaultCollisionRadius()
        {
            if (category == CardCategory.Building)
            {
                return Mathf.Max(1, footprintTiles) * 0.5f;
            }

            switch (unitName)
            {
                case "Skeletons": return 0.35f;
                case "Spear Goblin": return 0.35f;
                case "Ice Spirit": return 0.35f;
                case "Goblin":
                case "Goblin Gang": return 0.40f;
                case "Musketeer":
                case "Wizard":
                case "Witch":
                case "Princess":
                case "Knight":
                case "Ice Golem":
                case "Elite Barbarians": return 0.50f;
                case "Hog Rider": return 0.60f;
                case "Mega Knight":
                case "P.E.K.K.A": return 0.75f;
                case "Balloon": return 0.60f;
                default: return 0.50f;
            }
        }

        public float movementSpeed
        {
            get
            {
                // Clash Royale-accurate speeds in tiles per second.
                switch (moveSpeedTier)
                {
                    case MoveSpeedTier.Slow: return 0.75f;
                    case MoveSpeedTier.Medium: return 1.0f;
                    case MoveSpeedTier.Fast: return 1.5f;
                    case MoveSpeedTier.VeryFast: return 2.0f;
                    default: return 0f;
                }
            }
        }
    }
}
