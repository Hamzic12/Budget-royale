using System.Collections.Generic;
using ClashRoyale.Combat;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Multiplayer;
using ClashRoyale.Player;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

namespace ClashRoyale.Units
{
    /// <summary>
    /// Controls Troops (ground, flying, river-jumping, splash, special behaviors), Buildings (Cannon),
    /// and First-Person player possession with full stat inheritance.
    /// </summary>
    [RequireComponent(typeof(HealthComponent))]
    [RequireComponent(typeof(NavMeshAgent))]
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(CapsuleCollider))]
    public class UnitController : MonoBehaviour
    {
        public static readonly List<UnitController> ActiveUnits = new List<UnitController>();

        // Mega Knight covers the jump distance at this speed (tiles per second).
        private const float MegaKnightJumpSpeed = 4f;
        // Deploy entrance: he drops from above the arena onto the deploy tile.
        private const float MegaKnightDeployDropHeight = 5.2f;
        private const float MegaKnightDeployDropDuration = 0.5f;
        private const float MegaKnightLandSquashDuration = 0.26f;
        // A Mega Knight slam fills almost the whole attack cycle; this is the beat of rest left over.
        // Melee attack animations span the whole cooldown minus this rest beat at the end.
        private const float AttackRestSeconds = 0.2f;

        // Deadlock safety: if a moving unit that is not in attack range of its target
        // moves less than AntiStuckMoveThreshold within AntiStuckWindow, give it a short
        // one-shot sideways impulse perpendicular to its target direction.
        private const float AntiStuckWindow = 0.25f;
        private const float AntiStuckMoveThreshold = 0.05f;
        private const float AntiStuckImpulseDistance = 0.4f;
        private const float AntiStuckCooldownSeconds = 0.5f;

        [Header("Configuration")]
        [SerializeField] private UnitStats stats;
        [SerializeField] private TeamSide team = TeamSide.Player;

        [Header("Visual References")]
        [SerializeField] private Renderer bodyRenderer;
        [SerializeField] private Renderer visorRenderer;
        [SerializeField] private GameObject possessionRing;
        [SerializeField] private Transform visualRoot;

        private HealthComponent _health;
        private NavMeshAgent _agent;
        private ArenaGrid _arenaGrid;
        private Vector2Int _footprintOrigin;
        private bool _footprintOccupied;
        private Rigidbody _rb;
        private CapsuleCollider _capsuleCollider;
        private NavMeshObstacle _obstacle;
        private MatchManager _matchManager;
        private float _tileSize = 1f;

        private float _attackTimer;
        private float _attackAnimTimer;
        private float _attackAnimDuration = 0.42f;
        private Vector3 _pendingSlamPoint;
        private HealthComponent _pendingSlamTarget;
        private float _pendingSlamTimer;
        private bool _pendingSlamQueued;
        private HealthComponent _pendingHitTarget;
        private float _pendingHitTimer;
        private float _pendingHitWindup;
        private bool _pendingHitQueued;
        private float _periodicSpawnTimer;
        private Vector3 _manualMoveInput;
        private MaterialPropertyBlock _propBlock;

        private Transform _aimPivot;
        private UnitStats _buildingVisualStats;
        private GameObject _buildingModelRoot;
        private UnitStats _troopVisualStats;
        private TeamSide _troopVisualTeam;
        private GameObject _troopModelRoot;
        // True when the current troop model came from the Blender FBX set (authored
        // size, weapon rest pose kept, no visualScale multiplier).
        private bool _isFbxModel;
        private bool _isFbxBuilding;
        private Quaternion _aimPivotRestLocal = Quaternion.identity;
        // FBX building (Cannon) muzzle node: projectiles/flash spawn exactly at the
        // barrel tip instead of transform.forward (buildings never rotate their root
        // transform, so that always pointed +Z - enemy Cannons shot out of their rear).
        private Transform _buildingMuzzle;
        // Yaw of the FBX turret's rest barrel direction in world space, captured at
        // build time. Enemy units spawn rotated 180 (AI spawner), so their Cannon
        // barrel rests pointing -Z instead of +Z; the aim formula adds this offset
        // so the barrel still lands on the target for either spawn rotation.
        private float _aimYawOffset;
        private GameObject _placeholderBodyGo;
        private GameObject _placeholderVisorGo;

        private UnitController _lockedUnit;
        private TowerController _lockedTower;
        private UnitController _spawnParent;
        private UnitController _minionPrefab;
        private bool _isCommittedToTower;
        // Lane this unit was deployed in: its tower target is that lane's Princess Tower
        // (then the King, then the other Princess). Prevents troops from crossing the
        // whole arena to hunt the other lane's tower once their own Princess falls.
        private LaneSide _laneSide = LaneSide.Right;

        private GameObject _possessPromptRoot;
        private Camera _mainCamera;

        // Status effects
        private float _freezeTimer;
        private float _slowTimer;
        private float _slowAmount;
        private float _rageTimer;
        private float _rageMultiplier = 1f;
        private Color _rageTint = new Color(0.75f, 0.2f, 0.88f);
        // Visual freeze timer (ApplyFreeze sources only) driving the light-blue
        // status coating; below the rage fields for the coating itself.
        private float _visualFreezeTimer;
        private static readonly Color IceTint = new Color(0.55f, 0.85f, 1f);
        // Slow uses the same ice family but lighter/subtler than freeze.
        private float _visualSlowTimer;
        private static readonly Color SlowTint = new Color(0.78f, 0.93f, 1f);
        // Status coating (rage pink / freeze light blue): per-renderer original
        // colours + property blocks, applied only while a status runs and cleared
        // the moment it expires. Freeze wins over rage when both are active.
        private readonly List<Renderer> _coatRenderers = new List<Renderer>();
        private readonly List<Color> _coatOriginalColors = new List<Color>();
        private MaterialPropertyBlock _ragePropBlock;
        private bool _rageCoated;
        private float _modelTopHeight = -1f;

        // Jump state (Hog Rider river jump / Mega Knight jump)
        private bool _isJumping;
        private Vector3 _jumpStart;
        private Vector3 _jumpEnd;
        private float _jumpElapsed;
        private float _jumpDuration;
        private bool _jumpDealsImpactDamage;
        private bool _jumpIsDeployDrop;
        private float _jumpGroundY;
        private float _landSquashTimer;
        private float _jumpCooldownTimer;
        private float _riverJumpCooldown;
        private float _stuckTimer;
        private float _unstuckCooldown;
        private float _unstuckTimer;
        private Vector3 _unstuckDestination;
        private Vector3 _lastNavDestination;
        private bool _hasNavDestination;
        private Vector3 _stuckSamplePos;
        private float _antiStuckTimer;
        private float _antiStuckCooldown;
        private Vector3 _antiStuckSamplePos;
        private bool _wantsToMove;
        private float _animPhase;
        private float _moveBlend;
        private float _moveBlendVelocity;
        private float _lean;
        private float _leanVelocity;
        private float _prevSpeed;
        private float _spawnAnimTimer;
        private Transform _legL;
        private Transform _legR;
        private Transform _armL;
        private Transform _armR;
        private Transform _headPart;
        private Quaternion _legLBaseRot;
        private Quaternion _legRBaseRot;
        private Quaternion _armLBaseRot;
        private Quaternion _armRBaseRot;
        private float _headBaseY;
        private Quaternion _headBaseRot;
        private Transform _weaponGroup;
        // 3P projectile spawn anchor on the actual weapon (arrow tip / palm orb /
        // staff skull), cached per ranged unit in CacheAnimParts.
        private Transform _weaponTip;
        private Vector3 _weaponBasePos;
        private Quaternion _weaponBaseRot;
        private Transform _megaArmL;
        private Transform _megaArmR;
        private Quaternion _megaArmLBaseRot;
        private Quaternion _megaArmRBaseRot;
        // Princess troop bow cycle: arrow parts + string under the Weapon node.
        private readonly System.Collections.Generic.List<Transform> _princessArrowParts = new System.Collections.Generic.List<Transform>();
        private readonly System.Collections.Generic.List<Vector3> _princessArrowBasePos = new System.Collections.Generic.List<Vector3>();
        private readonly System.Collections.Generic.List<(SkinnedMeshRenderer renderer, int index)> _drawRenderers =
            new System.Collections.Generic.List<(SkinnedMeshRenderer, int)>();
        // Held items that vanish on attack and return when ready (spear/bomb/orbs).
        private readonly System.Collections.Generic.List<Transform> _heldItemParts = new System.Collections.Generic.List<Transform>();
        private bool _iceExplosionOnLand;

        // Network puppet (Phase 2): client-side presentation driven by host snapshots.
        private bool _isNetworkPuppet;
        private bool _puppetMoving;
        private bool _awakeCompleted;
        private Vector3 _lastFramePosition;
        private bool _movingHint;
        // Phase 3: remote (guest) possession on the host, and local FP view over a client puppet.
        private bool _isRemotePossessed;
        private bool _networkPossessionView;
        private float _puppetAttackCycle;
        private float _puppetAttackCycleTarget;
        private float _puppetAttackCycleTime;
        private float _puppetAttackCycleRate;
        private float _puppetJumpProgress;
        private float _puppetJumpProgressTarget;
        private bool _puppetJumping;
        private Vector3 _puppetTargetPosition;
        private Quaternion _puppetTargetRotation = Quaternion.identity;
        private Vector3 _puppetSmoothVelocity;
        private Vector3 _puppetPlanarVelocity;
        private bool _hasPuppetTarget;

        public int NetworkId { get; private set; }
        public bool IsNetworkPuppet => _isNetworkPuppet;
        public bool IsNetworkPossessionView => _networkPossessionView;
        public bool IsRemotePossessed => _isRemotePossessed;
        public bool IsPuppetMovingHint => _isNetworkPuppet ? _puppetMoving : _movingHint;
        public float AttackAnimationRemaining => _attackAnimTimer;

        public void AssignNetworkId(int id)
        {
            NetworkId = id;
        }

        /// <summary>Client presentation mode: no local simulation, position/HP/animation come from the host.</summary>
        public void SetNetworkPuppet(bool puppet)
        {
            _isNetworkPuppet = puppet;
            if (_health != null) _health.SetNetworkPuppet(puppet);
            if (!puppet) return;

            IsPossessed = false;
            _isRemotePossessed = false;
            _networkPossessionView = false;
            _puppetMoving = false;
            _puppetAttackCycle = 0f;
            _puppetAttackCycleTarget = 0f;
            _puppetAttackCycleTime = 0f;
            _puppetAttackCycleRate = 0f;
            _puppetJumpProgress = 0f;
            _puppetJumpProgressTarget = 0f;
            _puppetJumping = false;
            _puppetTargetPosition = transform.position;
            _puppetTargetRotation = transform.rotation;
            _puppetSmoothVelocity = Vector3.zero;
            _puppetPlanarVelocity = Vector3.zero;
            _hasPuppetTarget = false;
            _manualMoveInput = Vector3.zero;
            _wantsToMove = false;
            _movingHint = false;
            if (_agent != null)
            {
                if (_agent.enabled && _agent.isOnNavMesh) _agent.ResetPath();
                _agent.enabled = false;
            }
            if (_rb != null) _rb.isKinematic = true;
            if (_capsuleCollider != null) _capsuleCollider.enabled = false;
        }

        /// <summary>Applies an authoritative snapshot to this puppet (position, facing, HP, attack pose).</summary>
        public void ApplyNetworkState(Vector3 position, float yawDegrees, float health, float attackRemaining, float attackDuration, bool moving,
            float attackCycle = 0f, float jumpProgress = 0f, bool jumping = false)
        {
            if (!_isNetworkPuppet) return;

            // Store the authoritative target; UpdateNetworkPuppet smooths toward it every frame
            // instead of stepping the transform at snapshot rate.
            bool teleport = !_hasPuppetTarget || (position - transform.position).sqrMagnitude > 16f;
            _puppetTargetPosition = position;
            if (!_networkPossessionView)
            {
                _puppetTargetRotation = Quaternion.Euler(0f, yawDegrees, 0f);
            }
            _hasPuppetTarget = true;
            if (teleport)
            {
                transform.position = position;
                _puppetSmoothVelocity = Vector3.zero;
                _puppetPlanarVelocity = Vector3.zero;
                if (!_networkPossessionView) transform.rotation = _puppetTargetRotation;
            }

            _puppetMoving = moving;

            _attackAnimDuration = Mathf.Max(0.01f, attackDuration);
            float hostRemaining = Mathf.Max(0f, attackRemaining);
            float diff = hostRemaining - _attackAnimTimer;
            if (diff > 0.05f || diff < -0.12f) _attackAnimTimer = hostRemaining;
            else _attackAnimTimer = Mathf.Lerp(_attackAnimTimer, hostRemaining, 0.35f);

            float cycle = Mathf.Clamp01(attackCycle);
            float now = Time.time;
            if (_puppetAttackCycleTime <= 0f)
            {
                _puppetAttackCycle = cycle;
            }
            else if (_puppetAttackCycleTarget > cycle + 0.15f)
            {
                // Host restarted the attack cooldown: snap to the new cycle.
                _puppetAttackCycle = cycle;
                _puppetAttackCycleRate = 0f;
            }
            else if (_puppetAttackCycleTime > 0f)
            {
                float netDt = now - _puppetAttackCycleTime;
                if (netDt > 0.001f)
                {
                    float rate = Mathf.Max(0f, (cycle - _puppetAttackCycleTarget) / netDt);
                    _puppetAttackCycleRate = Mathf.Lerp(_puppetAttackCycleRate, rate, 0.5f);
                }
                float drift = cycle - _puppetAttackCycle;
                if (Mathf.Abs(drift) > 0.25f) _puppetAttackCycle = Mathf.Lerp(_puppetAttackCycle, cycle, 0.5f);
            }
            _puppetAttackCycleTarget = cycle;
            _puppetAttackCycleTime = now;

            _puppetJumpProgressTarget = Mathf.Clamp01(jumpProgress);
            _puppetJumping = jumping;

            if (_health != null) _health.ApplyNetworkHealth(health);
        }

        private void UpdateNetworkPuppet(float dt)
        {
            if (!_hasPuppetTarget) return;
            if (!IsAlive) return;

            Vector3 before = transform.position;
            float smoothTime = _networkPossessionView ? 0.035f : 0.05f;
            transform.position = Vector3.SmoothDamp(
                transform.position, _puppetTargetPosition, ref _puppetSmoothVelocity,
                smoothTime, Mathf.Infinity, dt);
            _puppetPlanarVelocity = dt > 0.0001f ? (transform.position - before) / dt : Vector3.zero;
            _puppetPlanarVelocity.y = 0f;

            if (!_networkPossessionView)
            {
                float rotationBlend = 1f - Mathf.Exp(-dt * 22f);
                transform.rotation = Quaternion.Slerp(transform.rotation, _puppetTargetRotation, rotationBlend);
            }

            if (_attackAnimTimer > 0f) _attackAnimTimer = Mathf.Max(0f, _attackAnimTimer - dt);

            float cycleRate = _puppetAttackCycleRate > 0.0001f
                ? _puppetAttackCycleRate
                : 1f / (stats != null ? Mathf.Max(0.1f, stats.AttackCooldown) : 1f);
            _puppetAttackCycle = Mathf.MoveTowards(_puppetAttackCycle, 1f, dt * cycleRate);

            _puppetJumpProgress = Mathf.MoveTowards(_puppetJumpProgress, _puppetJumpProgressTarget, dt * 8f);
            if (!_puppetJumping && _puppetJumpProgress < 0.01f) _puppetJumpProgress = 0f;
        }

        /// <summary>Client puppet under local FP control: hide its world body/health bar and show the possession ring.</summary>
        public void SetNetworkPossessionView(bool active)
        {
            if (!_isNetworkPuppet) return;
            _networkPossessionView = active;
            if (visualRoot != null) visualRoot.gameObject.SetActive(!active);
            if (_health != null) _health.SetHealthBarVisible(!active);
            if (possessionRing != null) possessionRing.SetActive(active);
            if (active) SetPossessPromptVisible(false);
        }

        /// <summary>Local FP mouse-look yaw on a possessed puppet (skipped by snapshots while in possession view).</summary>
        public void SetPuppetYaw(float yawDegrees)
        {
            if (!_isNetworkPuppet || !_networkPossessionView) return;
            transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
        }

        public UnitStats Stats => stats;
        public TeamSide Team => team;
        /// <summary>Deterministic team index: Player = 0, Enemy = 1 (used for side-stepping).</summary>
        public int TeamId => team == TeamSide.Enemy ? 1 : 0;
        public HealthComponent Health => _health;
        public float MaxHealth => _health != null ? _health.MaxHealth : (stats != null ? stats.maxHealth : 0f);
        public float CurrentHealth => _health != null ? _health.CurrentHealth : 0f;
        public bool IsAlive => _health != null && _health.IsAlive;
        public bool IsPossessed { get; private set; }
        public bool IsPossessable => stats != null && stats.IsPossessable && IsAlive;
        public bool IsFrozen => _freezeTimer > 0f;
        /// <summary>Remaining deploy cooldown / stagger time in seconds.</summary>
        public float FreezeRemaining => _freezeTimer > 0f ? _freezeTimer : 0f;
        public UnitController LockedUnit => _lockedUnit;
        public TowerController LockedTower => _lockedTower;
        public UnitController SpawnParent => _spawnParent;

        public void SetSpawnParent(UnitController parent)
        {
            _spawnParent = parent;
        }
        public bool IsCommittedToTower => _isCommittedToTower;
        public bool IsFlyingUnit => stats != null && stats.isFlying;
        public bool IsMeleeUnit => stats != null && stats.category == CardCategory.Troop && !stats.IsRanged && !stats.isSuicideAttack;
        public bool IsBuildingUnit => stats != null && stats.category == CardCategory.Building;
        public bool IsJumping => _isNetworkPuppet ? _puppetJumping : _isJumping;
        public float JumpProgress => _isNetworkPuppet
            ? _puppetJumpProgress
            : (_isJumping ? Mathf.Clamp01(_jumpDuration > 0f ? _jumpElapsed / _jumpDuration : 1f) : 0f);
        public float AttackAnimationDuration => _attackAnimDuration;
        /// <summary>0 right after firing → 1 when the next attack is ready (attack-cooldown driven).</summary>
        public float AttackCycle01 => _isNetworkPuppet
            ? _puppetAttackCycle
            : (1f - Mathf.Clamp01(_attackTimer / Mathf.Max(0.1f, GetCurrentAttackCooldown())));
        private float AttackWeight => stats != null ? Mathf.Clamp01((stats.EffectiveMass - 1f) / 14f) : 0.35f;
        private bool IsMegaKnight => stats != null && stats.unitName == "Mega Knight";
        private bool IsFastWalker => stats != null && (stats.unitName == "Hog Rider" || stats.unitName == "Goblin"
            || stats.unitName == "Goblin Gang" || stats.unitName == "Elite Barbarians"
            || stats.unitName == "Skeletons" || stats.unitName == "Spear Goblin");
        private bool IsHeavyWalker => stats != null && (stats.unitName == "P.E.K.K.A" || stats.unitName == "Mega Knight"
            || stats.unitName == "Ice Golem");
        public float CollisionMass => stats != null ? stats.EffectiveMass : 5f;
        public float CollisionRadius => stats != null ? stats.EffectiveCollisionRadius : 0.5f;

        public bool IsInAttackState
        {
            get
            {
                if (!IsAlive || stats == null || IsPossessed || stats.category == CardCategory.Building) return false;
                if (_attackAnimTimer > 0f) return true;
                if (_lockedUnit != null && _lockedUnit.IsAlive &&
                    CalcUnitDistance(_lockedUnit) <= GetMeleeEngageRange(_lockedUnit))
                {
                    return true;
                }
                // Ranged troops count as attacking while ANY valid enemy is inside their
                // sight range (they stand and shoot instead of being shoved around), even
                // if that enemy isn't this unit's current lock.
                if (stats.IsRanged && FindNearestValidEnemyUnit(stats.sightRange, out _, out _) != null)
                {
                    return true;
                }
                if (_lockedTower != null && _lockedTower.IsAlive)
                {
                    float d = FlatDistance(transform.position, _lockedTower.GetClosestPoint(transform.position));
                    return d <= stats.attackRange + 0.15f;
                }
                return false;
            }
        }

        public Vector3 PlanarVelocity
        {
            get
            {
                if (_isNetworkPuppet)
                {
                    return _puppetPlanarVelocity;
                }
                Vector3 v = Vector3.zero;
                if (IsPossessed && _rb != null) v = _rb.linearVelocity;
                else if (stats != null && stats.isFlying)
                {
                    // Flying units move by transform in MoveToward (no NavMeshAgent).
                    float dt = Time.deltaTime;
                    if (dt > 0.0001f)
                    {
                        v = transform.position - _lastFramePosition;
                        v.y = 0f;
                        v /= dt;
                    }
                }
                else if (_agent != null && _agent.enabled) v = _agent.velocity;
                v.y = 0f;
                return v;
            }
        }

        /// <summary>Normalized planar direction from this unit toward its current target
        /// (locked unit/tower, else current nav destination, else velocity/forward).</summary>
        public Vector3 PlanarTargetDirection
        {
            get
            {
                Vector3 dir = Vector3.zero;
                if (_lockedTower != null && _lockedTower.IsAlive)
                {
                    dir = _lockedTower.GetClosestPoint(transform.position) - transform.position;
                }
                else if (_lockedUnit != null && _lockedUnit.IsAlive)
                {
                    dir = _lockedUnit.transform.position - transform.position;
                }
                else if (_hasNavDestination)
                {
                    dir = _lastNavDestination - transform.position;
                }
                dir.y = 0f;
                if (dir.sqrMagnitude < 0.0001f)
                {
                    dir = PlanarVelocity;
                    dir.y = 0f;
                }
                if (dir.sqrMagnitude < 0.0001f)
                {
                    dir = transform.forward;
                    dir.y = 0f;
                }
                return dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;
            }
        }

        private void Awake()
        {
            _health = GetComponent<HealthComponent>();
            _agent = GetComponent<NavMeshAgent>();
            _rb = GetComponent<Rigidbody>();
            _capsuleCollider = GetComponent<CapsuleCollider>();
            _matchManager = FindAnyObjectByType<MatchManager>();
            _propBlock = new MaterialPropertyBlock();
            UnitCollisionResolver.EnsureExists();

            ArenaGrid arenaGrid = FindAnyObjectByType<ArenaGrid>();
            if (arenaGrid != null)
            {
                _tileSize = Mathf.Max(0.01f, arenaGrid.TileSize);
            }

            if (bodyRenderer == null)
            {
                bodyRenderer = GetComponentInChildren<Renderer>();
            }
            if (visorRenderer == null && visualRoot != null)
            {
                Transform v = visualRoot.Find("Visor");
                if (v != null) visorRenderer = v.GetComponent<Renderer>();
            }

            if (bodyRenderer != null) _placeholderBodyGo = bodyRenderer.gameObject;
            if (visorRenderer != null) _placeholderVisorGo = visorRenderer.gameObject;

            ConfigurePhysics();
            CreatePossessPrompt();
            _health.OnDied += HandleDied;

            if (stats != null)
            {
                Initialize(team, stats);
            }

            if (possessionRing != null)
            {
                possessionRing.SetActive(false);
            }

            _awakeCompleted = true;
        }

        private void OnEnable()
        {
            if (!ActiveUnits.Contains(this))
            {
                ActiveUnits.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveUnits.Remove(this);
        }

        public void Initialize(TeamSide ownerTeam, UnitStats unitStats, bool triggerSpawnEffects = true)
        {
            team = ownerTeam;
            stats = unitStats;
            // Lane is fixed by the deploy position for the unit's whole life.
            _laneSide = transform.position.x < 0f ? LaneSide.Left : LaneSide.Right;

            if (_health == null) _health = GetComponent<HealthComponent>();
            if (_agent == null) _agent = GetComponent<NavMeshAgent>();

            if (stats != null)
            {
                _health.Initialize(team, stats.maxHealth);
                _periodicSpawnTimer = stats.periodicSpawnInterval;
                _stuckSamplePos = transform.position;
                _stuckTimer = 0f;
                _antiStuckSamplePos = transform.position;
                _antiStuckTimer = 0f;
                _antiStuckCooldown = 0f;

                // Deploy stun: troops cannot move, attack or spawn minions for a beat after landing.
                if (stats.category == CardCategory.Troop)
                {
                    _freezeTimer = Mathf.Max(_freezeTimer, 0.7f);
                }
            }

            ConfigureAgentOrBuilding();
            SetupBuildingVisual();
            SetupTroopVisual();
            MarkFootprintOccupiedIfBuilding();
            ApplyTeamVisuals();
            RefreshCoatingRenderers();
            _lastFramePosition = transform.position;

            if (_isNetworkPuppet)
            {
                _freezeTimer = 0f;
                _visualFreezeTimer = 0f;
                _slowTimer = 0f;
                _visualSlowTimer = 0f;
                _rageTimer = 0f;
                _rageMultiplier = 1f;
                _puppetMoving = false;
                _movingHint = false;
            }

            if (triggerSpawnEffects && stats != null && stats.spawnOrJumpDamage > 0f)
            {
                float radius = stats.splashRadius > 0f ? stats.splashRadius : 1.5f;
                if (IsMegaKnight)
                {
                    // Mega Knight deploy entrance: he drops from the sky onto the tile.
                    // Show the smash radius on the ground right away, then deal the splash
                    // damage, flash ring and radial pushback in UpdateJump when he lands.
                    Vector3 ground = transform.position;
                    SplashIndicator.Spawn(ground, radius, new Color(1f, 0.5f, 0.12f));
                    _spawnAnimTimer = 0f;
                    _landSquashTimer = 0f;
                    _jumpGroundY = ground.y;
                    _jumpIsDeployDrop = true;
                    _isJumping = true;
                    _hasNavDestination = false;
                    _jumpStart = new Vector3(ground.x, ground.y + MegaKnightDeployDropHeight, ground.z);
                    _jumpEnd = ground;
                    _jumpDuration = MegaKnightDeployDropDuration;
                    _jumpElapsed = 0f;
                    _jumpDealsImpactDamage = true;
                    // Preserve the post-landing deploy beat: the stun counts down while
                    // airborne, so extend it by the drop duration.
                    _freezeTimer = Mathf.Max(_freezeTimer, 0.7f + MegaKnightDeployDropDuration);
                    transform.position = _jumpStart;
                    if (_agent != null && _agent.enabled)
                    {
                        _agent.ResetPath();
                        _agent.enabled = false;
                    }
                }
                else
                {
                    SimpleProjectile.ApplySplashDamage(transform.position, radius, stats.spawnOrJumpDamage, team, stats.targetType);
                    SpellEffect.SpawnFlashRing(transform.position, radius, stats.cardTint, 0.25f);
                }
            }

            if (!_isNetworkPuppet && _awakeCompleted && NetworkMatchController.Instance != null && NetworkMatchController.IsHost)
            {
                NetworkMatchController.Instance.RegisterHostUnit(this);
            }
        }

        private void MarkFootprintOccupiedIfBuilding()
        {
            if (stats == null || stats.category != CardCategory.Building) return;

            if (_arenaGrid == null) _arenaGrid = FindAnyObjectByType<ArenaGrid>();
            if (_arenaGrid == null) return;

            int n = Mathf.Max(1, stats.footprintTiles);
            float offset = (n - 1) * 0.5f * _tileSize;
            Vector3 corner = transform.position - new Vector3(offset, 0f, offset);
            _footprintOrigin = _arenaGrid.WorldToGrid(corner);
            _arenaGrid.MarkFootprintOccupied(_footprintOrigin, n, gameObject);
            _footprintOccupied = true;
        }

        private void ClearFootprintOccupied()
        {
            if (!_footprintOccupied || _arenaGrid == null || stats == null) return;

            _arenaGrid.ClearFootprintOccupied(_footprintOrigin, Mathf.Max(1, stats.footprintTiles), gameObject);
            _footprintOccupied = false;
        }

        private void ConfigurePhysics()
        {
            _rb.useGravity = false;
            _rb.isKinematic = true;
            _rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
            _rb.constraints = RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionY;
        }

        private void ConfigureAgentOrBuilding()
        {
            if (stats == null) return;

            if (_isNetworkPuppet)
            {
                if (_agent != null)
                {
                    if (_agent.enabled && _agent.isOnNavMesh) _agent.ResetPath();
                    _agent.enabled = false;
                }
                return;
            }

            bool isBuilding = stats.category == CardCategory.Building;
            bool isFlying = stats.isFlying;

            if (isBuilding || isFlying)
            {
                if (_agent != null)
                {
                    if (_agent.enabled && _agent.isOnNavMesh) _agent.ResetPath();
                    _agent.enabled = false;
                }

                if (isBuilding)
                {
                    // Canonical collision width from the card (Cannon: 1.92 tiles). Model,
                    // capsule and pathing carve all derive from this single value.
                    float collisionWidth = BuildingVisuals.GetCannonCollisionWidth(stats);

                    // Unity carves the raw obstacle expanded by +0.5 tiles per side (agent
                    // radius + voxel rasterisation), so subtract that to make the carved hole
                    // exactly collisionWidth x collisionWidth (1.92): raw 0.92 -> hole 1.92.
                    // The hole stays inside the 3x3 deploy footprint and leaves the outer ring
                    // tile centres on the NavMesh. Destroying the Cannon removes the carve
                    // immediately (the obstacle lives on this object).
                    float obstacleWidth = Mathf.Max(0.1f, collisionWidth - 2f * BuildingVisuals.CarvingExpansionPerSide);
                    float obstacleHeight = Mathf.Max(2f, obstacleWidth);

                    _obstacle = GetComponent<NavMeshObstacle>();
                    if (_obstacle == null) _obstacle = gameObject.AddComponent<NavMeshObstacle>();
                    _obstacle.shape = NavMeshObstacleShape.Box;
                    _obstacle.size = new Vector3(obstacleWidth, obstacleHeight, obstacleWidth);
                    // Bottom sits below the navmesh plane so the carve always registers,
                    // even though the building root is placed at y = 0.04.
                    _obstacle.center = new Vector3(0f, 0.5f, 0f);
                    _obstacle.carving = true;
                    _obstacle.carveOnlyStationary = true;
                    _obstacle.carvingMoveThreshold = 0.1f;
                    _obstacle.carvingTimeToStationary = 0f;

                    if (_capsuleCollider != null)
                    {
                        // Collision/selection capsule matches the collision width exactly
                        // (radius = half width), not the full 3x3 deploy footprint.
                        _capsuleCollider.radius = collisionWidth * 0.5f;
                        _capsuleCollider.height = Mathf.Max(1.5f, collisionWidth);
                        _capsuleCollider.center = new Vector3(0f, _capsuleCollider.height * 0.5f, 0f);
                    }
                }
                return;
            }

            if (_agent != null)
            {
                _agent.enabled = true;
                _agent.speed = GetCurrentMoveSpeed();
                _agent.angularSpeed = 720f;
                _agent.acceleration = 24f;
                // Unit-vs-unit separation is handled by UnitCollisionResolver; the agent's own
                // avoidance makes converging units (e.g. Elite Barbarian pairs sharing a lane
                // and destination) yield to each other and stall mid-arena.
                _agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
                _agent.radius = Mathf.Clamp(stats.EffectiveCollisionRadius, 0.2f, 0.35f);
                _agent.height = 1.5f;
                // The AI stops the agent manually once the target is inside attack range
                // (EngageLockedUnit / EngageLockedTower). A large stoppingDistance made the
                // agent halt short of the range gate: against a carved tower a melee unit
                // (notably P.E.K.K.A, range 1.2) stopped at ~1.44 tiles, never attacked,
                // and looped in stuck recovery forever. Keep only a tiny final tolerance.
                _agent.stoppingDistance = 0.05f;
                // Hardening: only the baked walkable ground surface (area 0) is navigable,
                // so agents can never path onto wall tops or other decoration.
                _agent.areaMask = 1;
            }
        }

        private void SetupBuildingVisual()
        {
            if (stats == null || visualRoot == null) return;
            if (stats.category != CardCategory.Building) return;
            if (_buildingModelRoot != null && _buildingVisualStats == stats) return;

            ClearTroopVisual();
            DestroyVisualModel(_buildingModelRoot);
            _buildingModelRoot = null;
            _buildingVisualStats = stats;

            // Hide the generic capsule body/visor used by troops.
            if (_placeholderBodyGo != null) _placeholderBodyGo.SetActive(false);
            if (_placeholderVisorGo != null) _placeholderVisorGo.SetActive(false);

            GameObject model = new GameObject("BuildingModel");
            model.transform.SetParent(visualRoot, false);
            _buildingModelRoot = model;

            float collisionWidth = BuildingVisuals.GetCannonCollisionWidth(stats);
            BuildingVisuals.BuildCannon(model.transform, collisionWidth, team, out _aimPivot, out Renderer carriageRenderer);
            _isFbxBuilding = FbxModels.HasModel("Cannon");
            _buildingMuzzle = _isFbxBuilding ? FindDeep(model.transform, "MuzzleDark") : null;
            if (_aimPivot != null) _aimPivotRestLocal = _aimPivot.localRotation;
            _aimYawOffset = 0f;
            if (_isFbxBuilding && _aimPivot != null)
            {
                Vector3 restBarrel = _aimPivot.TransformDirection(Vector3.down);
                restBarrel.y = 0f;
                if (restBarrel.sqrMagnitude > 0.001f)
                {
                    _aimYawOffset = Mathf.Atan2(restBarrel.x, restBarrel.z) * Mathf.Rad2Deg;
                }
            }

            // Tint the carriage with the team colour and drop the troop visor reference.
            if (carriageRenderer != null) bodyRenderer = carriageRenderer;
            visorRenderer = null;
        }

        private void SetupTroopVisual()
        {
            if (stats == null || visualRoot == null) return;
            if (stats.category != CardCategory.Troop) return;

            // The prefab's serialized DefaultUnitStats builds a model during Awake, so rebuild
            // whenever the real stats or team arrive from the spawner. A container keeps the swap clean.
            if (_troopModelRoot != null && _troopVisualStats == stats && _troopVisualTeam == team) return;

            ClearBuildingVisual();
            DestroyVisualModel(_troopModelRoot);
            _troopModelRoot = null;
            _troopVisualStats = stats;
            _troopVisualTeam = team;

            // Replace the generic capsule/visor with the model for this character.
            if (_placeholderBodyGo != null) _placeholderBodyGo.SetActive(false);
            if (_placeholderVisorGo != null) _placeholderVisorGo.SetActive(false);

            GameObject model = new GameObject("TroopModel");
            model.transform.SetParent(visualRoot, false);
            _troopModelRoot = model;

            _isFbxModel = TroopVisuals.Build(stats, team, model.transform);
            CacheAnimParts(model.transform);
            _spawnAnimTimer = 0.28f;

            // The model carries its own palette, so skip the flat team/card tint pass.
            bodyRenderer = null;
            visorRenderer = null;
        }

        private void CacheAnimParts(Transform modelRoot)
        {
            ClearAnimParts();
            _legL = FindDeep(modelRoot, "LegL");
            _legR = FindDeep(modelRoot, "LegR");
            _armL = FindDeep(modelRoot, "ArmL");
            _armR = FindDeep(modelRoot, "ArmR");
            _headPart = FindDeep(modelRoot, "Head") ?? FindDeep(modelRoot, "Skull") ?? FindDeep(modelRoot, "RiderHead");

            if (_legL != null) _legLBaseRot = _legL.localRotation;
            if (_legR != null) _legRBaseRot = _legR.localRotation;
            if (_armL != null) _armLBaseRot = _armL.localRotation;
            if (_armR != null) _armRBaseRot = _armR.localRotation;
            if (_headPart != null)
            {
                _headBaseY = _headPart.localPosition.y;
                _headBaseRot = _headPart.localRotation;
            }

            // FBX models name the grip node "Weapon" (under ArmR); primitives use "WeaponGroup".
            _weaponGroup = FindDeep(modelRoot, "WeaponGroup") ?? FindDeep(modelRoot, "Weapon");
            if (_weaponGroup != null)
            {
                _weaponBaseRot = _weaponGroup.localRotation;
                _weaponBasePos = _weaponGroup.localPosition;
            }
            _megaArmL = FindDeep(modelRoot, "ArmGroupL");
            _megaArmR = FindDeep(modelRoot, "ArmGroupR");

            // 3P projectile spawn anchor: the actual arrow tip / palm flame orb /
            // staff skull of the FBX model (moves with the procedural arm animation).
            _weaponTip = null;
            if (stats != null)
            {
                switch (stats.unitName)
                {
                    case "Princess":
                        _weaponTip = FindDeep(modelRoot, "P_ArrowFlame") ?? FindDeep(modelRoot, "P_ArrowShaft");
                        break;
                    case "Wizard":
                        _weaponTip = FindDeep(modelRoot, "FlameCore_-1")
                            ?? FindDeep(modelRoot, "FlameOrb_-1")
                            ?? FindDeep(modelRoot, "FlameOrb_1");
                        break;
                    case "Witch":
                        _weaponTip = FindDeep(modelRoot, "WandSkull") ?? FindDeep(modelRoot, "WandJaw");
                        break;
                    case "Musketeer":
                        _weaponTip = FindDeep(modelRoot, "MusketMuzzle") ?? FindDeep(modelRoot, "Muzzle");
                        break;
                }
            }

            // Princess FBX bow: cache the arrow parts (shaft/flame/fletching under the
            // Weapon node only - quiver arrows on the back stay put) and every "Draw"
            // blendshape renderer for the bending string.
            _princessArrowParts.Clear();
            _princessArrowBasePos.Clear();
            _drawRenderers.Clear();
            if (stats != null && stats.unitName == "Princess" && _weaponGroup != null)
            {
                foreach (Transform t in _weaponGroup.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.Contains("ArrowShaft") || t.name.Contains("ArrowFlame") || t.name.Contains("Fletching"))
                    {
                        _princessArrowParts.Add(t);
                        _princessArrowBasePos.Add(t.localPosition);
                    }
                }

                FbxModels.CollectDrawRenderers(modelRoot.gameObject, _drawRenderers);
                // Authored rest pose is drawn - start at the idle draw weight.
                FbxModels.SetDrawWeight(_drawRenderers, 0.85f);
            }
            // Held items that vanish on attack and come back when ready again:
            // Spear Goblin's spear, Balloon's bomb, Wizard's flame orbs (both hands).
            _heldItemParts.Clear();
            if (stats != null)
            {
                if (stats.unitName == "Spear Goblin" && _weaponGroup != null)
                {
                    foreach (Transform t in _weaponGroup.GetComponentsInChildren<Transform>(true))
                        if (t.name == "SpearShaft" || t.name == "SpearTip") _heldItemParts.Add(t);
                }
                else if (stats.unitName == "Balloon" && _weaponGroup != null)
                {
                    foreach (Transform t in _weaponGroup.GetComponentsInChildren<Transform>(true))
                        if (t.name == "HeldBomb" || t.name == "BombCap" || t.name == "BombFuse" || t.name == "FuseSpark") _heldItemParts.Add(t);
                }
                else if (stats.unitName == "Wizard")
                {
                    foreach (Transform t in modelRoot.GetComponentsInChildren<Transform>(true))
                        if (t.name.StartsWith("Flame")) _heldItemParts.Add(t);
                }
            }

            // FBX Mega Knight swings from ArmL/ArmR shoulder pivots (WeaponL/R maces under them).
            if (stats != null && stats.unitName == "Mega Knight")
            {
                if (_megaArmL == null) _megaArmL = FindDeep(modelRoot, "ArmL");
                if (_megaArmR == null) _megaArmR = FindDeep(modelRoot, "ArmR");
            }
            if (_megaArmL != null) _megaArmLBaseRot = _megaArmL.localRotation;
            if (_megaArmR != null) _megaArmRBaseRot = _megaArmR.localRotation;
        }

        private void ClearAnimParts()
        {
            _legL = null;
            _legR = null;
            _armL = null;
            _armR = null;
            _headPart = null;
            _weaponGroup = null;
            _weaponTip = null;
            _megaArmL = null;
            _megaArmR = null;
            _drawRenderers.Clear();
            _heldItemParts.Clear();
        }

        private static Transform FindDeep(Transform root, string targetName)
        {
            if (root == null) return null;
            if (root.name == targetName) return root;
            foreach (Transform child in root)
            {
                Transform found = FindDeep(child, targetName);
                if (found != null) return found;
            }
            return null;
        }

        private void UpdateUnitModelAnimation()
        {
            if (_troopModelRoot == null || stats == null) return;

            Transform model = _troopModelRoot.transform;
            float dt = Time.deltaTime;

            // Spawn pop-in (ease-out-back scale).
            float baseScale = 1f;
            if (_spawnAnimTimer > 0f)
            {
                _spawnAnimTimer -= dt;
                float t = 1f - Mathf.Clamp01(_spawnAnimTimer / 0.28f);
                baseScale = Mathf.Max(0.01f, EaseOutBack(t));
            }

            // Landing squash for the Mega Knight's deploy drop (and jump landings):
            // momentary XZ bulge + Y flatten that eases back to normal.
            if (_landSquashTimer > 0f)
            {
                _landSquashTimer = Mathf.Max(0f, _landSquashTimer - dt);
                float st = 1f - _landSquashTimer / MegaKnightLandSquashDuration;
                float squash = Mathf.Sin(Mathf.Clamp01(st) * Mathf.PI) * 0.24f;
                model.localScale = new Vector3(
                    baseScale * (1f + squash * 0.55f),
                    baseScale * (1f - squash),
                    baseScale * (1f + squash * 0.55f));
            }
            else
            {
                model.localScale = Vector3.one * baseScale;
            }

            bool heavy = IsHeavyWalker;
            bool fast = IsFastWalker;
            float weight = AttackWeight;

            float speed = PlanarVelocity.magnitude;
            float speedNorm = Mathf.Clamp01(speed / 2f);

            // Smooth idle <-> walk blend: stopping at a target never snaps.
            _moveBlend = Mathf.SmoothDamp(_moveBlend, speedNorm, ref _moveBlendVelocity, 0.12f, Mathf.Infinity, dt);

            // Lean follows acceleration: fast troops throw themselves forward, heavies barely.
            float acceleration = dt > 0.0001f ? (speed - _prevSpeed) / dt : 0f;
            _prevSpeed = speed;
            float leanTarget = _moveBlend * (fast ? 17f : heavy ? 5f : 9.5f)
                + Mathf.Clamp(acceleration * 2.5f, -8f, 8f);
            _lean = Mathf.SmoothDamp(_lean, leanTarget, ref _leanVelocity, 0.18f, Mathf.Infinity, dt);

            // Stride cadence: heavies plod, light troops scamper.
            float cadence = heavy ? Mathf.Lerp(2.6f, 6.2f, speedNorm)
                : fast ? Mathf.Lerp(4.2f, 12.5f, speedNorm)
                : Mathf.Lerp(3.4f, 9f, speedNorm);
            _animPhase += dt * cadence;

            float swing = Mathf.Sin(_animPhase);
            float bounce = Mathf.Abs(swing);

            // Double-frequency bounce: lowest at each footfall, highest mid-step.
            float bobHeight = heavy ? 0.055f : fast ? 0.052f : 0.04f;
            float bob = bounce * bobHeight * _moveBlend
                + Mathf.Sin(Time.time * 1.7f) * 0.007f * (1f - _moveBlend);

            // Heavies roll from side to side; light troops skip and lean.
            float rollAmount = heavy ? 8f : fast ? 3.2f : 5f;
            float roll = swing * rollAmount * _moveBlend;

            // Chest counter-rotation opposite the leading leg (right leg -> shoulders left).
            float counterYaw = -swing * (fast ? 7f : heavy ? 4.5f : 5.5f) * _moveBlend;

            // Head/arms trail a beat behind the torso on heavy units.
            float lagPhase = _animPhase - (heavy ? 0.55f : 0.22f);
            float lagSwing = Mathf.Sin(lagPhase);
            float lagBounce = Mathf.Abs(lagSwing);

            // Three-phase attack pose with hit-stop.
            ProceduralAnim.SwingPose pose = default;
            bool attacking = _attackAnimTimer > 0f && IsMeleeUnit;
            if (attacking)
            {
                pose = ProceduralAnim.EvaluateSwing(_attackAnimDuration - _attackAnimTimer, _attackAnimDuration);
            }

            float wind = pose.Windup * (1f - pose.Strike);
            float strike = pose.Strike;
            float recovery = pose.Recovery;

            // Mega Knight jump: crouch on takeoff, arms raised overhead mid-air.
            // Deploy drop is the aerial entrance variant (no takeoff crouch; starts in the air).
            bool megaDeployDrop = _isJumping && _jumpIsDeployDrop && stats.unitName == "Mega Knight";
            bool megaJumping = IsJumping && !_jumpIsDeployDrop && stats.unitName == "Mega Knight";
            float crouch = 0f;
            if (megaJumping && JumpProgress < 0.15f) crouch = JumpProgress / 0.15f;

            float bodyPitch = 0f;
            float bodyYaw = 0f;
            float bodyLunge = 0f;
            // Arm-driven swing (weapon branch below), consumed by the walk-arm section.
            float attackArmX = 0f;
            bool attackBothArms = false;
            bool attackUsesArm = _attackAnimTimer > 0f && IsMeleeUnit && _weaponGroup != null;
            float bodyRise = 0f;
            float bodyDip = -0.025f * strike * (0.4f + weight);

            if (_megaArmL != null && _megaArmR != null)
            {
                float armX;
                float armZ;
                if (megaDeployDrop)
                {
                    // Falling entrance: haul both maces high overhead, then slam them down
                    // in front right as he touches down (damage lands on touchdown).
                    float jt = JumpProgress;
                    if (jt < 0.72f)
                    {
                        float k = ProceduralAnim.EaseOutCubic(jt / 0.72f);
                        armX = Mathf.Lerp(-70f, -168f, k);
                        armZ = Mathf.Lerp(10f, 34f, k);
                    }
                    else
                    {
                        float k = ProceduralAnim.EaseInCubic((jt - 0.72f) / 0.28f);
                        armX = Mathf.Lerp(-168f, -38f, k);
                        armZ = Mathf.Lerp(34f, 0f, k);
                    }
                    bodyPitch += -6f * Mathf.Sin(jt * Mathf.PI);
                }
                else if (_landSquashTimer > 0f)
                {
                    // Impact recovery: hold the slammed maces low, then ease back to rest
                    // while the body recovers from the landing squash.
                    float k = ProceduralAnim.EaseOutCubic(1f - Mathf.Clamp01(_landSquashTimer / MegaKnightLandSquashDuration));
                    armX = Mathf.Lerp(-38f, 0f, k);
                    armZ = 0f;
                    bodyDip -= 0.08f * Mathf.Sin(k * Mathf.PI);
                }
                else if (megaJumping)
                {
                    float jt = JumpProgress;
                    if (jt < 0.15f)
                    {
                        float k = ProceduralAnim.EaseOutCubic(jt / 0.15f);
                        armX = Mathf.Lerp(0f, 28f, k);
                        armZ = Mathf.Lerp(0f, 18f, k);
                    }
                    else if (jt < 0.8f)
                    {
                        float k = ProceduralAnim.EaseOutCubic((jt - 0.15f) / 0.65f);
                        armX = Mathf.Lerp(28f, -168f, k);
                        armZ = Mathf.Lerp(18f, 34f, Mathf.Sin(k * Mathf.PI));
                    }
                    else
                    {
                        float k = ProceduralAnim.EaseInCubic((jt - 0.8f) / 0.2f);
                        armX = Mathf.Lerp(-168f, -38f, k);
                        armZ = Mathf.Lerp(34f, 0f, k);
                    }
                    bodyPitch += -6f * Mathf.Sin(JumpProgress * Mathf.PI);
                }
                else
                {
                    // Overhead hammer smash: the whole straight arms rotate as one piece around
                    // the shoulders - fists rise behind the head on the long windup, then the
                    // arm axis drives down-forward into the ground in front of the body.
                    armX = -160f * wind - 38f * strike;
                    armZ = 10f * wind;
                    bodyRise = 0.07f * wind;
                    bodyDip -= 0.09f * strike;
                }

                _megaArmL.localRotation = _megaArmLBaseRot * Quaternion.Euler(armX, 0f, -armZ);
                _megaArmR.localRotation = _megaArmRBaseRot * Quaternion.Euler(armX, 0f, armZ);
            }
            else if (stats.unitName == "Ice Golem" && _armL != null && _armR != null)
            {
                // Mega-Knight style overhead crush: both gauntlets rise high behind the head
                // on a long windup, then drive down in front (damage lands on the impact frame).
                float armX = -158f * wind - 36f * strike;
                float armZ = 12f * wind;
                _armL.localRotation = _armLBaseRot * Quaternion.Euler(armX, 0f, armZ);
                _armR.localRotation = _armRBaseRot * Quaternion.Euler(armX, 0f, -armZ);
                bodyRise = 0.06f * wind;
                bodyDip -= 0.07f * strike;
            }
            else if (_weaponGroup != null)
            {
                // The swing comes from the arm + weapon moving up and down, never from the
                // body tilting. attackArmX drives the right arm (both arms for P.E.K.K.A's
                // two-handed sword) in the walk-arm section below; the weapon adds wrist snap.
                Vector3 weaponPos = _weaponBasePos;
                Vector3 weaponEuler = Vector3.zero;
                string name = stats.unitName;

                if (name == "Skeletons" || name == "Goblin" || name == "Goblin Gang")
                {
                    // Dagger pulled to the hip, then a sharp thrust.
                    attackArmX = -25f * wind - 10f * strike;
                    weaponPos += new Vector3(0f, -0.04f * wind, -0.14f * wind + 0.34f * strike);
                    weaponEuler = new Vector3(8f * wind - 22f * strike, -8f * wind + 7f * strike, 0f);
                }
                else if (name == "Knight")
                {
                    // Arm sweeps back on the windup, then chops forward and down; blade follows.
                    attackArmX = 35f * wind - 55f * strike;
                    weaponEuler = new Vector3(15f * wind + 72f * strike, -52f * wind + 42f * strike, 22f * wind - 34f * strike);
                }
                else if (name == "P.E.K.K.A")
                {
                    // Two-handed overhead sweep: both arms haul the sword back, then across and down.
                    attackArmX = 30f * wind - 50f * strike;
                    attackBothArms = true;
                    weaponEuler = new Vector3(25f * wind + 80f * strike, -95f * wind + 48f * strike, -12f * wind + 10f * strike);
                }
                else if (name == "Hog Rider" || name == "Elite Barbarians")
                {
                    // Hammer raised overhead by the arm, then smashed straight down.
                    attackArmX = -115f * wind - 25f * strike;
                    weaponEuler = new Vector3(-72f * wind + 108f * strike, 0f, 0f);
                }
                else
                {
                    attackArmX = -100f * wind - 30f * strike;
                    weaponEuler = new Vector3(-100f * wind + 75f * strike, 0f, 0f);
                }

                if (_isFbxModel && (name == "Goblin" || name == "Goblin Gang"))
                {
                    // Stab, don't swing: cock back on the windup, then thrust the arm
                    // and the dagger straight forward on the strike frame.
                    attackArmX = 25f * wind - 55f * strike;
                    _weaponGroup.localPosition = _weaponBasePos + new Vector3(0f, -0.28f * strike, 0f);
                }

                // FBX weapons keep their authored grip/rest pose; the shoulder swing
                // (attackArmX below) carries them. Primitive weapons get the wrist snap.
                if (!_isFbxModel)
                {
                    _weaponGroup.localPosition = weaponPos;
                    _weaponGroup.localRotation = _weaponBaseRot * Quaternion.Euler(weaponEuler);
                }
            }
            else
            {
                // No weapon to swing: the body stays upright (no tilt fake-swing).
            }

            model.localPosition = new Vector3(0f, bob - crouch * 0.12f + bodyDip + bodyRise, bodyLunge);
            model.localRotation = Quaternion.Euler(_lean + bodyPitch, counterYaw + bodyYaw, roll);

            // Legs: opposed stride, wider and faster on light troops.
            float legSwing = swing * (fast ? 34f : heavy ? 20f : 27f) * _moveBlend;
            if (_legL != null) _legL.localRotation = _legLBaseRot * Quaternion.Euler(legSwing, 0f, 0f);
            if (_legR != null) _legR.localRotation = _legRBaseRot * Quaternion.Euler(-legSwing, 0f, 0f);

            // Arms: counter-swing with a slight inward cross, lagging on heavies. While a melee
            // attack is playing, the sword arm instead follows the attack swing (up/down),
            // so the weapon stays gripped in the hand the whole swing.
            if (_megaArmL == null && stats.unitName != "Ice Golem")
            {
                if (stats.unitName == "Musketeer" && _armL != null && _armR != null)
                {
                    // Both hands raised to the musket at the chest: right hand on the stock
                    // grip low by the body, left hand forward under the barrel.
                    _armL.localRotation = _armLBaseRot * Quaternion.Euler(-58f, 0f, 38f);
                    _armR.localRotation = _armRBaseRot * Quaternion.Euler(-20f, 0f, -38f);
                }
                else
                {
                    float armSwingBase = heavy ? lagSwing : swing;
                    float armSwing = armSwingBase * (fast ? 26f : 22f) * _moveBlend;
                    float inward = (fast ? 5f : heavy ? 9f : 6f) * _moveBlend;
                    if (_armL != null)
                    {
                        float leftX = attackBothArms && attackUsesArm ? attackArmX : -armSwing;
                        _armL.localRotation = _armLBaseRot * Quaternion.Euler(leftX, 0f, inward);
                    }
                    if (_armR != null)
                    {
                        float rightX = attackUsesArm ? attackArmX : armSwing;
                        _armR.localRotation = _armRBaseRot * Quaternion.Euler(rightX, 0f, -inward);
                    }
                }
            }

            // Princess troop bow cycle via the "Draw" blendshape (UNITY_BOW_GUIDE):
            // idle weight 0.85 (authored drawn pose), deepening to 1.0 through the
            // draw window, snapping to 0 (straight string) on release with the arrow
            // hidden, then re-nocking. The string mesh bends itself - tips never detach.
            // NOTE: in the FBX hierarchy the arrow runs along Weapon-local -Y (world
            // forward), so drawing back is local +Y - not Z.
            if (stats.unitName == "Princess" && _princessArrowParts.Count > 0)
            {
                bool engaged = false;
                bool hasTarget = false;
                if (_lockedUnit != null && _lockedUnit.IsAlive)
                {
                    hasTarget = true;
                    engaged = CalcUnitDistance(_lockedUnit) <= stats.attackRange + 0.15f;
                }
                else if (_lockedTower != null && _lockedTower.IsAlive)
                {
                    hasTarget = true;
                    engaged = FlatDistance(transform.position, _lockedTower.GetClosestPoint(transform.position)) <= stats.attackRange + 0.15f;
                }

                float drawWeight = 0.85f;
                bool arrowVisible = true;
                float arrowPull = 0f;
                if (engaged)
                {
                    float cooldown = Mathf.Max(0.1f, GetCurrentAttackCooldown());
                    float cycle = 1f - Mathf.Clamp01(_attackTimer / cooldown);
                    const float drawStart = 0.6f;
                    float drawT = Mathf.Clamp01((cycle - drawStart) / (1f - drawStart));
                    float d = drawT * drawT * (3f - 2f * drawT);
                    drawWeight = cycle < drawStart ? 0f : Mathf.Lerp(0.85f, 1f, d);
                    arrowVisible = cycle >= drawStart;
                    // Arrow tail stays exactly on the string midpoint: the string centre
                    // moves 0.34 m between straight (0) and full draw (1), and the arrow
                    // is authored nocked at the 0.85 pose - only the excess pulls it back.
                    arrowPull = Mathf.Max(0f, drawWeight - 0.85f) * 0.34f;

                    // Bow arm (ArmL) holds the authored pose; draw hand (ArmR) pulls
                    // back a touch more as the draw deepens, then snaps at release.
                    if (_armL != null) _armL.localRotation = _armLBaseRot;
                    if (_armR != null) _armR.localRotation = _armRBaseRot * Quaternion.Euler(-12f * d, 0f, 0f);
                }
                else if (hasTarget)
                {
                    // Approaching: both arms hold the authored drawn pose (no sword swing).
                    if (_armL != null) _armL.localRotation = _armLBaseRot;
                    if (_armR != null) _armR.localRotation = _armRBaseRot;
                }

                FbxModels.SetDrawWeight(_drawRenderers, drawWeight);
                for (int i = 0; i < _princessArrowParts.Count; i++)
                {
                    Transform part = _princessArrowParts[i];
                    part.gameObject.SetActive(arrowVisible);
                    Vector3 bp = _princessArrowBasePos[i];
                    part.localPosition = new Vector3(bp.x, bp.y + arrowPull, bp.z);
                }
            }

            // Held items (spear / bomb / wizard orbs): gone right after the attack,
            // back in hand when the next attack is coming (same cycle as the bow).
            if (_heldItemParts.Count > 0)
            {
                bool engaged = false;
                if (_isNetworkPuppet)
                {
                    // Puppets do not run target locking: approximate "just attacked" from the host cycle.
                    engaged = _puppetAttackCycle < 0.6f;
                }
                else if (_lockedUnit != null && _lockedUnit.IsAlive &&
                    CalcUnitDistance(_lockedUnit) <= stats.attackRange + 0.15f) engaged = true;
                else if (_lockedTower != null && _lockedTower.IsAlive &&
                    FlatDistance(transform.position, _lockedTower.GetClosestPoint(transform.position)) <= stats.attackRange + 0.15f) engaged = true;

                bool visible = !engaged || AttackCycle01 >= 0.6f;
                for (int i = 0; i < _heldItemParts.Count; i++)
                {
                    _heldItemParts[i].gameObject.SetActive(visible);
                }
            }

            // Head trails the torso and nods with the step.
            if (_headPart != null)
            {
                Vector3 p = _headPart.localPosition;
                p.y = _headBaseY + lagBounce * 0.02f * _moveBlend
                    + Mathf.Sin(Time.time * 2f) * 0.006f * (1f - _moveBlend);
                _headPart.localPosition = p;
                _headPart.localRotation = _headBaseRot * Quaternion.Euler(-lagSwing * 2.5f * _moveBlend, counterYaw * 0.35f, 0f);
            }
        }

        /// <summary>
        /// Actual world height of this model's top at its current scale (cached once the
        /// spawn pop-in finishes). Marker/health anchors hang off this so they follow the
        /// model proportionally when its scale changes.
        /// </summary>
        private float MeasureModelTopHeight()
        {
            if (_modelTopHeight > 0f) return _modelTopHeight;
            if (_spawnAnimTimer > 0f || visualRoot == null) return Mathf.Clamp(stats.visualScale, 0.7f, 1.8f) * 1.7f;

            bool found = false;
            float topY = transform.position.y;
            foreach (Renderer r in visualRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r.bounds.max.y > topY) { topY = r.bounds.max.y; found = true; }
            }
            _modelTopHeight = found ? topY - transform.position.y : Mathf.Clamp(stats.visualScale, 0.7f, 1.8f) * 1.7f;
            return _modelTopHeight;
        }

        private static float EaseOutBack(float t)
        {
            float c1 = 1.70158f;
            float c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }

        private void ClearTroopVisual()
        {
            DestroyVisualModel(_troopModelRoot);
            _troopModelRoot = null;
            _troopVisualStats = null;
            ClearAnimParts();
        }

        private void ClearBuildingVisual()
        {
            DestroyVisualModel(_buildingModelRoot);
            _buildingModelRoot = null;
            _buildingVisualStats = null;
            _aimPivot = null;
            _buildingMuzzle = null;
        }

        private static void DestroyVisualModel(GameObject model)
        {
            if (model == null) return;

            // Destroy is deferred in Play Mode; hide immediately so the old model can't overlap for a frame.
            model.SetActive(false);
            if (Application.isPlaying) Destroy(model);
            else DestroyImmediate(model);
        }

        private void ApplyTeamVisuals()
        {
            if (visualRoot != null && stats != null)
            {
                // FBX models are authored at final size - no visualScale multiplier.
                bool fbxBuilding = stats.category == CardCategory.Building && FbxModels.HasModel("Cannon");
                bool useFbxScale = _isFbxModel || fbxBuilding;
                visualRoot.localScale = Vector3.one * (useFbxScale ? 1f : stats.visualScale);
                float baseY = stats.isFlying ? 1.35f : 0f;
                visualRoot.localPosition = new Vector3(0f, baseY, 0f);
                if (_health != null)
                {
                    GameObject fbxRoot = _isFbxModel ? _troopModelRoot : _buildingModelRoot;
                    if (useFbxScale && fbxRoot != null)
                    {
                        // Bar sits just above the authored model's actual top.
                        float topY = transform.position.y;
                        bool foundTop = false;
                        foreach (Renderer r in fbxRoot.GetComponentsInChildren<Renderer>(true))
                        {
                            if (r == null || !r.enabled) continue;
                            if (r.bounds.max.y > topY) { topY = r.bounds.max.y; foundTop = true; }
                        }
                        _health.SetBarHeight(foundTop ? (topY - transform.position.y) + 0.25f : 1.8f + baseY);
                    }
                    else
                    {
                        _health.SetBarHeight(1.8f * stats.visualScale + baseY);
                    }
                }
                if (_possessPromptRoot != null)
                {
                    // Placeholder height (recomputed properly in SetPossessPromptVisible);
                    // roughly above the model at its current scale.
                    float promptY = (stats.isFlying ? 2.6f : 1.9f) * Mathf.Clamp(stats.visualScale, 0.7f, 1.9f);
                    _possessPromptRoot.transform.localPosition = new Vector3(0f, promptY, 0f);
                }
            }

            Color teamColor = team == TeamSide.Player
                ? new Color(0.18f, 0.48f, 0.96f)
                : new Color(0.90f, 0.22f, 0.22f);

            if (bodyRenderer != null)
            {
                // _propBlock is created in Awake; guard anyway so Initialize can never
                // throw ArgumentNullException if called before Awake ran.
                if (_propBlock == null) _propBlock = new MaterialPropertyBlock();
                bodyRenderer.GetPropertyBlock(_propBlock);
                _propBlock.SetColor("_Color", teamColor);
                bodyRenderer.SetPropertyBlock(_propBlock);
            }

            if (visorRenderer != null && stats != null)
            {
                visorRenderer.GetPropertyBlock(_propBlock);
                _propBlock.SetColor("_Color", stats.cardTint);
                visorRenderer.SetPropertyBlock(_propBlock);
            }
        }

        private float GetSpeedMultiplier()
        {
            if (_freezeTimer > 0f) return 0f;
            float mult = 1f;
            if (_slowTimer > 0f) mult *= (1f - _slowAmount);
            if (_rageTimer > 0f) mult *= _rageMultiplier;
            return mult;
        }

        private float GetCurrentMoveSpeed()
        {
            return stats != null ? stats.movementSpeed * GetSpeedMultiplier() : 0f;
        }

        private float GetCurrentAttackCooldown()
        {
            if (stats == null) return 1f;
            float baseCd = stats.AttackCooldown;
            float mult = Mathf.Max(0.25f, GetSpeedMultiplier());
            return baseCd / mult;
        }

        public void ApplyFreeze(float duration)
        {
            if (_isNetworkPuppet) return;
            _freezeTimer = Mathf.Max(_freezeTimer, duration);
            // Visual freeze timer (status coating only): true freeze effects tint the
            // unit light blue; stagger/deploy-stun set _freezeTimer directly and do not.
            _visualFreezeTimer = Mathf.Max(_visualFreezeTimer, duration);
        }

        /// <summary>Brief stagger from spell impact: cannot move or attack while it lasts.
        /// Buildings (Cannon) are immovable - the Log must not freeze them (damage still applies).</summary>
        public void ApplyStagger(float duration)
        {
            if (_isNetworkPuppet) return;
            if (!IsAlive) return;
            if (stats != null && stats.category == CardCategory.Building) return;
            _freezeTimer = Mathf.Max(_freezeTimer, duration);
        }

        public void ApplySlow(float duration, float amount)
        {
            if (_isNetworkPuppet) return;
            _slowTimer = Mathf.Max(_slowTimer, duration);
            _slowAmount = Mathf.Max(_slowAmount, amount);
            _visualSlowTimer = Mathf.Max(_visualSlowTimer, duration);
        }

        public void ApplyRage(float duration, float multiplier)
        {
            ApplyRage(duration, multiplier, _rageTint);
        }

        public void ApplyRage(float duration, float multiplier, Color tint)
        {
            if (_isNetworkPuppet) return;
            _rageTimer = Mathf.Max(_rageTimer, duration);
            _rageMultiplier = multiplier;
            _rageTint = tint;
        }

        public bool IsRaged => _rageTimer > 0f;
        /// <summary>True while a real freeze effect (not stagger/deploy stun) runs -
        /// drives the light-blue status tint and the FP vision tint.</summary>
        public bool IsVisuallyFrozen => _visualFreezeTimer > 0f;
        public bool IsVisuallySlowed => _visualSlowTimer > 0f;

        /// <summary>Collects every visual renderer under visualRoot for rage coating.</summary>
        private void RefreshCoatingRenderers()
        {
            _coatRenderers.Clear();
            _coatOriginalColors.Clear();
            if (visualRoot == null) return;

            foreach (Renderer r in visualRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.sharedMaterial == null) continue;
                _coatRenderers.Add(r);
                _coatOriginalColors.Add(r.sharedMaterial.color);
            }
            _rageCoated = false;
        }

        /// <summary>
        /// Status coating: frozen units are tinted light blue (Ice Spirit colour,
        /// steady), slowed units the same family but lighter/subtler, raged units
        /// pink (pulsing slightly); freeze wins over slow wins over rage. Applies
        /// in 3P and FP alike (it's on the model renderers). The moment the effect
        /// ends the coating is removed completely.
        /// </summary>
        private void UpdateRageCoating()
        {
            bool frozen = _visualFreezeTimer > 0f && IsAlive;
            bool slowed = _visualSlowTimer > 0f && IsAlive;
            bool raged = _rageTimer > 0f && IsAlive;
            if (!frozen && !slowed && !raged)
            {
                if (_rageCoated)
                {
                    foreach (Renderer r in _coatRenderers)
                    {
                        if (r != null) r.SetPropertyBlock(null);
                    }
                    _rageCoated = false;
                }
                return;
            }

            if (_ragePropBlock == null) _ragePropBlock = new MaterialPropertyBlock();
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 10f);
            Color tint = frozen ? IceTint : slowed ? SlowTint : _rageTint;
            float amount = frozen ? 0.62f : slowed ? 0.32f : 0.55f + 0.2f * pulse;
            for (int i = 0; i < _coatRenderers.Count; i++)
            {
                Renderer r = _coatRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_ragePropBlock);
                Color coated = Color.Lerp(_coatOriginalColors[i], tint, amount);
                if (!frozen && !slowed)
                {
                    coated.r = Mathf.Clamp01(coated.r * 1.25f);
                    coated.g = Mathf.Clamp01(coated.g * 1.25f);
                    coated.b = Mathf.Clamp01(coated.b * 1.25f);
                }
                _ragePropBlock.SetColor("_Color", coated);
                r.SetPropertyBlock(_ragePropBlock);
            }
            _rageCoated = true;
        }

        // Every knockback/push staggers the victim for this long.
        private const float KnockbackStaggerSeconds = 0.2f;

        // Knockback slide state: spell pushback travels smoothly over a short window
        // instead of Warping/teleporting the unit to the landing spot.
        private Vector3 _kbFrom;
        private Vector3 _kbTo;
        private float _kbTimer;
        private float _kbDuration;
        private bool _kbSliding;

        public void ApplyKnockback(Vector3 offset)
        {
            if (_isNetworkPuppet) return;
            if (!IsAlive || stats == null || stats.category == CardCategory.Building) return;

            Vector3 targetPos = transform.position + offset;
            if (!stats.isFlying)
            {
                // Never knock a ground unit off the NavMesh: landing on a spot with no
                // NavMesh under it leaves the agent off-mesh and UpdateAI skips the unit
                // forever (it stands until something else moves it). Cancel instead.
                if (!NavMesh.SamplePosition(targetPos, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) return;
                targetPos = hit.position;
            }
            else
            {
                targetPos.x = Mathf.Clamp(targetPos.x, -8.5f, 8.5f);
                targetPos.z = Mathf.Clamp(targetPos.z, -15.5f, 15.5f);
            }

            if (_isJumping)
            {
                // Mid-jump knockback bends the jump arc instead of interrupting it:
                // shift the landing spot by the same offset (NavMesh-clamped).
                Vector3 newEnd = _jumpEnd + offset;
                newEnd.y = _jumpEnd.y;
                bool sampledEnd = NavMesh.SamplePosition(newEnd, out NavMeshHit endHit, 1.5f, NavMesh.AllAreas);
                if (stats.isFlying) _jumpEnd = newEnd;
                else if (sampledEnd) _jumpEnd = endHit.position;
                _hasNavDestination = false;
                _unstuckTimer = 0f;
                _stuckTimer = 0f;
                _stuckSamplePos = transform.position;
                _antiStuckTimer = 0f;
                _antiStuckSamplePos = transform.position;
                ApplyStagger(KnockbackStaggerSeconds);
                return;
            }

            // Smooth travel: slide from the current position to the target over a
            // short window (Update applies it every frame, also during stagger).
            // Re-knockback mid-slide restarts from wherever the unit currently is.
            _kbFrom = transform.position;
            _kbTo = targetPos;
            float dist = Vector3.Distance(_kbFrom, _kbTo);
            _kbDuration = Mathf.Clamp(dist * 0.16f, 0.12f, KnockbackStaggerSeconds);
            _kbTimer = 0f;
            _kbSliding = dist > 0.01f;

            // Freeze the agent right away and drop its pre-hit path. Leaving the old path
            // steering active while the Transform was slid made the NavMeshAgent keep
            // pulling toward its old lane/corner once the stagger ended, so the troop
            // visibly slid right and then walked back left before continuing. A fresh
            // path is issued from the landing spot after the slide instead.
            StopAgentForKnockback();

            // Every push staggers the victim briefly (spells, MK jump/slam, Balloon
            // bomb alike): 0.2 s of no move/attack while the slide travels.
            ApplyStagger(KnockbackStaggerSeconds);

            // Invalidate the destination cache so the next MoveToward re-issues it
            // immediately instead of standing until unstuck logic fires.
            _hasNavDestination = false;
            // A knockback must not leave the unit in a sideways unstuck steer or with a
            // stale stuck sample from its pre-knockback position - both made spell-hit
            // units wander/stand for seconds after the stagger itself had already ended.
            _unstuckTimer = 0f;
            _stuckTimer = 0f;
            _stuckSamplePos = transform.position;
            _antiStuckTimer = 0f;
            _antiStuckSamplePos = transform.position;
        }

        private void StopAgentForKnockback()
        {
            if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
            {
                _agent.isStopped = true;
                _agent.ResetPath();
                _agent.velocity = Vector3.zero;
            }
        }

        private void UpdateKnockbackSlide()
        {
            if (!_kbSliding) return;
            _kbTimer += Time.deltaTime;
            float t = Mathf.Clamp01(_kbTimer / Mathf.Max(0.01f, _kbDuration));
            float e = t * t * (3f - 2f * t); // smoothstep: ease out of hits, settle on landing
            Vector3 pos = Vector3.Lerp(_kbFrom, _kbTo, e);
            if (IsPossessed && _rb != null)
            {
                _rb.position = pos;
                _rb.linearVelocity = Vector3.zero;
                transform.position = pos;
            }
            else if (_agent != null && _agent.enabled && _agent.isOnNavMesh && stats != null && !stats.isFlying)
            {
                // Keep the agent stopped and its internal NavMesh position glued to the
                // slide; Warp also clears any path that could pull it back toward the
                // pre-knockback lane. If the in-between point is off-mesh (e.g. across a
                // river tile), fall back to nextPosition + transform for this frame.
                _agent.isStopped = true;
                if (!_agent.Warp(pos))
                {
                    _agent.nextPosition = pos;
                    transform.position = pos;
                }
            }
            else
            {
                transform.position = pos;
            }

            if (t >= 1f)
            {
                _kbSliding = false;
                FinishKnockbackSlide();
            }
        }

        private void FinishKnockbackSlide()
        {
            Vector3 land = _kbTo;
            if (stats != null && !stats.isFlying && !IsPossessed)
            {
                if (NavMesh.SamplePosition(land, out NavMeshHit hit, 1.0f, NavMesh.AllAreas))
                {
                    land = hit.position;
                }
            }

            if (IsPossessed && _rb != null)
            {
                _rb.position = land;
                _rb.linearVelocity = Vector3.zero;
                transform.position = land;
            }
            else if (_agent != null && _agent.enabled && _agent.isOnNavMesh && stats != null && !stats.isFlying)
            {
                _agent.isStopped = true;
                _agent.ResetPath();
                _agent.velocity = Vector3.zero;
                if (!_agent.Warp(land))
                {
                    _agent.nextPosition = land;
                }
                transform.position = land;
            }
            else
            {
                transform.position = land;
            }

            // Next MoveToward must build a path from the landed spot, not reuse anything
            // from before the hit.
            _hasNavDestination = false;
            _lastNavDestination = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        }

        /// <summary>Radial pushback for Mega Knight slam impacts: every enemy troop
        /// in the radius is shoved one tile away from the centre (with the standard
        /// 0.2 s knockback stagger applied inside ApplyKnockback).</summary>
        private void ApplyRadialPushback(Vector3 center, float radius, float pushTiles)
        {
            Vector3 fallbackDir = transform.forward;
            fallbackDir.y = 0f;
            if (fallbackDir.sqrMagnitude < 0.001f) fallbackDir = Vector3.forward;
            fallbackDir.Normalize();

            for (int i = 0; i < ActiveUnits.Count; i++)
            {
                UnitController u = ActiveUnits[i];
                if (u == null || !u.IsAlive || u.Team == team || u == this) continue;
                if (u.Stats != null && u.Stats.category == CardCategory.Building) continue;
                if (stats != null && !SimpleProjectile.CanHitUnit(stats.targetType, u)) continue;

                Vector3 toUnit = u.transform.position - center;
                toUnit.y = 0f;
                float dist = toUnit.magnitude;
                if (dist > radius + u.CollisionRadius) continue;

                Vector3 dir = dist > 0.05f ? toUnit / dist : fallbackDir;
                u.ApplyKnockback(dir * pushTiles);
            }
        }

        /// <summary>
        /// Applies a soft-collision push offset while respecting NavMesh (ground units) or arena bounds (flying).
        /// Returns false if the destination is not safely walkable, in which case the unit stays put.
        /// </summary>
        public bool ApplyPushOffset(Vector3 offset)
        {
            if (_isNetworkPuppet) return false;
            if (!IsAlive || stats == null || IsFrozen || _isJumping) return false;
            if (stats.category == CardCategory.Building) return false;

            offset.y = 0f;
            if (offset.sqrMagnitude < 0.0000001f) return false;

            Vector3 target = transform.position + offset;
            target.y = transform.position.y;

            if (stats.isFlying)
            {
                target.x = Mathf.Clamp(target.x, -8.5f, 8.5f);
                target.z = Mathf.Clamp(target.z, -15.5f, 15.5f);
            }
            else if (NavMesh.SamplePosition(target, out NavMeshHit hit, 0.65f, NavMesh.AllAreas))
            {
                target = hit.position;
            }
            else
            {
                return false;
            }

            if (IsPossessed && _rb != null)
            {
                _rb.position = target;
                return true;
            }

            if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
            {
                // Do NOT Warp: it clears the agent's path and kills its velocity, so packs of
                // units travelling together (e.g. Elite Barbarian pairs) got warped every
                // frame by the soft collision resolver and stalled mid-arena. Moving via
                // nextPosition keeps the internal NavMesh position in sync while preserving
                // the current path and momentum.
                _agent.nextPosition = target;
                transform.position = target;
                return true;
            }

            transform.position = target;
            return true;
        }

        private void Update()
        {
            if (stats == null) return;
            if (_isNetworkPuppet)
            {
                // Presentation-only: snapshots drive targets, smoothed per frame here.
                UpdateNetworkPuppet(Time.deltaTime);
                return;
            }
            if (!IsAlive) return;
            if (_matchManager != null && !_matchManager.IsMatchActive)
            {
                if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
                {
                    _agent.isStopped = true;
                }
                return;
            }

            UpdateStatusTimers();

            // Building lifetime decay (e.g. Cannon 30s)
            if (stats.category == CardCategory.Building && stats.lifetimeSeconds > 0f)
            {
                float decay = (stats.maxHealth / stats.lifetimeSeconds) * Time.deltaTime;
                _health.TakeDamage(decay);
                if (!IsAlive) return;
            }

            // Witch periodic Skeleton spawn
            if (stats.periodicSpawnInterval > 0f && stats.secondarySpawnUnit != null && stats.secondarySpawnCount > 0 && !IsFrozen)
            {
                _periodicSpawnTimer -= Time.deltaTime;
                if (_periodicSpawnTimer <= 0f)
                {
                    _periodicSpawnTimer = stats.periodicSpawnInterval;
                    SpawnPeriodicMinions();
                }
            }

            if (_attackTimer > 0f && !IsFrozen)
            {
                // Tick the in-progress cooldown at the CURRENT speed multiplier, so Rage
                // hastens (and Slow drags) the swing already running, not just the next one.
                _attackTimer -= Time.deltaTime * Mathf.Max(0.25f, GetSpeedMultiplier());
            }
            if (_jumpCooldownTimer > 0f) _jumpCooldownTimer -= Time.deltaTime;
            if (_riverJumpCooldown > 0f) _riverJumpCooldown -= Time.deltaTime;
            if (_unstuckCooldown > 0f) _unstuckCooldown -= Time.deltaTime;
            if (_antiStuckCooldown > 0f) _antiStuckCooldown -= Time.deltaTime;

            UpdateAttackAnimation();

            if (_isJumping)
            {
                UpdateJump();
                return;
            }

            // Knockback slide runs even while staggered (frozen) - that's exactly
            // when the spell pushback travels.
            UpdateKnockbackSlide();

            if (IsFrozen)
            {
                if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
                {
                    _agent.isStopped = true;
                }
                return;
            }

            if (!IsPossessed)
            {
                UpdateAI();
                CheckStuck();
                CheckAntiStuckSideImpulse();
            }
        }

        private void UpdateStatusTimers()
        {
            if (_freezeTimer > 0f) _freezeTimer = Mathf.Max(0f, _freezeTimer - Time.deltaTime);
            if (_visualFreezeTimer > 0f) _visualFreezeTimer = Mathf.Max(0f, _visualFreezeTimer - Time.deltaTime);
            if (_visualSlowTimer > 0f) _visualSlowTimer = Mathf.Max(0f, _visualSlowTimer - Time.deltaTime);
            if (_slowTimer > 0f) _slowTimer = Mathf.Max(0f, _slowTimer - Time.deltaTime);
            if (_rageTimer > 0f)
            {
                _rageTimer = Mathf.Max(0f, _rageTimer - Time.deltaTime);
                if (_rageTimer <= 0f) _rageMultiplier = 1f;
            }
            UpdateRageCoating();

            if (_agent != null && _agent.enabled)
            {
                _agent.speed = GetCurrentMoveSpeed();
            }
        }

        private void FixedUpdate()
        {
            if (_isNetworkPuppet) return;
            if (!IsAlive || !IsPossessed || stats == null || IsFrozen)
            {
                if (IsPossessed && !_rb.isKinematic) _rb.linearVelocity = Vector3.zero;
                return;
            }

            if (_isJumping)
            {
                _rb.linearVelocity = Vector3.zero;
                return;
            }

            // Attack or move, never both: while a swing/shot animation is playing the
            // possessed unit stands still.
            if (_attackAnimTimer > 0f)
            {
                _rb.linearVelocity = Vector3.zero;
                return;
            }

            if (_manualMoveInput.sqrMagnitude > 0.001f)
            {
                Vector3 dir = _manualMoveInput.normalized;
                float spd = GetCurrentMoveSpeed();
                Vector3 velocity = dir * spd;
                Vector3 nextPos = _rb.position + velocity * Time.fixedDeltaTime;

                if (stats.canJumpRiver && TryBeginManualRiverJump(dir)) return;

                if (stats.isFlying)
                {
                    // Flying stays inside arena bounds
                    nextPos.x = Mathf.Clamp(nextPos.x, -8.5f, 8.5f);
                    nextPos.z = Mathf.Clamp(nextPos.z, -15.5f, 15.5f);
                    _rb.linearVelocity = (nextPos - _rb.position) / Time.fixedDeltaTime;
                }
                else if (stats.canJumpRiver)
                {
                    // River-jumper (Hog): crossing happens ONLY via the jump above or over
                    // a bridge (NavMesh). Any step that would leave the mesh (river water /
                    // sideways along the strip while jump is on cooldown) is blocked -
                    // he must not walk across the river on foot.
                    if (NavMesh.SamplePosition(nextPos, out NavMeshHit hogHit, 0.45f, NavMesh.AllAreas))
                    {
                        Vector3 clampedStep = hogHit.position - _rb.position;
                        clampedStep.y = 0f;
                        _rb.linearVelocity = clampedStep / Time.fixedDeltaTime;
                    }
                    else
                    {
                        // No mesh ahead: allow sliding along the bank toward a bridge/jump
                        // spot only if that perpendicular step stays on the mesh.
                        Vector3 slidePos = new Vector3(nextPos.x, _rb.position.y, _rb.position.z);
                        if (NavMesh.SamplePosition(slidePos, out NavMeshHit slideHit, 0.45f, NavMesh.AllAreas))
                        {
                            Vector3 slideStep = slideHit.position - _rb.position;
                            slideStep.y = 0f;
                            _rb.linearVelocity = slideStep / Time.fixedDeltaTime;
                        }
                        else
                        {
                            _rb.linearVelocity = Vector3.zero;
                        }
                    }
                }
                else if (NavMesh.SamplePosition(nextPos, out NavMeshHit hit, 0.45f, NavMesh.AllAreas))
                {
                    Vector3 clampedStep = hit.position - _rb.position;
                    clampedStep.y = 0f;
                    _rb.linearVelocity = clampedStep / Time.fixedDeltaTime;
                }
                else
                {
                    _rb.linearVelocity = Vector3.zero;
                }
            }
            else
            {
                _rb.linearVelocity = Vector3.zero;
            }
        }

        /// <summary>True when x is over either bridge span - Hog jumps the river, never the bridge (he walks over).</summary>
        private bool IsOverBridge(float x)
        {
            if (_arenaGrid == null) _arenaGrid = FindAnyObjectByType<ArenaGrid>();
            if (_arenaGrid == null) return false;
            float ts = _arenaGrid.TileSize;
            float half = _arenaGrid.Width * 0.5f;
            float lMin = (_arenaGrid.LeftBridgeStartCol - half) * ts;
            float lMax = lMin + _arenaGrid.BridgeWidth * ts;
            float rMin = (_arenaGrid.RightBridgeStartCol - half) * ts;
            float rMax = rMin + _arenaGrid.BridgeWidth * ts;
            return (x >= lMin && x <= lMax) || (x >= rMin && x <= rMax);
        }

        private bool TryBeginManualRiverJump(Vector3 dir)
        {
            if (_isJumping || _riverJumpCooldown > 0f) return false;

            // The river is jump-only off-bridge: whichever bank the Hog is on, crossing to
            // the other side (attacking forward or retreating back in FP) jumps over the
            // river - but over a bridge he walks across on foot instead.
            if (Mathf.Abs(dir.z) < 0.1f) return false;
            if (IsOverBridge(_rb.position.x)) return false;

            float z = _rb.position.z;
            float landZ;
            if (dir.z > 0f && z > -2.3f && z < -0.55f) landZ = 1.55f;
            else if (dir.z < 0f && z < 2.3f && z > 0.55f) landZ = -1.55f;
            else return false;
            Vector3 landPos = new Vector3(_rb.position.x, _rb.position.y, landZ);
            if (!NavMesh.SamplePosition(landPos, out NavMeshHit landHit, 1.5f, NavMesh.AllAreas)) return false;

            _rb.linearVelocity = Vector3.zero;
            BeginJump(landHit.position, 0.42f, false);
            _riverJumpCooldown = 2f;
            return true;
        }

        public void SetYaw(float yawDegrees)
        {
            if (!IsPossessed) return;
            Quaternion rot = Quaternion.Euler(0f, yawDegrees, 0f);
            transform.rotation = rot;
            if (_rb != null)
            {
                _rb.MoveRotation(rot);
            }
        }

        public void SetPossessPromptVisible(bool visible)
        {
            if (_possessPromptRoot != null)
            {
                // Sit a fixed percentage above the model's actual top (e.g. Balloon's
                // envelope, Witch's staff skull), re-measured in the current scale - a
                // fixed world height ends up buried inside tall models.
                if (visible && stats != null)
                {
                    _modelTopHeight = -1f;
                    float top = MeasureModelTopHeight();
                    float s = Mathf.Clamp(stats.visualScale, 0.7f, 1.8f);
                    _possessPromptRoot.transform.localPosition = new Vector3(0f, top * 1.15f + 0.3f * s, 0f);
                }
                _possessPromptRoot.SetActive(visible && IsPossessable && !IsPossessed);
            }
        }

        /// <summary>
        /// Host/SP ownership switch. hideLocalView = false is used on the host for a guest-possessed
        /// unit: simulation switches to manual control exactly like local possession, but the unit
        /// stays visible in the host's world view (the guest drives it through the network).
        /// </summary>
        public void SetPossessed(bool possessed, bool hideLocalView = true)
        {
            if (possessed && !IsPossessable) return;
            if (IsPossessed == possessed && _isRemotePossessed == (possessed && !hideLocalView)) return;

            IsPossessed = possessed;
            _isRemotePossessed = possessed && !hideLocalView;
            _manualMoveInput = Vector3.zero;
            // NOTE: a jump in progress is NOT cancelled here. Possessing a unit
            // mid-jump (e.g. Hog over the river) used to clear _isJumping and strand
            // it at arc height forever - FP movement never lowers Y. UpdateJump
            // keeps running while possessed (FixedUpdate zeroes FP velocity during
            // the jump), and landing re-syncs the rigidbody.

            if (possessed)
            {
                SetPossessPromptVisible(false);
                if (visualRoot != null) visualRoot.gameObject.SetActive(!hideLocalView);
                if (_health != null) _health.SetHealthBarVisible(!hideLocalView);

                _lockedUnit = null;
                _lockedTower = null;
                _isCommittedToTower = false;

                if (_agent != null && _agent.enabled)
                {
                    _agent.ResetPath();
                    _agent.enabled = false;
                }
                _rb.isKinematic = false;
                _rb.linearVelocity = Vector3.zero;
                // Deploy stun / spell stagger must not carry into manual control: the
                // moment the player takes over, WASD and LMB respond immediately. Real
                // freeze effects (blue coating) still hold the unit as usual.
                if (_visualFreezeTimer <= 0f) _freezeTimer = 0f;
                // No physics collider while possessed: ground troops must not shove a flying
                // unit (e.g. Balloon) around, and soft-collision pushing handles the rest.
                if (_capsuleCollider != null) _capsuleCollider.enabled = false;
            }
            else
            {
                if (visualRoot != null) visualRoot.gameObject.SetActive(true);
                if (_health != null) _health.SetHealthBarVisible(true);

                _rb.linearVelocity = Vector3.zero;
                _rb.isKinematic = true;
                if (_capsuleCollider != null) _capsuleCollider.enabled = true;

                // Releasing mid-jump: let UpdateJump finish the arc and land normally
                // (it re-enables the agent on landing) instead of snapping to the
                // NavMesh under the airborne unit.
                if (!_isJumping)
                {
                    if (!stats.isFlying && NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 2.0f, NavMesh.AllAreas))
                    {
                        transform.position = hit.position;
                    }

                    ConfigureAgentOrBuilding();
                    if (_agent != null && _agent.enabled)
                    {
                        _agent.Warp(transform.position);
                        UpdateAI();
                    }
                }
            }

            if (possessionRing != null)
            {
                possessionRing.SetActive(possessed);
            }
        }

        public void SetManualMoveInput(Vector3 worldInput)
        {
            worldInput.y = 0f;
            _manualMoveInput = worldInput;
        }

        private void BeginIceSpiritJump(Vector3 targetPoint)
        {
            Vector3 land = new Vector3(targetPoint.x, transform.position.y, targetPoint.z);
            float dist = FlatDistance(transform.position, land);
            float duration = Mathf.Clamp(dist / 7f, 0.25f, 0.5f);

            BeginJump(land, duration, false);
            _iceExplosionOnLand = true;
            if (IsPossessed && _rb != null) _rb.linearVelocity = Vector3.zero;
        }

        private bool TryBeginMegaJumpManual(Vector3 aimDir)
        {
            if (_isJumping || _jumpCooldownTimer > 0f) return false;

            HealthComponent target = FindMegaJumpTarget(aimDir);
            if (target == null) return false;

            Vector3 land;
            float dist;
            TowerController tower = null;
            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                if (TowerController.ActiveTowers[i] != null && TowerController.ActiveTowers[i].Health == target)
                {
                    tower = TowerController.ActiveTowers[i];
                    break;
                }
            }

            if (tower != null)
            {
                land = tower.GetClosestPoint(transform.position);
                land.y = transform.position.y;
                dist = FlatDistance(transform.position, land);
            }
            else
            {
                UnitController targetUnit = null;
                for (int i = 0; i < ActiveUnits.Count; i++)
                {
                    if (ActiveUnits[i] != null && ActiveUnits[i].Health == target)
                    {
                        targetUnit = ActiveUnits[i];
                        break;
                    }
                }
                if (targetUnit == null) return false;

                land = targetUnit.transform.position;
                dist = FlatDistance(transform.position, land);
            }

            if (dist < 3.5f || dist > 5.0f) return false;

            BeginJump(land, Mathf.Max(0.15f, dist / MegaKnightJumpSpeed), true);
            _jumpCooldownTimer = 1.6f;
            return true;
        }

        public bool TryManualAttack(Vector3 aimWorldPoint)
        {
            if (!IsAlive || !IsPossessed || stats == null || IsFrozen || _attackTimer > 0f)
            {
                return false;
            }

            Vector3 aimDir = aimWorldPoint - transform.position;
            aimDir.y = 0f;
            if (aimDir.sqrMagnitude > 0.01f)
            {
                aimDir.Normalize();
            }
            else
            {
                aimDir = transform.forward;
            }

            // Buildings-only troops (Hog Rider, Balloon, Ice Golem) do not swing/shoot freely
            // in FP: holding LMB only polls whether an enemy building (tower, Cannon,
            // anything with Building category) is in range. No building in range -> no
            // attack, no animation, no cooldown consumed. The first attack triggers as soon
            // as a building enters range. All other units attack normally.
            if (stats.targetType == TargetType.BuildingsOnly && !IsBuildingInManualRange(aimDir)) return false;

            // Mega Knight jump lives in its own range band (3.5-5 tiles out), beyond
            // melee laser range - try it BEFORE the laser gate or it can never trigger
            // in FP. It validates target + distance itself; on success it consumes
            // the normal attack cooldown like the old post-gate call did.
            if (stats.unitName == "Mega Knight" && TryBeginMegaJumpManual(aimDir))
            {
                _attackTimer = GetCurrentAttackCooldown();
                TriggerAttackFeedback();
                return true;
            }

            // FP laser gate (all troops, melee included): no laser lock, no attack.
            // The laser targets whatever is exactly under the crosshair, falling back
            // to the nearest enemy in range/cone. The HUD crosshair turns green and
            // the laser line shows the target exactly when this passes. No target ->
            // no swing/shot, no animation, no cooldown consumed.
            HealthComponent laserTarget = GetManualLaserTarget(aimDir, out _, out _);
            if (laserTarget == null) return false;

            _attackTimer = GetCurrentAttackCooldown();
            TriggerAttackFeedback();

            if (stats.isSuicideAttack)
            {
                if (stats.unitName == "Ice Spirit") BeginIceSpiritJump(aimWorldPoint);
                else ExecuteIceSpiritExplosion(transform.position);
                return true;
            }

            if (stats.unitName == "Balloon")
            {
                HealthComponent bombTarget = laserTarget;
                Vector3 bombPoint = bombTarget != null ? bombTarget.transform.position : transform.position + aimDir * stats.attackRange;
                WeaponProjectile.SpawnBombDrop(stats, transform.position + Vector3.up * 1.55f, bombPoint, bombTarget, team);
                return true;
            }

            if (stats.IsRanged)
            {
                // Shots leave from the weapon (bow / palm / staff skull / musket), not the body centre.
                // In FP the third-person muzzle is hidden with the body, so shots originate
                // from the FP viewmodel weapon in front of the camera instead.
                Vector3 origin;
                Transform fpMuzzle = !_isRemotePossessed && PossessionController.Active != null
                    ? PossessionController.Active.ViewModelMuzzle
                    : null;
                if (IsPossessed && !_isRemotePossessed && fpMuzzle != null)
                {
                    // FP: shots leave from the viewmodel weapon's anchor (musket muzzle,
                    // bow arrow tip, palm/staff orb...) - never from the body centre or
                    // a generic camera offset when the viewmodel provides its weapon tip.
                    origin = fpMuzzle.position + fpMuzzle.forward * 0.05f;
                }
                else if (IsPossessed && !_isRemotePossessed && Camera.main != null)
                {
                    origin = Camera.main.transform.TransformPoint(new Vector3(0.28f, -0.33f, 1.24f));
                }
                else
                {
                    origin = GetWeaponMuzzle() + aimDir * 0.1f;
                }
                Vector3 destination = transform.position + aimDir * stats.attackRange + Vector3.up * 0.8f;

                // The laser-locked target (exact crosshair hit wins over nearest)
                HealthComponent aimedEnemy = laserTarget;
                Vector3 aimedPoint = aimedEnemy != null ? aimedEnemy.transform.position + Vector3.up * 0.8f : destination;
                if (aimedEnemy != null)
                {
                    if (SplashProjectile.IsSplashUnit(stats))
                    {
                        SplashProjectile.Spawn(stats, origin, aimedPoint, team);
                    }
                    else if (stats.unitName == "Spear Goblin")
                    {
                        WeaponProjectile.SpawnSpear(stats, origin, aimedPoint, aimedEnemy, team);
                    }
                    else if (stats.unitName == "Musketeer")
                    {
                        WeaponProjectile.SpawnBullet(stats, origin, aimedPoint, aimedEnemy, team);
                    }
                    else
                    {
                        SimpleProjectile.Spawn(
                            origin, aimedEnemy, stats.damage, 20f,
                            ProjectileVisualType.MagicBolt, team, stats.splashRadius, stats.targetType);
                    }
                }
                else if (SplashProjectile.IsSplashUnit(stats))
                {
                    SplashProjectile.Spawn(stats, origin, destination, team);
                }
                else if (stats.unitName == "Spear Goblin")
                {
                    WeaponProjectile.SpawnSpear(stats, origin, destination, null, team);
                }
                else if (stats.unitName == "Musketeer")
                {
                    WeaponProjectile.SpawnBullet(stats, origin, destination, null, team);
                }
                else
                {
                    SimpleProjectile.SpawnToPoint(
                        origin, destination, stats.damage, 20f,
                        ProjectileVisualType.MagicBolt, team, stats.splashRadius, stats.targetType);
                }
                return true;
            }

            HealthComponent target = laserTarget;
            if (target != null)
            {
                if (stats.splashRadius > 0f)
                {
                    if (IsMegaKnight)
                    {
                        ScheduleMegaSlam(target, target.transform.position);
                    }
                    else
                    {
                        SimpleProjectile.ApplySplashDamage(target.transform.position, stats.splashRadius, stats.damage, team, stats.targetType);
                        SpellEffect.SpawnFlashRing(target.transform.position, stats.splashRadius, stats.cardTint, 0.18f);
                    }
                }
                else
                {
                    if (IsMeleeUnit) ScheduleDelayedHit(target);
                    else target.TakeDamage(stats.damage);
                }
            }
            else if (stats.splashRadius > 0f)
            {
                Vector3 strikePoint = transform.position + aimDir * Mathf.Min(1.2f, stats.attackRange);
                if (IsMegaKnight)
                {
                    ScheduleMegaSlam(null, strikePoint);
                }
                else
                {
                    SimpleProjectile.ApplySplashDamage(strikePoint, stats.splashRadius, stats.damage, team, stats.targetType);
                    SpellEffect.SpawnFlashRing(strikePoint, stats.splashRadius, stats.cardTint, 0.18f);
                }
            }

            return true;
        }

        private void LateUpdate()
        {
            if (!_isNetworkPuppet)
            {
                float dt = Time.deltaTime;
                Vector3 delta = transform.position - _lastFramePosition;
                delta.y = 0f;
                _movingHint = dt > 0.0001f && delta.sqrMagnitude > 0.01f * dt * dt;
            }
            _lastFramePosition = transform.position;
            UpdateUnitModelAnimation();

            if (_possessPromptRoot != null && _possessPromptRoot.activeSelf)
            {
                if (_mainCamera == null) _mainCamera = Camera.main;
                if (_mainCamera != null)
                {
                    _possessPromptRoot.transform.rotation = _mainCamera.transform.rotation;
                }
            }
        }

        private void UpdateAI()
        {
            _wantsToMove = false;

            // Building (Cannon) does not move
            if (stats.category == CardCategory.Building)
            {
                UpdateStationaryBuildingAI();
                return;
            }

            if (!stats.isFlying && (_agent == null || !_agent.enabled || !_agent.isOnNavMesh))
            {
                // Off-mesh recovery: a formation offset that landed over the river / a
                // carve hole / off the mesh would otherwise freeze this unit forever.
                // Snap it to the nearest NavMesh point (wider radius) once per frame max.
                if (_agent != null && !_agent.enabled && !_isJumping)
                {
                    _agent.enabled = true;
                }
                if (_agent != null && _agent.enabled && !_agent.isOnNavMesh && !_isJumping
                    && NavMesh.SamplePosition(transform.position, out NavMeshHit rescueHit, 3.0f, NavMesh.AllAreas))
                {
                    _agent.Warp(rescueHit.position);
                    transform.position = rescueHit.position;
                    _hasNavDestination = false;
                }
                return;
            }

            if (_lockedUnit != null && !_lockedUnit.IsAlive)
            {
                // Target died mid-swing: drop the swing so the retarget does not freeze
                // the unit facing the corpse for the rest of its (long) attack animation.
                CancelActiveSwing();
                _lockedUnit = null;
            }
            if (_lockedTower != null && !_lockedTower.IsAlive)
            {
                CancelActiveSwing();
                _lockedTower = null;
                _isCommittedToTower = false;
            }

            // Stuck recovery: walk sideways to the lane waypoint, then resume normal targeting.
            if (_unstuckTimer > 0f)
            {
                _unstuckTimer -= Time.deltaTime;
                MoveToward(_unstuckDestination);
                return;
            }

            // 1. Committed in attack range of a tower -> stay stuck on that tower until it dies
            if (_isCommittedToTower && _lockedTower != null)
            {
                EngageLockedTower(_lockedTower);
                return;
            }

            // 2. Target lock: while ACTIVELY fighting the locked target (it is inside attack
            //    range) the lock cannot be stolen - a newly deployed troop right in front
            //    does not pull the unit off its current fight. When NOT engaged (still
            //    walking/chasing, or the target slipped out of range), every frame re-picks
            //    the nearest thing in sight (troop vs tower) and relocks onto it if it is
            //    now closer than the current lock.
            float sight = Mathf.Max(stats.sightRange, 0.5f);
            float lockedUnitDist = _lockedUnit != null ? CalcUnitDistance(_lockedUnit) : float.MaxValue;
            float lockedTowerDist = _lockedTower != null ? FlatDistance(transform.position, _lockedTower.GetClosestPoint(transform.position)) : float.MaxValue;

            if (_lockedUnit != null && lockedUnitDist <= GetMeleeEngageRange(_lockedUnit))
            {
                EngageLockedUnit(_lockedUnit, lockedUnitDist);
                return;
            }
            if (_lockedTower != null && lockedTowerDist <= stats.attackRange + 0.15f)
            {
                EngageLockedTower(_lockedTower);
                return;
            }

            UnitController nearestUnit = FindNearestValidEnemyUnit(sight, out float unitDist, out float unitScore);
            TowerController nearestTower = FindNearestEnemyTower(out float towerDist);

            // Candidate scores (lower wins); ties keep the current lock.
            UnitController bestUnit = null;
            float bestUnitScore = float.MaxValue;
            // A lock on a unit that has run away beyond sight range expires: stop chasing
            // it across the arena and fall back to the nearest tower / anything in sight.
            if (_lockedUnit != null && _lockedUnit.IsAlive && lockedUnitDist <= sight) { bestUnit = _lockedUnit; bestUnitScore = lockedUnitDist; }
            if (nearestUnit != null && unitScore < bestUnitScore - 0.01f) { bestUnit = nearestUnit; bestUnitScore = unitScore; }

            TowerController bestTower = null;
            float bestTowerScore = float.MaxValue;
            if (_lockedTower != null && _lockedTower.IsAlive) { bestTower = _lockedTower; bestTowerScore = lockedTowerDist; }
            if (nearestTower != null && towerDist < bestTowerScore - 0.01f) { bestTower = nearestTower; bestTowerScore = towerDist; }

            // Nearest valid target wins (troop centre distance vs tower edge distance):
            // a defender that is already there and closer than the tower is fought first;
            // once the troop is inside tower attack range it commits to the tower and
            // stays on it (see _isCommittedToTower above).
            if (bestUnit != null && (bestTower == null || bestUnitScore < bestTowerScore))
            {
                _lockedUnit = bestUnit;
                _lockedTower = null;
                EngageLockedUnit(_lockedUnit, CalcUnitDistance(_lockedUnit));
            }
            else if (bestTower != null)
            {
                _lockedTower = bestTower;
                _lockedUnit = null;
                EngageLockedTower(_lockedTower);
            }
            else
            {
                _lockedUnit = null;
                _lockedTower = null;
                if (_agent != null && _agent.enabled) _agent.isStopped = true;
            }
        }

        private void UpdateStationaryBuildingAI()
        {
            UnitController target = FindNearestValidEnemyUnit(stats.attackRange, out float dist, out _);
            if (target == null || dist > stats.attackRange) return;

            FaceDirection(target.transform.position - transform.position);
            TryPerformAttack(target.Health, target.transform.position);
        }

        private float CalcUnitDistance(UnitController target)
        {
            float dist = FlatDistance(transform.position, target.transform.position);
            if (target.Stats != null && target.Stats.category == CardCategory.Building)
            {
                dist = Mathf.Max(0f, dist - GetFootprintRadius(target.Stats));
            }
            return dist;
        }

        /// <summary>
        /// Distance (in CalcUnitDistance terms) at which an attack on this target may start.
        /// Soft collision keeps centres at least a radii-sum apart, so a big troop with a
        /// short range (P.E.K.K.A / Mega Knight: radius 0.75, range 1.2) could never reach
        /// a Knight-sized target (sum 1.25) while it kept moving. Buildings already use
        /// edge distance via CalcUnitDistance, so they keep the plain attack range.
        /// </summary>
        private float GetMeleeEngageRange(UnitController target)
        {
            float range = stats.attackRange;
            if (target == null || target.Stats == null) return range;
            if (target.Stats.category == CardCategory.Building) return range;
            return Mathf.Max(range, CollisionRadius + target.CollisionRadius + 0.15f);
        }

        private void EngageLockedUnit(UnitController target, float dist)
        {
            Vector3 enemyPos = target.transform.position;

            // Attack or move, never both: while the swing animation plays, stand and face
            // the target instead of chasing it.
            if (_attackAnimTimer > 0f)
            {
                if (_agent != null && _agent.enabled) _agent.isStopped = true;
                FaceDirection(enemyPos - transform.position);
                return;
            }

            // Mega Knight leap onto target at 3.5..5.0 range
            if (stats.spawnOrJumpDamage > 0f && stats.maxJumpRange > 0f && _jumpCooldownTimer <= 0f &&
                dist >= stats.minJumpRange && dist <= stats.maxJumpRange)
            {
                float jumpDistance = FlatDistance(transform.position, enemyPos);
                BeginJump(enemyPos, Mathf.Max(0.15f, jumpDistance / MegaKnightJumpSpeed), true);
                _jumpCooldownTimer = 1.6f;
                return;
            }

            float effectiveRange = GetMeleeEngageRange(target);

            if (dist <= effectiveRange)
            {
                if (_agent != null && _agent.enabled) _agent.isStopped = true;
                FaceDirection(enemyPos - transform.position);
                TryPerformAttack(target.Health, enemyPos);
            }
            else
            {
                MoveToward(enemyPos);
            }
        }

        private void EngageLockedTower(TowerController tower)
        {
            Vector3 closestPoint = tower.GetClosestPoint(transform.position);
            float dist = FlatDistance(transform.position, closestPoint);

            // Attack or move, never both: hold position while the swing plays.
            if (_attackAnimTimer > 0f)
            {
                if (_agent != null && _agent.enabled) _agent.isStopped = true;
                FaceDirection(closestPoint - transform.position);
                return;
            }

            // Mega Knight leap onto tower at 3.5..5.0 range
            if (stats.spawnOrJumpDamage > 0f && stats.maxJumpRange > 0f && _jumpCooldownTimer <= 0f &&
                dist >= stats.minJumpRange && dist <= stats.maxJumpRange)
            {
                BeginJump(closestPoint, Mathf.Max(0.15f, dist / MegaKnightJumpSpeed), true);
                _jumpCooldownTimer = 1.6f;
                return;
            }

            if (dist <= stats.attackRange + 0.15f)
            {
                _isCommittedToTower = true;
                if (_agent != null && _agent.enabled) _agent.isStopped = true;
                FaceDirection(closestPoint - transform.position);
                TryPerformAttack(tower.Health, closestPoint);
            }
            else
            {
                MoveToward(closestPoint);
            }
        }

        private void CancelActiveSwing()
        {
            _attackAnimTimer = 0f;
            _pendingHitQueued = false;
            _pendingHitTarget = null;
        }

        private void CheckStuck()
        {
            // Only time frames where the unit actually TRIED to move. Standing still
            // while attacking (or finishing a swing after retargeting) used to fill the
            // stuck window with a stale sample position, so the first ~0.3 s of chasing
            // a new target looked like "no movement" and fired a false 2 s side-step,
            // most visibly on slow P.E.K.K.A (0.75 tiles/s -> under 0.35 in that time).
            if (stats == null || stats.isFlying || IsFrozen || _isJumping || IsPossessed || !_wantsToMove)
            {
                _stuckTimer = 0f;
                _stuckSamplePos = transform.position;
                return;
            }

            _stuckTimer += Time.deltaTime;
            if (_stuckTimer < 1f) return;

            float moved = FlatDistance(transform.position, _stuckSamplePos);
            bool stuck = _unstuckCooldown <= 0f && moved < 0.35f;
            _stuckSamplePos = transform.position;
            _stuckTimer = 0f;

            if (stuck) BeginUnstuckSteer();
        }

        private bool IsTargetInAttackRange()
        {
            if (stats == null) return false;
            if (_lockedUnit != null && _lockedUnit.IsAlive)
            {
                return CalcUnitDistance(_lockedUnit) <= GetMeleeEngageRange(_lockedUnit);
            }
            if (_lockedTower != null && _lockedTower.IsAlive)
            {
                float d = FlatDistance(transform.position, _lockedTower.GetClosestPoint(transform.position));
                return d <= stats.attackRange + 0.15f;
            }
            return false;
        }

        /// <summary>
        /// Short-window deadlock catch: a unit that is trying to walk (BuildingsOnly, or any
        /// unit not yet inside attack range of its target) but barely moved over 0.25 s gets
        /// a one-shot sideways impulse perpendicular to its target direction. Team 0 always
        /// goes +side, team 1 the opposite side, so two head-on enemies separate instead of
        /// mirroring each other back into the same overlap.
        /// </summary>
        private void CheckAntiStuckSideImpulse()
        {
            if (stats == null || IsFrozen || _isJumping || IsPossessed || !_wantsToMove)
            {
                _antiStuckTimer = 0f;
                _antiStuckSamplePos = transform.position;
                return;
            }

            bool buildingsOnly = stats.targetType == TargetType.BuildingsOnly;
            if (!buildingsOnly && IsTargetInAttackRange())
            {
                _antiStuckTimer = 0f;
                _antiStuckSamplePos = transform.position;
                return;
            }

            _antiStuckTimer += Time.deltaTime;
            if (_antiStuckTimer < AntiStuckWindow) return;

            float moved = FlatDistance(transform.position, _antiStuckSamplePos);
            _antiStuckTimer = 0f;
            _antiStuckSamplePos = transform.position;

            if (moved >= AntiStuckMoveThreshold) return;
            if (_antiStuckCooldown > 0f) return;

            ApplyAntiStuckSideImpulse();
        }

        private void ApplyAntiStuckSideImpulse()
        {
            Vector3 dir = PlanarTargetDirection;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f)
            {
                dir = transform.forward;
                dir.y = 0f;
            }
            if (dir.sqrMagnitude < 0.0001f) dir = Vector3.forward;
            dir.Normalize();

            // Deterministic side by team: Player (TeamId 0) -> +1, Enemy (TeamId 1) -> -1.
            // Choose the team's preferred world axis, projected perpendicular to the target
            // direction (and swap to Z when the target runs along X). Opposing units thus
            // always get opposite lateral directions.
            float side = TeamId == 0 ? 1f : -1f;
            Vector3 preferred = new Vector3(side, 0f, 0f);
            if (Mathf.Abs(Vector3.Dot(preferred, dir)) > 0.9f)
            {
                preferred = new Vector3(0f, 0f, side);
            }
            Vector3 impulseDir = preferred - Vector3.Dot(preferred, dir) * dir;
            impulseDir.y = 0f;
            if (impulseDir.sqrMagnitude < 0.0001f)
            {
                impulseDir = Vector3.Cross(Vector3.up, dir);
            }
            if (impulseDir.sqrMagnitude < 0.0001f) impulseDir = Vector3.right;

            ApplyPushOffset(impulseDir.normalized * AntiStuckImpulseDistance);
            _antiStuckCooldown = AntiStuckCooldownSeconds;
            _antiStuckTimer = 0f;
            _antiStuckSamplePos = transform.position;
        }

        private void BeginUnstuckSteer()
        {
            // Steer sideways to the NEAREST lane first, then let normal NavMesh pathing take
            // over. No teleport-style pushes: the unit walks around the obstacle on its own.
            // (The old tower-direction choice sent units east of the right tower all the
            // way across the arena to x=-5.5 - looking like they hunted off to the other side.)
            float laneX = transform.position.x < 0f ? -5.5f : 5.5f;
            _unstuckDestination = new Vector3(laneX, transform.position.y, transform.position.z);
            _unstuckTimer = 2f;
            _unstuckCooldown = 3f;
            _hasNavDestination = false;

            if (_agent != null && _agent.enabled) _agent.ResetPath();
        }

        private void MoveToward(Vector3 worldDestination)
        {
            _wantsToMove = true;

            if (stats.isFlying)
            {
                Vector3 dir = worldDestination - transform.position;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f)
                {
                    dir.Normalize();
                    transform.position += dir * (GetCurrentMoveSpeed() * Time.deltaTime);
                    FaceDirection(dir);
                }
                return;
            }

            // Hog Rider direct river jump - only from the river bank band (he walks up to
            // the river first; a Hog deployed behind his own tower must not leap across
            // the whole half/bridge from far away).
            if (stats.canJumpRiver && _riverJumpCooldown <= 0f)
            {
                float myZ = transform.position.z;
                float destZ = worldDestination.z;
                bool crossingRiver = (myZ < -0.9f && destZ > 0.9f && myZ > -2.3f) ||
                                     (myZ > 0.9f && destZ < -0.9f && myZ < 2.3f);
                if (crossingRiver && !IsOverBridge(transform.position.x))
                {
                    float targetZ = myZ < 0f ? 1.55f : -1.55f;
                    Vector3 landPos = new Vector3(transform.position.x, transform.position.y, targetZ);
                    if (NavMesh.SamplePosition(landPos, out NavMeshHit landHit, 1.5f, NavMesh.AllAreas))
                    {
                        BeginJump(landHit.position, 0.42f, false);
                        _riverJumpCooldown = 2.0f;
                        return;
                    }
                }
            }

            if (_agent != null && _agent.enabled && _agent.isOnNavMesh)
            {
                _agent.isStopped = false;
                Vector3 dest = NavMesh.SamplePosition(worldDestination, out NavMeshHit navHit, 1.5f, NavMesh.AllAreas)
                    ? navHit.position
                    : worldDestination;
                // Re-setting the destination every frame resets the agent's steering and can
                // stall fast units sharing a lane; only repath when the target actually
                // moved. An unreachable destination (PathPartial/Invalid) must NOT retrigger
                // every frame - that burns a full pathfind per frame per unit.
                if (!_hasNavDestination ||
                    Vector3.Distance(dest, _lastNavDestination) > 0.4f ||
                    !_agent.hasPath)
                {
                    _agent.SetDestination(dest);
                    _lastNavDestination = dest;
                    _hasNavDestination = true;
                }
            }
        }

        private void BeginJump(Vector3 targetPos, float duration, bool impactDamage)
        {
            _kbSliding = false;
            _isJumping = true;
            _hasNavDestination = false;
            _jumpStart = transform.position;
            _jumpEnd = targetPos;
            _jumpGroundY = transform.position.y;
            _jumpIsDeployDrop = false;
            _landSquashTimer = 0f;
            _jumpDuration = Mathf.Max(0.15f, duration);
            _jumpElapsed = 0f;
            _jumpDealsImpactDamage = impactDamage;

            if (_agent != null && _agent.enabled)
            {
                _agent.ResetPath();
                _agent.enabled = false;
            }

            FaceDirection(targetPos - transform.position);
        }

        private void UpdateJump()
        {
            _jumpElapsed += Time.deltaTime;
            float t = Mathf.Clamp01(_jumpElapsed / _jumpDuration);
            if (_jumpIsDeployDrop)
            {
                // Mega Knight deploy entrance: accelerating free-fall straight down.
                float fall = t * t;
                Vector3 dropPos = Vector3.Lerp(_jumpStart, _jumpEnd, fall);
                transform.position = dropPos;
                if (IsPossessed && _rb != null)
                {
                    _rb.position = dropPos;
                    _rb.linearVelocity = Vector3.zero;
                }
            }
            else
            {
                Vector3 pos = Vector3.Lerp(_jumpStart, _jumpEnd, t);
                float arc = Mathf.Sin(t * Mathf.PI) * 1.25f;
                pos.y = _jumpStart.y + arc;
                transform.position = pos;
                if (IsPossessed && _rb != null)
                {
                    // Keep the FP rigidbody glued to the arc (FixedUpdate zeroes its
                    // velocity while jumping, but position must follow the transform).
                    _rb.position = pos;
                    _rb.linearVelocity = Vector3.zero;
                }
            }

            if (t >= 1f)
            {
                _isJumping = false;
                bool wasDeployDrop = _jumpIsDeployDrop;
                _jumpIsDeployDrop = false;
                Vector3 land = _jumpEnd;
                land.y = wasDeployDrop ? _jumpGroundY : _jumpStart.y;
                if (!wasDeployDrop && NavMesh.SamplePosition(land, out NavMeshHit hit, 1.5f, NavMesh.AllAreas))
                {
                    land = hit.position;
                }
                transform.position = land;
                if (wasDeployDrop)
                {
                    _landSquashTimer = MegaKnightLandSquashDuration;
                }

                if (_iceExplosionOnLand)
                {
                    _iceExplosionOnLand = false;
                    ExecuteIceSpiritExplosion(land);
                    if (!IsAlive) return;
                }

                if (_jumpDealsImpactDamage && stats.spawnOrJumpDamage > 0f)
                {
                    float r = stats.splashRadius > 0f ? stats.splashRadius : 1.5f;
                    SimpleProjectile.ApplySplashDamage(land, r, stats.spawnOrJumpDamage, team, stats.targetType);
                    SpellEffect.SpawnFlashRing(land, r, stats.cardTint, 0.25f);
                    ApplyRadialPushback(land, r, 1.0f);
                }

                if (IsPossessed)
                {
                    _rb.position = transform.position;
                    _rb.linearVelocity = Vector3.zero;
                }
                else
                {
                    ConfigureAgentOrBuilding();
                    if (_agent != null && _agent.enabled)
                    {
                        _agent.Warp(transform.position);
                    }
                }
            }
        }

        /// <summary>
        /// Third-person projectile spawn point: from the actual weapon anchor for
        /// Princess (arrow tip), Wizard (palm flame orb), Witch (staff skull) and
        /// Musketeer (musket muzzle) - cached FBX nodes that follow the arm animation.
        /// Spear Goblin and primitive fallback models use
        /// hand-tuned local offsets. The building Cannon spawns at its barrel tip.
        /// FP shots don't use this (they originate at the FP viewmodel weapon /
        /// camera offset instead).
        /// </summary>
        private Vector3 GetWeaponMuzzle()
        {
            float s = _isFbxModel ? 1f : (stats != null ? Mathf.Clamp(stats.visualScale, 0.7f, 1.8f) : 1f);

            if (stats != null && stats.category == CardCategory.Building)
            {
                Vector3 forward = transform.forward;
                forward.y = 0f;
                forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;
                // Spawn at the actual barrel tip. transform.forward is useless
                // here (building roots never rotate), which made enemy Cannons
                // fire out of their rear while the barrel pointed the right way.
                if (_buildingMuzzle != null) return _buildingMuzzle.position;
                if (_aimPivot != null)
                {
                    Vector3 barrelFwd = _isFbxBuilding
                        ? _aimPivot.TransformDirection(Vector3.down)
                        : _aimPivot.forward;
                    barrelFwd.y = 0f;
                    barrelFwd = barrelFwd.sqrMagnitude > 0.001f ? barrelFwd.normalized : forward;
                    return _aimPivot.position + barrelFwd * 0.55f * s;
                }
                return transform.position + Vector3.up * 1.05f * s + forward * 0.5f * s;
            }

            if (_weaponTip != null) return _weaponTip.position;

            // Fallback offsets (primitive fallback models / Spear Goblin's hand).
            Vector3 fwd = transform.forward;
            fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            Vector3 local;
            switch (stats != null ? stats.unitName : "")
            {
                case "Princess": local = new Vector3(-0.40f, 0.92f, 0.32f); break;
                case "Wizard": local = new Vector3(0.34f, 1.08f, 0.44f); break;
                case "Witch": local = new Vector3(0.29f, 1.60f, 0.70f); break;
                case "Musketeer": local = new Vector3(0.06f, 1.16f, 0.72f); break;
                case "Spear Goblin": local = new Vector3(0.25f, 1.00f, 0.65f); break;
                default: local = new Vector3(0f, 1.05f, 0.45f); break;
            }
            return transform.position + (right * local.x + Vector3.up * local.y + fwd * local.z) * s;
        }

        private void TryPerformAttack(HealthComponent target, Vector3 targetPoint)
        {
            if (target == null || !target.IsAlive || _attackTimer > 0f) return;

            if (stats.isSuicideAttack)
            {
                if (stats.unitName == "Ice Spirit") BeginIceSpiritJump(targetPoint);
                else ExecuteIceSpiritExplosion(targetPoint);
                return;
            }

            _attackTimer = GetCurrentAttackCooldown();
            TriggerAttackFeedback();

            if (stats.unitName == "Balloon")
            {
                WeaponProjectile.SpawnBombDrop(stats, transform.position + Vector3.up * 1.55f, targetPoint, target, team);
                return;
            }

            if (stats.IsRanged || stats.category == CardCategory.Building)
            {
                // Shots leave from the weapon, not the body centre. Splash impacts are centred
                // on the target itself (unit/tower centre), not its near edge.
                Vector3 origin = GetWeaponMuzzle();
                Vector3 splashCenter = target != null ? target.transform.position : targetPoint;

                if (stats.category != CardCategory.Building && SplashProjectile.IsSplashUnit(stats))
                {
                    SplashProjectile.Spawn(stats, origin, splashCenter, team);
                    return;
                }

                if (stats.unitName == "Spear Goblin")
                {
                    WeaponProjectile.SpawnSpear(stats, origin, targetPoint, target, team);
                    return;
                }

                if (stats.unitName == "Musketeer")
                {
                    WeaponProjectile.SpawnBullet(stats, origin, targetPoint, target, team);
                    return;
                }

                ProjectileVisualType pType = stats.category == CardCategory.Building
                    ? ProjectileVisualType.Cannonball
                    : ProjectileVisualType.MagicBolt;

                // Building Cannon balls sized to its barrel (0.26 authored × 1.6 world ≈ 0.42).
                SimpleProjectile.Spawn(
                    origin, target, stats.damage, 18f,
                    pType, team, stats.splashRadius, stats.targetType,
                    pType == ProjectileVisualType.Cannonball ? 1.4f : 1f);
                return;
            }

            if (stats.splashRadius > 0f)
            {
                if (IsMegaKnight)
                {
                    ScheduleMegaSlam(target, targetPoint);
                }
                else
                {
                    // Splash is centred on the target's centre, not its near edge.
                    Vector3 splashCenter = target != null ? target.transform.position : targetPoint;
                    SimpleProjectile.ApplySplashDamage(splashCenter, stats.splashRadius, stats.damage, team, stats.targetType);
                    SpellEffect.SpawnFlashRing(splashCenter, stats.splashRadius, stats.cardTint, 0.16f);
                }
            }
            else
            {
                if (IsMeleeUnit) ScheduleDelayedHit(target);
                else target.TakeDamage(stats.damage);
            }
        }

        private void ExecuteIceSpiritExplosion(Vector3 center)
        {
            float r = stats.splashRadius > 0f ? stats.splashRadius : 1.5f;
            SimpleProjectile.ApplySplashDamage(center, r, stats.damage, team, stats.targetType);
            if (stats.freezeDuration > 0f)
            {
                for (int i = 0; i < ActiveUnits.Count; i++)
                {
                    UnitController u = ActiveUnits[i];
                    if (u == null || !u.IsAlive || u.Team == team) continue;
                    if (FlatDistance(center, u.transform.position) <= r + 0.35f)
                    {
                        u.ApplyFreeze(stats.freezeDuration);
                    }
                }

                // Ice Spirit freeze also hits towers in the blast (CR: it can freeze a Crown Tower).
                for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
                {
                    TowerController tower = TowerController.ActiveTowers[i];
                    if (tower == null || !tower.IsAlive || tower.Team == team) continue;
                    if (FlatDistance(center, tower.GetClosestPoint(center)) <= r + 0.35f)
                    {
                        tower.ApplyFreeze(stats.freezeDuration);
                    }
                }
            }
            SpellEffect.SpawnFlashRing(center, r, new Color(0.35f, 0.85f, 1f), 0.3f);
            _health.TakeDamage(stats.maxHealth * 10f);
        }

        private void SpawnPeriodicMinions()
        {
            // Cache the prefab once (was a scene-wide FindAnyObjectByType per minion).
            if (_minionPrefab == null)
            {
                var spawner = FindAnyObjectByType<ClashRoyale.Player.UnitSpawner>();
                _minionPrefab = spawner != null ? spawner.UnitPrefab : null;
            }
            if (_minionPrefab == null) return;

            for (int i = 0; i < stats.secondarySpawnCount; i++)
            {
                float angle = (i / (float)stats.secondarySpawnCount) * Mathf.PI * 2f;
                Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.9f;
                Vector3 pos = transform.position + offset;
                if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 1.5f, NavMesh.AllAreas))
                {
                    pos = hit.position;
                }

                UnitController minion = Instantiate(_minionPrefab, pos, transform.rotation);
                minion.name = $"{team}_{stats.secondarySpawnUnit.unitName}";
                minion.SetSpawnParent(this);
                minion.Initialize(team, stats.secondarySpawnUnit, false);
            }
        }

        private UnitController FindNearestValidEnemyUnit(float maxRange, out float bestDistance, out float bestScore)
        {
            UnitController best = null;
            bestDistance = float.MaxValue;
            bestScore = float.MaxValue;

            for (int i = 0; i < ActiveUnits.Count; i++)
            {
                UnitController candidate = ActiveUnits[i];
                if (candidate == null || !candidate.IsAlive || candidate.Team == team) continue;
                if (!SimpleProjectile.CanHitUnit(stats.targetType, candidate)) continue;

                // Physical distance: for buildings the edge distance (centre distance minus
                // the building's footprint radius, e.g. Cannon 3x3 -> 1.5), otherwise
                // centre distance. The same footprint radius is used by CalcUnitDistance
                // (attack range) and by the lock-expiry check, so detection, attacking
                // and lock lifetime all agree. BuildingsOnly units (Hog Rider, Balloon,
                // Ice Golem) are scored by this real distance only - there is no extra
                // attraction range bonus or score discount.
                bool isBuilding = candidate.Stats != null && candidate.Stats.category == CardCategory.Building;
                float centreDistance = FlatDistance(transform.position, candidate.transform.position);
                float edgeDistance = isBuilding
                    ? Mathf.Max(0f, centreDistance - GetFootprintRadius(candidate.Stats))
                    : centreDistance;

                if (edgeDistance > maxRange) continue;

                if (edgeDistance < bestScore)
                {
                    bestScore = edgeDistance;
                    bestDistance = edgeDistance;
                    best = candidate;
                }
            }

            return best;
        }

        private float GetFootprintRadius(UnitStats unitStats)
        {
            if (unitStats == null || unitStats.category != CardCategory.Building) return 0f;
            return Mathf.Max(1, unitStats.footprintTiles) * _tileSize * 0.5f;
        }

        /// <summary>
        /// Tower target by lane, CR-style: this unit's own-lane Princess Tower first,
        /// then the King Tower, then (only if the King is gone) the other Princess.
        /// Picking purely by edge distance made troops cross the entire arena to hunt
        /// the other lane's Princess once their own fell (e.g. after a left Princess
        /// died, a left-lane Elite at centre-north latched onto the right Princess
        /// instead of the much closer King).
        /// </summary>
        private TowerController FindNearestEnemyTower(out float bestDistance)
        {
            TowerController lanePrincess = null;
            TowerController otherPrincess = null;
            TowerController king = null;

            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                TowerController tower = TowerController.ActiveTowers[i];
                if (tower == null || !tower.IsAlive || tower.Team == team) continue;

                if (tower.IsKingTower)
                {
                    king = tower;
                }
                else if ((tower.transform.position.x < 0f) == (_laneSide == LaneSide.Left))
                {
                    lanePrincess = tower;
                }
                else
                {
                    otherPrincess = tower;
                }
            }

            TowerController best = lanePrincess != null ? lanePrincess
                : king != null ? king
                : otherPrincess;

            bestDistance = best != null
                ? FlatDistance(transform.position, best.GetClosestPoint(transform.position))
                : float.MaxValue;
            return best;
        }

        /// <summary>
        /// True when the FP laser has a lock (exact crosshair hit or nearest fallback
        /// target) and LMB would therefore do something. Drives the crosshair turning
        /// green in the HUD.
        /// </summary>
        public bool IsManualTargetUnderCrosshair()
        {
            if (_isNetworkPuppet) return false;
            if (!IsAlive || stats == null) return false;
            Vector3 aimDir = transform.forward;
            aimDir.y = 0f;
            if (aimDir.sqrMagnitude < 0.001f) aimDir = Vector3.forward;
            aimDir.Normalize();
            if (stats.unitName == "Mega Knight" && HasMegaJumpTarget(aimDir)) return true;
            return GetManualLaserTarget(aimDir, out _, out _) != null;
        }

        /// <summary>Nearest valid target inside the Mega Knight jump band (3.5-5 tiles,
        /// edge distance for towers): used by both the actual FP jump and the green
        /// crosshair indicator, so any jumpable target counts - not just the nearest
        /// enemy overall.</summary>
        private HealthComponent FindMegaJumpTarget(Vector3 aimDir)
        {
            HealthComponent best = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < ActiveUnits.Count; i++)
            {
                UnitController c = ActiveUnits[i];
                if (c == null || !c.IsAlive || c.Team == team) continue;
                if (!SimpleProjectile.CanHitUnit(stats.targetType, c)) continue;
                Vector3 toC = c.transform.position - transform.position;
                toC.y = 0f;
                float d = toC.magnitude;
                if (d < 3.5f || d > 5.0f) continue;
                float dot = d > 0.05f ? Vector3.Dot(aimDir, toC / d) : 1f;
                if (dot < 0.15f) continue;
                if (d < bestDist) { bestDist = d; best = c.Health; }
            }

            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                TowerController tw = TowerController.ActiveTowers[i];
                if (tw == null || !tw.IsAlive || tw.Team == team) continue;
                Vector3 toT = tw.GetClosestPoint(transform.position) - transform.position;
                toT.y = 0f;
                float d = toT.magnitude;
                if (d < 3.5f || d > 5.0f) continue;
                float dot = d > 0.05f ? Vector3.Dot(aimDir, toT / d) : 1f;
                if (dot < 0.10f) continue;
                if (d < bestDist) { bestDist = d; best = tw.Health; }
            }

            return best;
        }

        private bool HasMegaJumpTarget(Vector3 aimDir)
        {
            if (_isJumping || _jumpCooldownTimer > 0f) return false;
            return FindMegaJumpTarget(aimDir) != null;
        }

        /// <summary>
        /// FP laser-pointer target selection: first an exact camera-center raycast
        /// (whatever the crosshair is actually over wins, even if something else is
        /// nearer), otherwise the nearest valid enemy in the usual aim cone/range.
        /// exactLock reports which mode matched; laserPoint is where the laser line
        /// should end (ray hit point, or fallback target centre).
        /// </summary>
        public HealthComponent GetManualLaserTarget(Vector3 aimDir, out bool exactLock, out Vector3 laserPoint)
        {
            exactLock = false;
            laserPoint = transform.position + Vector3.up * 0.8f;
            if (stats == null) return null;

            if (IsPossessed && !_isRemotePossessed && Camera.main != null)
            {
                Camera cam = Camera.main;
                float maxDist = stats.attackRange + 3f;
                RaycastHit[] hits = Physics.RaycastAll(
                    cam.transform.position, cam.transform.forward, maxDist,
                    Physics.AllLayers, QueryTriggerInteraction.Ignore);
                System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                foreach (RaycastHit hit in hits)
                {
                    UnitController u = hit.collider.GetComponentInParent<UnitController>();
                    if (u != null)
                    {
                        if (u == this || !u.IsAlive || u.Team == team) continue;
                        if (!SimpleProjectile.CanHitUnit(stats.targetType, u)) continue;
                        Vector3 toC = u.transform.position - transform.position;
                        toC.y = 0f;
                        float d = toC.magnitude;
                        if (u.Stats != null && u.Stats.category == CardCategory.Building)
                        {
                            d = Mathf.Max(0f, d - GetFootprintRadius(u.Stats));
                        }
                        if (d > stats.attackRange + 0.5f) continue;
                        exactLock = true;
                        laserPoint = hit.point;
                        return u.Health;
                    }

                    TowerController tw = hit.collider.GetComponentInParent<TowerController>();
                    if (tw != null)
                    {
                        if (!tw.IsAlive || tw.Team == team) continue;
                        Vector3 toT = tw.GetClosestPoint(transform.position) - transform.position;
                        toT.y = 0f;
                        if (toT.magnitude > stats.attackRange + 0.5f) continue;
                        exactLock = true;
                        laserPoint = hit.point;
                        return tw.Health;
                    }
                }
            }

            HealthComponent fallback = FindBestManualAttackTarget(aimDir, stats.attackRange + 0.5f);
            if (fallback != null)
            {
                laserPoint = fallback.transform.position + Vector3.up * 0.8f;
            }
            return fallback;
        }

        private HealthComponent FindBestManualAttackTarget(Vector3 aimDir, float maxRange)
        {
            HealthComponent bestTarget = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < ActiveUnits.Count; i++)
            {
                UnitController candidate = ActiveUnits[i];
                if (candidate == null || !candidate.IsAlive || candidate.Team == team) continue;
                if (!SimpleProjectile.CanHitUnit(stats.targetType, candidate)) continue;

                Vector3 toTarget = candidate.transform.position - transform.position;
                toTarget.y = 0f;
                float dist = toTarget.magnitude;
                if (candidate.Stats != null && candidate.Stats.category == CardCategory.Building)
                {
                    dist = Mathf.Max(0f, dist - GetFootprintRadius(candidate.Stats));
                }
                if (dist > maxRange) continue;

                float dot = dist > 0.05f ? Vector3.Dot(aimDir, toTarget / dist) : 1f;
                if (dot >= 0.15f || (!stats.IsRanged && dist <= 1.0f))
                {
                    if (dist < bestScore)
                    {
                        bestScore = dist;
                        bestTarget = candidate.Health;
                    }
                }
            }

            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                TowerController tower = TowerController.ActiveTowers[i];
                if (tower == null || !tower.IsAlive || tower.Team == team) continue;

                Vector3 closest = tower.GetClosestPoint(transform.position);
                Vector3 toTower = closest - transform.position;
                toTower.y = 0f;
                float dist = toTower.magnitude;
                if (dist > maxRange) continue;

                float dot = dist > 0.05f ? Vector3.Dot(aimDir, toTower / dist) : 1f;
                if (dot >= 0.10f || (!stats.IsRanged && dist <= 1.1f))
                {
                    if (dist < bestScore)
                    {
                        bestScore = dist;
                        bestTarget = tower.Health;
                    }
                }
            }

            return bestTarget;
        }

        /// <summary>
        /// True when an enemy building is within manual-attack range of this unit: crown
        /// towers, plus any unit whose stats category is Building (Cannon today, any future
        /// building tomorrow). Same range margin and aim cone as FindBestManualAttackTarget.
        /// </summary>
        private bool IsBuildingInManualRange(Vector3 aimDir)
        {
            float maxRange = stats.attackRange + 0.5f;

            for (int i = 0; i < ActiveUnits.Count; i++)
            {
                UnitController candidate = ActiveUnits[i];
                if (candidate == null || !candidate.IsAlive || candidate.Team == team) continue;
                if (candidate.Stats == null || candidate.Stats.category != CardCategory.Building) continue;

                Vector3 toTarget = candidate.transform.position - transform.position;
                toTarget.y = 0f;
                float dist = Mathf.Max(0f, toTarget.magnitude - GetFootprintRadius(candidate.Stats));
                if (dist > maxRange) continue;

                float dot = dist > 0.05f ? Vector3.Dot(aimDir, toTarget.normalized) : 1f;
                if (dot >= 0.15f || (!stats.IsRanged && dist <= 1.0f)) return true;
            }

            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                TowerController tower = TowerController.ActiveTowers[i];
                if (tower == null || !tower.IsAlive || tower.Team == team) continue;

                Vector3 toTower = tower.GetClosestPoint(transform.position) - transform.position;
                toTower.y = 0f;
                float dist = toTower.magnitude;
                if (dist > maxRange) continue;

                float dot = dist > 0.05f ? Vector3.Dot(aimDir, toTower / dist) : 1f;
                if (dot >= 0.10f || (!stats.IsRanged && dist <= 1.1f)) return true;
            }

            return false;
        }

        private void TriggerAttackFeedback()
        {
            _attackAnimDuration = GetAttackAnimationDuration();
            _attackAnimTimer = _attackAnimDuration;
        }

        private float GetAttackAnimationDuration()
        {
            if (stats == null) return 0.42f;

            // All melee troops: the swing animation spans almost the entire attack cycle,
            // leaving a fixed 0.2 s rest before the next attack can start (e.g. Knight
            // 1.2 s hit speed -> 1.0 s swing + 0.2 s rest; Mega Knight 1.7 -> 1.5 + 0.2).
            // Damage lands on the impact frame of that swing (see ScheduleDelayedHit).
            if (IsMeleeUnit)
            {
                return Mathf.Clamp(GetCurrentAttackCooldown() - AttackRestSeconds, 0.35f, 2.4f);
            }

            // Longer cooldowns and heavier units get a heavier, slower swing. Rage (and
            // slow) scale the effective hit speed so the animation speeds up with the attacks.
            float effectiveHitSpeed = stats.hitSpeed / Mathf.Max(0.25f, GetSpeedMultiplier());
            float baseDuration = Mathf.Clamp(effectiveHitSpeed * 0.34f, 0.34f, 0.5f);
            return baseDuration + 0.1f * AttackWeight;
        }

        /// <summary>
        /// Queues the Mega Knight's damage for the impact frame of the slam, so the hit lands
        /// when the fists hit the ground instead of when the windup starts.
        /// </summary>
        private void ScheduleMegaSlam(HealthComponent target, Vector3 point)
        {
            _pendingSlamTarget = target;
            _pendingSlamPoint = point;
            _pendingSlamQueued = true;

            // Impact happens after the anticipation + strike portions of the slam.
            float impactFraction = ProceduralAnim.AnticipationPortion + ProceduralAnim.StrikePortion;
            _pendingSlamTimer = Mathf.Max(0.05f, _attackAnimDuration * impactFraction);
        }

        private void UpdatePendingSlam()
        {
            if (!_pendingSlamQueued || stats == null) return;

            _pendingSlamTimer -= Time.deltaTime;
            if (_pendingSlamTimer > 0f) return;

            _pendingSlamQueued = false;

            Vector3 point = _pendingSlamPoint;
            if (_pendingSlamTarget != null && _pendingSlamTarget.IsAlive)
            {
                Vector3 targetPos = _pendingSlamTarget.transform.position;
                float maxDist = stats.attackRange + Mathf.Max(1f, stats.splashRadius) + 1.5f;
                if (FlatDistance(transform.position, targetPos) <= maxDist) point = targetPos;
            }

            float radius = stats.splashRadius > 0f ? stats.splashRadius : 1.2f;
            SimpleProjectile.ApplySplashDamage(point, radius, stats.damage, team, stats.targetType);
            SpellEffect.SpawnFlashRing(point, radius, stats.cardTint, 0.22f);
            ApplyRadialPushback(point, radius, 1.0f);

            _pendingSlamTarget = null;
        }

        /// <summary>
        /// Melee damage lands on the impact frame of the swing animation (halfway through
        /// the cooldown-spanning swing), not the moment the windup starts.
        /// </summary>
        private void ScheduleDelayedHit(HealthComponent target)
        {
            _pendingHitTarget = target;
            _pendingHitQueued = true;
            float impactFraction = ProceduralAnim.AnticipationPortion + ProceduralAnim.StrikePortion;
            _pendingHitTimer = Mathf.Max(0.05f, _attackAnimDuration * impactFraction);
            _pendingHitWindup = _pendingHitTimer;
        }

        private void UpdatePendingHit()
        {
            if (!_pendingHitQueued || stats == null) return;

            _pendingHitTimer -= Time.deltaTime;
            if (_pendingHitTimer > 0f) return;

            _pendingHitQueued = false;
            HealthComponent target = _pendingHitTarget;
            _pendingHitTarget = null;
            if (target == null || !target.IsAlive) return;

            bool inRange = false;
            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                TowerController tw = TowerController.ActiveTowers[i];
                if (tw != null && tw.Health == target)
                {
                    inRange = FlatDistance(transform.position, tw.GetClosestPoint(transform.position)) <= stats.attackRange + 0.6f;
                    break;
                }
            }
            if (!inRange)
            {
                // Use the same edge distance as engaging (CalcUnitDistance): raw centre
                // distance made every hit on a footprint-building (Cannon) whiff, since
                // the attacker stands a footprint+radius away from its centre. The limit
                // also covers how far the target itself can walk during the windup, so a
                // moving target does not dodge every swing of a slow melee attacker.
                UnitController targetUnit = null;
                for (int i = 0; i < ActiveUnits.Count; i++)
                {
                    if (ActiveUnits[i] != null && ActiveUnits[i].Health == target) { targetUnit = ActiveUnits[i]; break; }
                }

                if (targetUnit != null)
                {
                    float limit = GetMeleeEngageRange(targetUnit) + 0.75f;
                    if (targetUnit.Stats != null && !targetUnit.IsFrozen)
                    {
                        limit += targetUnit.Stats.movementSpeed * _pendingHitWindup;
                    }
                    inRange = CalcUnitDistance(targetUnit) <= limit;
                }
                else
                {
                    inRange = FlatDistance(transform.position, target.transform.position) <= stats.attackRange + 0.75f;
                }
            }

            if (inRange) target.TakeDamage(stats.damage);
        }

        private void UpdateAttackAnimation()
        {
            if (visualRoot == null) return;

            UpdatePendingSlam();
            UpdatePendingHit();

            // Buildings are stationary: no forward lunge, the turret does the aiming instead.
            if (stats != null && stats.category == CardCategory.Building) return;

            float baseY = (stats != null && stats.isFlying) ? 1.35f : 0f;

            if (_attackAnimTimer > 0f)
            {
                _attackAnimTimer = Mathf.Max(0f, _attackAnimTimer - Time.deltaTime);

                // No body lunge/dip on attacks: the swing is in the arm and weapon only.
                visualRoot.localPosition = new Vector3(0f, baseY, 0f);
            }
            else if (Mathf.Abs(visualRoot.localPosition.z) > 0.001f)
            {
                visualRoot.localPosition = new Vector3(0f, baseY, 0f);
            }
        }

        private void FaceDirection(Vector3 dir)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) return;

            Quaternion targetRot = Quaternion.LookRotation(dir.normalized);

            // Cannon: keep the base fixed and rotate only the turret/barrel.
            if (stats != null && stats.category == CardCategory.Building && _aimPivot != null)
            {
                if (_isFbxBuilding && _aimPivot.parent != null)
                {
                    // FBX turret lives under the exporter's X270 root conversion: its
                    // authored forward is local -Y, so a world-space LookRotation tips
                    // the barrel at the ground. Aim in LOCAL space instead, keeping the
                    // authored rest orientation: local = Qp^-1 * Ry(yaw) * Qp * L0.
                    // The turret's REST barrel direction depends on the spawn rotation
                    // (enemy units spawn turned 180), so offset the yaw by the rest
                    // direction captured at build time to keep the barrel on target.
                    float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg - _aimYawOffset;
                    Quaternion parentWorld = _aimPivot.parent.rotation;
                    Quaternion localTarget = Quaternion.Inverse(parentWorld) *
                        Quaternion.Euler(0f, yaw, 0f) * parentWorld * _aimPivotRestLocal;
                    _aimPivot.localRotation = Quaternion.Slerp(_aimPivot.localRotation, localTarget, Time.deltaTime * 10f);
                }
                else
                {
                    _aimPivot.rotation = Quaternion.Slerp(_aimPivot.rotation, targetRot, Time.deltaTime * 10f);
                }
                return;
            }

            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * 16f);
        }

        /// <summary>
        /// Deletes this troop immediately with no death effects, corpse or death blast.
        /// Used when the match enters Tiebreaker (all troops are wiped from the arena).
        /// </summary>
        public void RemoveForTiebreaker()
        {
            if (!_isNetworkPuppet && NetworkMatchController.Instance != null && NetworkMatchController.IsHost)
            {
                NetworkMatchController.Instance.NotifyHostUnitRemoved(this);
            }
            ClearFootprintOccupied();
            ActiveUnits.Remove(this);
            DestroyVisualModels();
            Destroy(gameObject);
        }

        /// <summary>
        /// Deletes the generated troop/building model objects. Called at match end to free memory;
        /// shared materials are cleared separately by MatchManager.
        /// </summary>
        public void DestroyVisualModels()
        {
            if (_troopModelRoot != null)
            {
                Destroy(_troopModelRoot);
                _troopModelRoot = null;
                _troopVisualStats = null;
            }

            if (_buildingModelRoot != null)
            {
                Destroy(_buildingModelRoot);
                _buildingModelRoot = null;
                _buildingVisualStats = null;
                _aimPivot = null;
                _buildingMuzzle = null;
            }
        }

        private void HandleDied(HealthComponent _)
        {
            ClearFootprintOccupied();

            if (_isNetworkPuppet)
            {
                ActiveUnits.Remove(this);
                DetachDeathCorpse();
                Destroy(gameObject);
                return;
            }

            if (NetworkMatchController.Instance != null && NetworkMatchController.IsHost)
            {
                NetworkMatchController.Instance.NotifyHostUnitDied(this);
            }

            if (stats != null)
            {
                float deathRadius = stats.splashRadius > 0f ? stats.splashRadius : 2f;

                if (stats.unitName == "Balloon")
                {
                    // Balloon drops a delayed ground bomb instead of dealing instant death damage.
                    BalloonDeathBomb.Spawn(team, transform.position);
                }
                else if (stats.deathDamage > 0f)
                {
                    // Death blast hits ground troops + buildings (incl. towers): filter as
                    // Ground - NOT stats.targetType, since a BuildingsOnly attacker (Ice
                    // Golem) would otherwise only ever damage buildings (round-1 fix was
                    // incomplete). Flying troops are still excluded.
                    SimpleProjectile.ApplySplashDamage(transform.position, deathRadius, stats.deathDamage, team, TargetType.Ground);
                    SpellEffect.SpawnFlashRing(transform.position, deathRadius, stats.cardTint, 0.25f);
                }

                if (stats.deathSlowDuration > 0f)
                {
                    for (int i = 0; i < ActiveUnits.Count; i++)
                    {
                        UnitController u = ActiveUnits[i];
                        if (u == null || !u.IsAlive || u.Team == team) continue;
                        if (FlatDistance(transform.position, u.transform.position) <= deathRadius)
                        {
                            u.ApplySlow(stats.deathSlowDuration, stats.deathSlowAmount);
                        }
                    }

                    // Towers caught in the death chill are slowed (and tinted) too.
                    for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
                    {
                        TowerController t = TowerController.ActiveTowers[i];
                        if (t == null || !t.IsAlive || t.Team == team) continue;
                        if (FlatDistance(transform.position, t.GetClosestPoint(transform.position)) <= deathRadius)
                        {
                            t.ApplySlow(stats.deathSlowDuration, stats.deathSlowAmount);
                        }
                    }
                }
            }

            ActiveUnits.Remove(this);
            DetachDeathCorpse();
            Destroy(gameObject);
        }

        private void DetachDeathCorpse()
        {
            GameObject corpse = _troopModelRoot;
            bool isBuilding = false;
            if (corpse == null)
            {
                corpse = _buildingModelRoot;
                isBuilding = corpse != null;
            }
            if (corpse == null) return;

            bool isFlying = stats != null && stats.isFlying;
            Vector3 worldPos = corpse.transform.position;
            Quaternion worldRot = corpse.transform.rotation;
            Vector3 worldScale = corpse.transform.lossyScale;

            corpse.transform.SetParent(null, false);
            corpse.transform.position = worldPos;
            corpse.transform.rotation = worldRot;
            corpse.transform.localScale = worldScale;
            corpse.SetActive(true);

            _troopModelRoot = null;
            _buildingModelRoot = null;
            _troopVisualStats = null;
            _buildingVisualStats = null;
            ClearAnimParts();

            float dropHeight = isFlying ? Mathf.Max(0f, worldPos.y - 0.2f) : 0f;
            DeathFallAnimation.Begin(corpse, !isBuilding, dropHeight);
        }

        private void CreatePossessPrompt()
        {
            if (_possessPromptRoot != null) return;

            GameObject root = new GameObject("PossessPrompt_E");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = new Vector3(0f, 2.65f, 0f);
            root.transform.localScale = Vector3.one * 0.02f;

            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 10;
            canvas.worldCamera = Camera.main;
            RectTransform rt = root.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(54f, 54f);

            GameObject bgGo = new GameObject("BG");
            bgGo.transform.SetParent(root.transform, false);
            RectTransform bgRt = bgGo.AddComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.sizeDelta = Vector2.zero;
            Image bg = bgGo.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.25f, 0.55f, 0.95f);

            GameObject txtGo = new GameObject("Label");
            txtGo.transform.SetParent(root.transform, false);
            RectTransform txtRt = txtGo.AddComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.sizeDelta = Vector2.zero;
            Text txt = txtGo.AddComponent<Text>();
            Font pixelFont = Resources.Load<Font>("Fonts/PressStart2P-Regular");
            txt.font = pixelFont != null ? pixelFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.text = "E";
            txt.fontSize = 28;
            txt.fontStyle = FontStyle.Normal;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = new Color(1f, 0.92f, 0.25f, 1f);

            _possessPromptRoot = root;
            _possessPromptRoot.SetActive(false);
        }

        private void OnDrawGizmosSelected()
        {
            if (stats == null) return;
            Gizmos.color = new Color(0.2f, 0.85f, 1f, 0.35f);
            Gizmos.DrawWireSphere(transform.position, stats.sightRange);
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float FlatDistanceSq(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
