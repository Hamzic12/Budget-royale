using System.Collections.Generic;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Multiplayer;
using ClashRoyale.Units;
using UnityEngine;
using UnityEngine.AI;

namespace ClashRoyale.Combat
{
    /// <summary>
    /// Defense tower controller supporting Tournament Standard (Level 11) Princess and King Towers,
    /// King Tower wake-up (on direct damage or allied Princess death), and Pocket zone unlocking.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(HealthComponent))]
    public class TowerController : MonoBehaviour
    {
        public static readonly List<TowerController> ActiveTowers = new List<TowerController>();

        [Header("Tower Identity")]
        [SerializeField] private TeamSide team = TeamSide.Player;
        [SerializeField] private bool isKingTower;
        [SerializeField] private LaneSide laneSide = LaneSide.Left;
        [SerializeField] private float maxHealth = 3052f;

        [Header("Tower Combat (Level 11 Standard)")]
        [SerializeField] private float attackDamage = 109f;
        [Tooltip("Seconds between shots (Princess: 0.8s, King: 1.0s)")]
        [SerializeField] private float hitSpeed = 0.8f;
        [Tooltip("Range measured from tower edge in tiles (Princess: 7.5, King: 7.0)")]
        [SerializeField] private float attackRange = 7.5f;
        [SerializeField] private TargetType targetType = TargetType.AirAndGround;
        [SerializeField] private float projectileSpeed = 18f;

        [Header("Visual Turret References")]
        [SerializeField] private Transform turretHead;
        [SerializeField] private GameObject kingCannonVisual;
        [SerializeField] private Transform firePoint;

        private HealthComponent _health;
        private Collider _collider;
        private MatchManager _matchManager;
        private ArenaGrid _arenaGrid;
        private float _attackTimer;
        // Total length (real seconds) of the cooldown currently in progress, including
        // the Rage/Slow rate. The archer draw animation is driven from this effective
        // cooldown so it always releases exactly when the next shot is ready.
        private float _attackCooldownDuration = 0.8f;
        private float _freezeTimer;
        // Freeze tint (light blue, like frozen troops) so players can tell a frozen
        // tower at a glance. HP bar renderers are excluded.
        private static readonly Color IceTint = new Color(0.55f, 0.85f, 1f);
        private static readonly Color SlowTint = new Color(0.78f, 0.93f, 1f);
        private float _slowTimer;
        private float _slowAmount;
        private float _rageTimer;
        private float _rageMultiplier = 1f;
        private Color _rageTint = new Color(0.75f, 0.2f, 0.88f);
        private readonly System.Collections.Generic.List<Renderer> _freezeRenderers = new System.Collections.Generic.List<Renderer>();
        private readonly System.Collections.Generic.List<Color> _freezeOriginalColors = new System.Collections.Generic.List<Color>();
        private MaterialPropertyBlock _freezePropBlock;
        private bool _freezeCoated;
        private float _archerRecoilTimer;
        private float _archerDraw;
        private bool _archerHasTarget;
        private Transform _princessFigure;
        private Transform _princessBow;
        private Transform _princessArrow;
        private Transform _princessArrowTip;
        private Vector3 _arrowTipBasePos;
        private Transform _princessBowString;
        private Transform _bowTipU;
        private Transform _bowTipD;
        private Transform _stringSegTop;
        private Transform _stringSegBot;
        // FBX Tower_Princess figure: Draw blendshape renderers + arrow group (WeaponR).
        private readonly System.Collections.Generic.List<(SkinnedMeshRenderer renderer, int index)> _towerDrawRenderers =
            new System.Collections.Generic.List<(SkinnedMeshRenderer, int)>();
        private Transform _princessWeaponR;
        // Actual arrow-tip node (FBX TP_ArrowTip / primitive PrincessArrowTip):
        // tower arrows spawn here instead of the fixed FirePoint offset.
        private Transform _princessShotOrigin;
        private Vector3 _bowBasePos;
        private Vector3 _arrowBasePos;
        private float _princessBaseY;
        private bool _isWeaponActive;
        private bool _visualsBuilt;
        private bool _editorPreviewQueued;
        private UnitController _lockedTarget;

        public TeamSide Team => team;
        public bool IsKingTower => isKingTower;
        public LaneSide Lane => laneSide;
        public bool IsAlive => _health != null && _health.IsAlive;
        public bool IsWeaponActive => _isWeaponActive;
        public bool IsFrozen => _freezeTimer > 0f;
        public HealthComponent Health => _health;

        public void ApplyFreeze(float duration)
        {
            if (_health != null && _health.IsNetworkPuppet) return;
            _freezeTimer = Mathf.Max(_freezeTimer, duration);
        }

        public void ApplySlow(float duration, float amount)
        {
            if (_health != null && _health.IsNetworkPuppet) return;
            _slowTimer = Mathf.Max(_slowTimer, duration);
            _slowAmount = Mathf.Max(_slowAmount, amount);
        }

        public void ApplyRage(float duration, float multiplier, Color tint)
        {
            if (_health != null && _health.IsNetworkPuppet) return;
            _rageTimer = Mathf.Max(_rageTimer, duration);
            _rageMultiplier = multiplier;
            _rageTint = tint;
        }

        private void Awake()
        {
            if (!Application.isPlaying)
            {
                // Edit Mode preview only. Runtime initialization happens in Play/build.
                BuildTowerVisuals();
                return;
            }

            _health = GetComponent<HealthComponent>();
            _collider = GetComponent<Collider>();
            _matchManager = FindAnyObjectByType<MatchManager>();
            _arenaGrid = FindAnyObjectByType<ArenaGrid>();
            _attackCooldownDuration = Mathf.Max(0.1f, hitSpeed);

            _health.Initialize(team, maxHealth);

            // Dynamic carving obstacle: the baked NavMesh has NO tower holes (baked
            // without tower meshes), this carves the footprint out at runtime while
            // the tower stands - units path around it - and disabling it on death
            // (SetActive(false)) instantly returns the spot to walkable field.
            var obst = GetComponent<NavMeshObstacle>();
            if (obst == null) obst = gameObject.AddComponent<NavMeshObstacle>();
            obst.shape = NavMeshObstacleShape.Box;
            obst.size = Vector3.one;
            obst.center = Vector3.zero;
            obst.carving = true;

            _health.SetShowHpNumber(true);
            _health.OnHealthChanged += HandleHealthChanged;
            _health.OnDied += HandleTowerDestroyed;

            BuildTowerVisuals();
            RefreshFreezeRenderers();

            // Princess towers start active; King tower sleeps until damaged or allied Princess falls.
            // The King's HP bar (and number) stays hidden while he sleeps.
            _isWeaponActive = !isKingTower;
            _health.SetHealthBarVisible(_isWeaponActive);
            if (kingCannonVisual != null)
            {
                kingCannonVisual.SetActive(!isKingTower);
            }
        }

        private void BuildTowerVisuals()
        {
            if (_visualsBuilt || transform == null) return;
            _visualsBuilt = true;

            TowerVisuals.Build(team, isKingTower, transform, out turretHead, out kingCannonVisual, out firePoint);

            if (!isKingTower && turretHead != null)
            {
                _princessFigure = turretHead.Find("PrincessFigure");
                _princessBaseY = _princessFigure != null ? _princessFigure.localPosition.y : 0f;
                if (_princessFigure != null)
                {
                    _princessBow = _princessFigure.Find("PrincessBow");
                    if (_princessBow != null)
                    {
                        _bowBasePos = _princessBow.localPosition;
                        _princessArrow = _princessBow.Find("PrincessArrow");
                        if (_princessArrow != null) _arrowBasePos = _princessArrow.localPosition;
                        _princessArrowTip = _princessBow.Find("PrincessArrowTip");
                        if (_princessArrowTip != null) _arrowTipBasePos = _princessArrowTip.localPosition;
                        _princessBowString = _princessBow.Find("BowString");
                        _bowTipU = _princessBow.Find("BowTipU");
                        _bowTipD = _princessBow.Find("BowTipD");

                        if (_stringSegTop == null)
                        {
                            _stringSegTop = CreateTowerStringSegment(_princessBow);
                            _stringSegBot = CreateTowerStringSegment(_princessBow);
                        }
                    }

                    // FBX Tower_Princess figure (when built): bending string via the
                    // "Draw" blendshape; the nocked arrow lives in the WeaponR group.
                    _towerDrawRenderers.Clear();
                    FbxModels.CollectDrawRenderers(_princessFigure.gameObject, _towerDrawRenderers);
                    if (_towerDrawRenderers.Count > 0)
                    {
                        FbxModels.SetDrawWeight(_towerDrawRenderers, 0.85f);
                        _princessWeaponR = FindDeep(_princessFigure, "WeaponR");
                        _princessShotOrigin = FindDeep(_princessFigure, "TP_ArrowTip");
                    }
                    if (_princessShotOrigin == null) _princessShotOrigin = _princessArrowTip;
                }
            }

            if (_health != null)
            {
                float scaleY = Mathf.Abs(transform.lossyScale.y);
                float scaleZ = Mathf.Abs(transform.lossyScale.z);
                TeamSide localTeam = NetworkMatchController.LocalTeam;
                bool ownTower = team == localTeam;

                if (ownTower && scaleY > 0.001f && scaleZ > 0.001f)
                {
                    // Local player's towers (like Clash Royale): the bar + HP number sit at the
                    // FRONT-BOTTOM of the tower facing that player, not above it.
                    // Bar sits ON the tower's front face (visual half-width + a hair),
                    // higher up now that the number lives inside the bar - the princess
                    // figure on the platform stays fully visible above it.
                    // The red (Enemy) perspective camera is rotated 180 degrees, so its front
                    // face is +Z instead of -Z.
                    float frontWorld = isKingTower ? 1.72f : 1.26f;
                    float desiredWorldY = isKingTower ? 1.65f : 1.45f;
                    float zSign = localTeam == TeamSide.Enemy ? 1f : -1f;
                    _health.SetBarOffset(new Vector3(
                        0f,
                        (desiredWorldY - transform.position.y) / scaleY,
                        zSign * frontWorld / scaleZ));
                }
                else if (scaleY > 0.001f)
                {
                    // Opponent towers: keep the bar + HP number floating above the tower.
                    float desiredWorldY = isKingTower ? 4.90f : 3.75f;
                    _health.SetBarOffset(new Vector3(
                        0f,
                        (desiredWorldY - transform.position.y) / scaleY,
                        0f));
                }
            }

            NormalizeHealthBarScale();
        }

        private void NormalizeHealthBarScale()
        {
            if (_health == null) return;

            Vector3 scale = transform.lossyScale;
            _health.SetBarScale(new Vector3(
                InverseScale(scale.x),
                InverseScale(scale.y),
                InverseScale(scale.z)));
        }

        private static float InverseScale(float value)
        {
            float abs = Mathf.Abs(value);
            return abs > 0.001f ? 1f / abs : 1f;
        }

        private void OnValidate()
        {
            if (Application.isPlaying) return;

#if UNITY_EDITOR
            // Neither Destroy nor DestroyImmediate may be used directly inside OnValidate.
            // Schedule the Edit Mode preview rebuild for the next editor tick instead.
            if (!_editorPreviewQueued)
            {
                _editorPreviewQueued = true;
                UnityEditor.EditorApplication.delayCall += BuildEditorPreviewDelayed;
            }
#endif
        }

        private void BuildEditorPreviewDelayed()
        {
#if UNITY_EDITOR
            _editorPreviewQueued = false;
#endif
            if (Application.isPlaying || this == null) return;

            _visualsBuilt = false;
            BuildTowerVisuals();
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            if (!UnityEditor.EditorApplication.isPlaying)
            {
                BuildTowerVisuals();
                return;
            }
#endif
            if (!ActiveTowers.Contains(this))
            {
                ActiveTowers.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveTowers.Remove(this);
        }

        private void Update()
        {
            if (!Application.isPlaying) return;
            if (_freezeTimer > 0f) _freezeTimer -= Time.deltaTime;
            if (_slowTimer > 0f) _slowTimer -= Time.deltaTime;
            if (_rageTimer > 0f) _rageTimer -= Time.deltaTime;
            UpdateFreezeTint();
            AnimateArcherTower();
            // Network client: towers are health puppets, shots are replayed from host events.
            if (_health != null && _health.IsNetworkPuppet) return;
            if (!IsAlive || !_isWeaponActive || IsFrozen) return;
            if (_matchManager != null && !_matchManager.IsMatchActive) return;

            // Rage speeds the tower's shots up, slow slows them down (same
            // semantics as troop move speed: factor = rageMult * (1 - slowAmt)).
            float rateFactor = GetAttackRateFactor();
            float effectiveDuration = Mathf.Max(0.1f, hitSpeed) / Mathf.Max(0.01f, rateFactor);

            if (_attackTimer > 0f)
            {
                if (_attackCooldownDuration > 0.001f &&
                    !Mathf.Approximately(effectiveDuration, _attackCooldownDuration))
                {
                    // Rage/Slow started or ended mid-cooldown: rescale the remaining
                    // real time so the cooldown finishes at the same fraction of the
                    // new effective duration (and the draw animation stays in sync).
                    _attackTimer *= effectiveDuration / _attackCooldownDuration;
                    _attackCooldownDuration = effectiveDuration;
                }
                _attackTimer -= Time.deltaTime;
            }

            UnitController target = AcquireTarget();
            _archerHasTarget = target != null;
            if (target == null) return;

            AimAt(target.transform.position);

            if (_attackTimer <= 0f)
            {
                _attackCooldownDuration = effectiveDuration;
                _attackTimer = effectiveDuration;
                FireAt(target.Health);
            }
        }

        private float GetAttackRateFactor()
        {
            float rateFactor = 1f;
            if (_rageTimer > 0f) rateFactor *= _rageMultiplier;
            if (_slowTimer > 0f) rateFactor *= Mathf.Max(0f, 1f - _slowAmount);
            return rateFactor;
        }

        private void RefreshFreezeRenderers()
        {
            _freezeRenderers.Clear();
            _freezeOriginalColors.Clear();
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.sharedMaterial == null) continue;
                bool isHealthBar = false;
                for (Transform node = r.transform; node != null; node = node.parent)
                {
                    if (node.name.Contains("HealthBar")) { isHealthBar = true; break; }
                }
                if (isHealthBar) continue;
                _freezeRenderers.Add(r);
                _freezeOriginalColors.Add(r.sharedMaterial.color);
            }
            _freezeCoated = false;
        }

        // Same status tints as troops: freeze (strong ice blue) > slow (lighter ice
        // blue) > rage (pink), on the tower model renderers in both 3P and FP views.
        private void UpdateFreezeTint()
        {
            bool frozen = _freezeTimer > 0f && IsAlive;
            bool slowed = _slowTimer > 0f && IsAlive;
            bool raged = _rageTimer > 0f && IsAlive;
            if (!frozen && !slowed && !raged)
            {
                if (_freezeCoated)
                {
                    foreach (Renderer r in _freezeRenderers)
                    {
                        if (r != null) r.SetPropertyBlock(null);
                    }
                    _freezeCoated = false;
                }
                return;
            }

            if (_freezePropBlock == null) _freezePropBlock = new MaterialPropertyBlock();
            Color tint = frozen ? IceTint : slowed ? SlowTint : _rageTint;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 10f);
            float amount = frozen ? 0.62f : slowed ? 0.32f : 0.55f + 0.2f * pulse;
            for (int i = 0; i < _freezeRenderers.Count; i++)
            {
                Renderer r = _freezeRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_freezePropBlock);
                Color coated = Color.Lerp(_freezeOriginalColors[i], tint, amount);
                if (!frozen && !slowed)
                {
                    coated.r = Mathf.Clamp01(coated.r * 1.25f);
                    coated.g = Mathf.Clamp01(coated.g * 1.25f);
                    coated.b = Mathf.Clamp01(coated.b * 1.25f);
                }
                _freezePropBlock.SetColor("_Color", coated);
                r.SetPropertyBlock(_freezePropBlock);
            }
            _freezeCoated = true;
        }

        public Vector3 GetClosestPoint(Vector3 fromPosition)
        {
            if (_collider != null)
            {
                Vector3 closest = _collider.ClosestPoint(fromPosition);
                closest.y = fromPosition.y;
                return closest;
            }
            return transform.position;
        }

        /// <summary>
        /// Where spells cast by this team leave the King Tower.
        /// </summary>
        public Vector3 SpellLaunchPoint
        {
            get
            {
                if (firePoint != null) return firePoint.position;
                return transform.position + Vector3.up * (isKingTower ? 3.2f : 1.5f);
            }
        }

        public static TowerController FindKingTower(TeamSide forTeam)
        {
            for (int i = 0; i < ActiveTowers.Count; i++)
            {
                TowerController tower = ActiveTowers[i];
                if (tower != null && tower.IsAlive && tower.IsKingTower && tower.Team == forTeam)
                {
                    return tower;
                }
            }

            return null;
        }

        private void HandleHealthChanged(float current, float max)
        {
            if (isKingTower && !_isWeaponActive && current < max && current > 0f)
            {
                ActivateKingCannon();
            }
        }

        public void ActivateKingCannon()
        {
            if (_isWeaponActive) return;
            _isWeaponActive = true;
            _attackCooldownDuration = Mathf.Max(0.15f, hitSpeed);
            _attackTimer = 0.15f;
            if (_health != null) _health.SetHealthBarVisible(true);

            if (kingCannonVisual != null)
            {
                kingCannonVisual.SetActive(true);
            }
        }

        /// <summary>
        /// Towers lock onto the first enemy they see and keep shooting it while it is in
        /// range. If the locked target leaves range (still alive), the tower re-acquires
        /// whoever is in range now instead of waiting in silence for the old target.
        /// </summary>
        private UnitController AcquireTarget()
        {
            if (_lockedTarget != null && _lockedTarget.IsAlive && SimpleProjectile.CanHitUnit(targetType, _lockedTarget)
                && IsInAttackRange(_lockedTarget))
            {
                return _lockedTarget;
            }

            _lockedTarget = FindClosestEnemyInRange();
            return _lockedTarget;
        }

        private bool IsInAttackRange(UnitController unit)
        {
            Vector3 edgePoint = GetClosestPoint(unit.transform.position);
            float dx = unit.transform.position.x - edgePoint.x;
            float dz = unit.transform.position.z - edgePoint.z;
            return dx * dx + dz * dz <= attackRange * attackRange;
        }

        private UnitController FindClosestEnemyInRange()
        {
            UnitController best = null;
            float bestSqrDist = float.MaxValue;
            float maxSqrDist = attackRange * attackRange;

            for (int i = 0; i < UnitController.ActiveUnits.Count; i++)
            {
                UnitController unit = UnitController.ActiveUnits[i];
                if (unit == null || !unit.IsAlive || unit.Team == team) continue;
                if (!SimpleProjectile.CanHitUnit(targetType, unit)) continue;

                Vector3 edgePoint = GetClosestPoint(unit.transform.position);
                float dx = unit.transform.position.x - edgePoint.x;
                float dz = unit.transform.position.z - edgePoint.z;
                float sqrDist = dx * dx + dz * dz;

                if (sqrDist <= maxSqrDist && sqrDist < bestSqrDist)
                {
                    bestSqrDist = sqrDist;
                    best = unit;
                }
            }

            return best;
        }

        private void AimAt(Vector3 targetWorldPos)
        {
            Transform aimRoot = (isKingTower && kingCannonVisual != null) ? kingCannonVisual.transform : turretHead;
            if (aimRoot == null) return;

            Vector3 dir = targetWorldPos - aimRoot.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.001f)
            {
                aimRoot.rotation = Quaternion.LookRotation(dir.normalized);
            }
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

        private static Transform CreateTowerStringSegment(Transform bow)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "StringBendSegment";
            Collider col = go.GetComponent<Collider>();
            if (col != null) DestroyImmediate(col);
            go.transform.SetParent(bow, false);
            Renderer rend = go.GetComponent<Renderer>();
            if (rend != null)
            {
                var mat = new Material(Shader.Find("Standard"));
                mat.color = new Color(0.90f, 0.88f, 0.77f);
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            go.SetActive(false);
            return go.transform;
        }

        private static void SetLocalStringSegment(Transform seg, Vector3 a, Vector3 b)
        {
            seg.localPosition = (a + b) * 0.5f;
            Vector3 dir = b - a;
            float len = Mathf.Max(0.001f, dir.magnitude);
            seg.localRotation = Quaternion.FromToRotation(Vector3.up, dir / len);
            seg.localScale = new Vector3(0.03f, len, 0.03f);
        }

        private void AnimateArcherTower()
        {
            if (isKingTower || _princessFigure == null || !IsAlive || IsFrozen) return;

            float bob = Mathf.Sin(Time.time * 2.4f) * 0.035f;
            float recoil = 0f;
            if (_archerRecoilTimer > 0f)
            {
                _archerRecoilTimer -= Time.deltaTime;
                recoil = Mathf.Clamp01(_archerRecoilTimer / 0.18f) * 0.06f;
            }

            // Shot cycle straight from the effective cooldown: right after firing the arrow
            // is gone while she recovers; in the last stretch of the cooldown the arrow
            // returns (nocked) and she draws the bow fully, releasing exactly when the
            // next shot is ready. No smoothing lag - timing follows the Rage/Slow-scaled
            // attack cooldown, not the raw hitSpeed.
            float cycle = 1f - Mathf.Clamp01(_attackTimer / Mathf.Max(0.01f, _attackCooldownDuration));
            const float drawStart = 0.6f;
            bool hasTarget = _archerHasTarget && !IsFrozen;
            float drawT = Mathf.Clamp01((cycle - drawStart) / (1f - drawStart));
            _archerDraw = hasTarget ? drawT * drawT * (3f - 2f * drawT) : 0f;
            float d = _archerDraw;

            // FBX Tower_Princess: bend via the "Draw" blendshape (same cycle weights
            // as the troop) and hide the whole WeaponR arrow group after firing.
            if (_towerDrawRenderers.Count > 0)
            {
                float w = !hasTarget ? 0.85f : cycle < drawStart ? 0f : Mathf.Lerp(0.85f, 1f, d);
                FbxModels.SetDrawWeight(_towerDrawRenderers, w);
                if (_princessWeaponR != null)
                {
                    _princessWeaponR.gameObject.SetActive(!hasTarget || cycle >= drawStart);
                }
            }

            if (_princessBow != null)
            {
                _princessBow.localPosition = _bowBasePos + new Vector3(0f, 0f, d * 0.16f);
            }
            bool arrowVisible = !hasTarget || cycle >= drawStart;
            if (_princessArrow != null)
            {
                _princessArrow.gameObject.SetActive(arrowVisible);
                _princessArrow.localPosition = _arrowBasePos + new Vector3(0f, 0f, -d * 0.28f);
            }
            if (_princessArrowTip != null)
            {
                // Tip moves and hides together with the shaft (it used to stay floating).
                _princessArrowTip.gameObject.SetActive(arrowVisible);
                _princessArrowTip.localPosition = _arrowTipBasePos + new Vector3(0f, 0f, -d * 0.28f);
            }

            // String bend: while drawing, the straight string is replaced by two
            // segments from the limb tips to the nocked arrow tail (a real V), instead
            // of the whole string sliding back detached from the bow.
            if (_princessBowString != null && _stringSegTop != null && _stringSegBot != null &&
                _bowTipU != null && _bowTipD != null && _princessArrow != null)
            {
                bool bent = hasTarget && d > 0.02f;
                _princessBowString.gameObject.SetActive(!bent);
                _stringSegTop.gameObject.SetActive(bent);
                _stringSegBot.gameObject.SetActive(bent);
                if (bent)
                {
                    Vector3 nock = new Vector3(0f, 0f, _princessArrow.localPosition.z - 0.25f);
                    SetLocalStringSegment(_stringSegTop, _bowTipU.localPosition, nock);
                    SetLocalStringSegment(_stringSegBot, _bowTipD.localPosition, nock);
                }
            }

            _princessFigure.localPosition = new Vector3(0f, _princessBaseY + bob, -recoil);
            _princessFigure.localRotation = Quaternion.Euler(d * 6f, Mathf.Sin(Time.time * 0.9f) * 4f, 0f);
        }

        private void FireAt(HealthComponent targetHealth)
        {
            // Princess towers shoot from the held arrow's tip; King from its FirePoint.
            Vector3 origin = !isKingTower && _princessShotOrigin != null
                ? _princessShotOrigin.position
                : (firePoint != null
                    ? firePoint.position
                    : transform.position + Vector3.up * 1.4f);

            ProjectileVisualType projType = isKingTower
                ? ProjectileVisualType.Cannonball
                : ProjectileVisualType.Arrow;

            if (!isKingTower) _archerRecoilTimer = 0.18f;

            // King cannonballs run smaller than the building Cannon's (sized to its barrel).
            SimpleProjectile.Spawn(origin, targetHealth, attackDamage, projectileSpeed, projType, team, 0f, targetType,
                isKingTower ? 0.85f : 1f);
        }

        private void HandleTowerDestroyed(HealthComponent _)
        {
            ActiveTowers.Remove(this);

            if (!isKingTower)
            {
                // Wake up allied King Tower when a Princess Tower falls
                for (int i = 0; i < ActiveTowers.Count; i++)
                {
                    TowerController t = ActiveTowers[i];
                    if (t != null && t.IsAlive && t.Team == team && t.IsKingTower)
                    {
                        t.ActivateKingCannon();
                    }
                }

                // Unlock attacker's pocket deployment zone on this lane
                if (_arenaGrid == null) _arenaGrid = FindAnyObjectByType<ArenaGrid>();
                if (_arenaGrid != null)
                {
                    // The destroyed tower's own spot becomes plain deployable grass.
                    _arenaGrid.FreeTowerFootprint(team, laneSide);
                    TeamSide attacker = team == TeamSide.Player ? TeamSide.Enemy : TeamSide.Player;
                    _arenaGrid.SetPocketUnlocked(attacker, laneSide, true);
                }
            }

            if (_matchManager == null) _matchManager = FindAnyObjectByType<MatchManager>();
            if (_matchManager != null)
            {
                _matchManager.RegisterTowerDeath(this);
            }

            // SetActive(false) disables the carving obstacle with the tower, so the
            // freed spot is walkable field again (single baked NavMesh, no rebake).
            gameObject.SetActive(false);
        }
    }
}
