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
    /// Executes Spells (Fireball, Rocket, The Log, Rage, Goblin Barrel) with visual feedback.
    /// </summary>
    public class SpellEffect : MonoBehaviour
    {
        // The Log rolls at this speed (tiles per second).
        private const float LogSpeedTilesPerSecond = 3.33f;
        // Falling spell projectile speeds (tiles per second).
        private const float FireballSpeedTilesPerSecond = 13.5f;
        private const float RocketSpeedTilesPerSecond = 7f;

        private enum Mode { Impact, RollingLog, RageZone, BarrelFlight, RageFlight }

        private Mode _mode;
        private UnitStats _stats;
        private TeamSide _team;
        private Vector3 _startPos;
        private Vector3 _targetPos;
        private float _timer;
        private float _duration;
        private float _traveled;
        private UnitStats _spawnUnit;
        private int _spawnCount;
        private UnitController _spawnPrefab;
        private bool _fbxLog;
        private bool _presentationOnly;
        private int _spawnEpoch;
        private readonly HashSet<HealthComponent> _hitOnce = new HashSet<HealthComponent>();

        private void Awake()
        {
            _spawnEpoch = MatchManager.CombatEffectEpoch;
        }

        private bool IsStale()
        {
            if (_spawnEpoch != MatchManager.CombatEffectEpoch) return true;
            return MatchManager.Active != null && !MatchManager.Active.IsMatchActive;
        }

        public static void Cast(UnitStats spellStats, Vector3 targetWorldPos, TeamSide casterTeam, UnitController unitPrefab)
        {
            if (spellStats == null) return;

            if (NetworkMatchController.Instance != null && NetworkMatchController.IsHost)
            {
                NetworkMatchController.Instance.BroadcastSpellCast(spellStats, targetWorldPos, casterTeam);
            }

            // Goblin Barrel flies from the King Tower and breaks open where it lands.
            if (spellStats.secondarySpawnUnit != null && spellStats.secondarySpawnCount > 0 && unitPrefab != null)
            {
                SpawnBarrelFlight(spellStats, targetWorldPos, casterTeam, unitPrefab);
                return;
            }

            if (spellStats.isLineKnockbackSpell)
            {
                SpawnLog(spellStats, targetWorldPos, casterTeam);
                return;
            }

            if (spellStats.isRageSpell)
            {
                SpawnRageFlight(spellStats, targetWorldPos, casterTeam);
                return;
            }

            // Fireball / Rocket falling impact spell
            SpawnImpactSpell(spellStats, targetWorldPos, casterTeam);
        }

        /// <summary>Client-side visual replay of a host spell cast: visuals only, no damage/statuses.</summary>
        public static void CastPresentation(UnitStats spellStats, Vector3 targetWorldPos, TeamSide casterTeam)
        {
            if (spellStats == null) return;

            if (spellStats.secondarySpawnUnit != null && spellStats.secondarySpawnCount > 0)
            {
                // Barrel goblins are replicated separately as host unit spawns.
                SpawnBarrelFlight(spellStats, targetWorldPos, casterTeam, null, true);
                return;
            }

            if (spellStats.isLineKnockbackSpell)
            {
                SpawnLog(spellStats, targetWorldPos, casterTeam, true);
                return;
            }

            if (spellStats.isRageSpell)
            {
                SpawnRageFlight(spellStats, targetWorldPos, casterTeam, true);
                return;
            }

            SpawnImpactSpell(spellStats, targetWorldPos, casterTeam, true);
        }

        private static void SpawnBarrelUnits(UnitStats unitStats, int count, Vector3 center, TeamSide team, UnitController prefab)
        {
            for (int i = 0; i < count; i++)
            {
                float angle = (i / (float)count) * Mathf.PI * 2f;
                Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.75f;
                Vector3 candidate = center + offset;
                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                {
                    candidate = hit.position;
                }
                UnitController u = Instantiate(prefab, candidate, Quaternion.Euler(0f, team == TeamSide.Player ? 0f : 180f, 0f));
                u.name = $"{team}_{unitStats.unitName}";
                u.Initialize(team, unitStats);
            }
        }

        private static void SpawnImpactSpell(UnitStats stats, Vector3 targetPos, TeamSide team, bool presentationOnly = false)
        {
            bool isRocket = stats.elixirCost >= 6;
            Vector3 startPos = GetSpellLaunchPoint(team, targetPos);
            Vector3 endPos = targetPos + Vector3.up * 0.2f;

            GameObject go = new GameObject($"Spell_{stats.unitName}");
            go.transform.position = startPos;
            Vector3 travel = endPos - startPos;
            if (travel.sqrMagnitude > 0.001f)
            {
                go.transform.rotation = Quaternion.LookRotation(travel.normalized);
            }

            if (isRocket) BuildRocketModel(go.transform, team);
            else BuildFireballModel(go.transform, team);

            SpellEffect fx = go.AddComponent<SpellEffect>();
            fx._mode = Mode.Impact;
            fx._stats = stats;
            fx._team = team;
            fx._startPos = startPos;
            fx._targetPos = endPos;
            float distance = Vector3.Distance(startPos, fx._targetPos);
            float speed = isRocket ? RocketSpeedTilesPerSecond : FireballSpeedTilesPerSecond;
            fx._duration = Mathf.Max(0.05f, distance / speed);
            fx._timer = 0f;
            fx._presentationOnly = presentationOnly;
        }

        private static void BuildFireballModel(Transform root, TeamSide team)
        {
            GameObject fbxFireball = FbxModels.Instantiate("Fireball", root, team);
            if (fbxFireball != null)
            {
                fbxFireball.transform.localScale *= 1.2f;
                return;
            }

            SpellPart(PrimitiveType.Sphere, "FlameOuter", root, Vector3.zero, new Vector3(0.95f, 0.95f, 1.35f), new Color(1f, 0.45f, 0.12f));
            SpellPart(PrimitiveType.Sphere, "FlameCore", root, new Vector3(0f, 0f, 0.28f), Vector3.one * 0.60f, new Color(1f, 0.82f, 0.25f));
            SpellPart(PrimitiveType.Sphere, "FlameTail", root, new Vector3(0f, 0f, -0.75f), new Vector3(0.62f, 0.62f, 1.50f), new Color(0.92f, 0.30f, 0.08f));
            SpellPart(PrimitiveType.Sphere, "FlameTip", root, new Vector3(0f, 0f, 0.62f), Vector3.one * 0.30f, new Color(1f, 0.95f, 0.65f));
        }

        private static void BuildRocketModel(Transform root, TeamSide team)
        {
            GameObject fbxRocket = FbxModels.Instantiate("Rocket", root, team);
            if (fbxRocket != null)
            {
                fbxRocket.transform.localScale *= 1.2f;
                return;
            }

            Color silver = new Color(0.82f, 0.84f, 0.88f);
            Color red = new Color(0.85f, 0.20f, 0.18f);

            SpellPart(PrimitiveType.Cylinder, "RocketBody", root, Vector3.zero, new Vector3(0.42f, 0.75f, 0.42f), silver, Quaternion.Euler(90f, 0f, 0f));
            SpellPart(PrimitiveType.Sphere, "RocketNose", root, new Vector3(0f, 0f, 0.95f), new Vector3(0.42f, 0.42f, 0.70f), red);
            SpellPart(PrimitiveType.Cylinder, "RocketBand", root, new Vector3(0f, 0f, 0.55f), new Vector3(0.48f, 0.10f, 0.48f), red, Quaternion.Euler(90f, 0f, 0f));

            float[] finAngles = { 0f, 120f, 240f };
            for (int i = 0; i < finAngles.Length; i++)
            {
                float rad = finAngles[i] * Mathf.Deg2Rad;
                Vector3 finPos = new Vector3(Mathf.Cos(rad) * 0.28f, Mathf.Sin(rad) * 0.28f, -0.78f);
                SpellPart(PrimitiveType.Cube, "RocketFin", root, finPos, new Vector3(0.08f, 0.50f, 0.45f), red, Quaternion.Euler(0f, 0f, finAngles[i]));
            }

            SpellPart(PrimitiveType.Sphere, "RocketFlame", root, new Vector3(0f, 0f, -1.15f), new Vector3(0.30f, 0.30f, 0.90f), new Color(1f, 0.50f, 0.12f));
            SpellPart(PrimitiveType.Sphere, "RocketFlameCore", root, new Vector3(0f, 0f, -1.45f), new Vector3(0.18f, 0.18f, 0.60f), new Color(1f, 0.85f, 0.30f));
        }

        private static Vector3 GetSpellLaunchPoint(TeamSide team, Vector3 targetPos)
        {
            TowerController king = TowerController.FindKingTower(team);
            if (king != null)
            {
                return king.SpellLaunchPoint;
            }

            // Fallback if the King Tower is already gone.
            return targetPos + new Vector3(0f, 12f, team == TeamSide.Player ? -6f : 6f);
        }

        private static void SpawnBarrelFlight(UnitStats stats, Vector3 targetPos, TeamSide team, UnitController prefab, bool presentationOnly = false)
        {
            Vector3 startPos = GetSpellLaunchPoint(team, targetPos);

            GameObject go = new GameObject($"Spell_{stats.unitName}");
            go.transform.position = startPos;
            go.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
            BuildBarrelModel(go.transform);

            SpellEffect fx = go.AddComponent<SpellEffect>();
            fx._mode = Mode.BarrelFlight;
            fx._stats = stats;
            fx._team = team;
            fx._startPos = startPos;
            fx._targetPos = targetPos + Vector3.up * 0.2f;
            float distance = Vector3.Distance(startPos, fx._targetPos);
            fx._duration = Mathf.Clamp(distance / 18f, 0.5f, 1.3f);
            fx._spawnUnit = stats.secondarySpawnUnit;
            fx._spawnCount = stats.secondarySpawnCount;
            fx._spawnPrefab = prefab;
            fx._timer = 0f;
            fx._presentationOnly = presentationOnly;
        }

        private static void SpawnRageFlight(UnitStats stats, Vector3 targetPos, TeamSide team, bool presentationOnly = false)
        {
            // The Rage flask drops straight down onto the target from above (not from the King Tower).
            Vector3 startPos = new Vector3(targetPos.x, targetPos.y + 6f, targetPos.z);

            GameObject go = new GameObject($"Spell_{stats.unitName}");
            go.transform.position = startPos;
            BuildRageFlaskModel(go.transform);

            SpellEffect fx = go.AddComponent<SpellEffect>();
            fx._mode = Mode.RageFlight;
            fx._stats = stats;
            fx._team = team;
            fx._startPos = startPos;
            fx._targetPos = targetPos + Vector3.up * 0.2f;
            float distance = Vector3.Distance(startPos, fx._targetPos);
            fx._duration = Mathf.Clamp(distance / 14f, 0.45f, 0.7f);
            fx._timer = 0f;
            fx._presentationOnly = presentationOnly;
        }

        private static void BuildBarrelModel(Transform root)
        {
            GameObject fbxBarrel = FbxModels.Instantiate("GoblinBarrel", root, TeamSide.Player);
            if (fbxBarrel != null)
            {
                fbxBarrel.transform.localScale *= 1.5f;
                return;
            }

            Color wood = new Color(0.55f, 0.33f, 0.15f);
            Color band = new Color(0.20f, 0.15f, 0.10f);

            SpellPart(PrimitiveType.Cylinder, "BarrelBody", root, Vector3.zero, new Vector3(0.85f, 0.55f, 0.85f), wood);
            SpellPart(PrimitiveType.Cylinder, "BarrelBandTop", root, new Vector3(0f, 0.32f, 0f), new Vector3(0.90f, 0.10f, 0.90f), band);
            SpellPart(PrimitiveType.Cylinder, "BarrelBandMid", root, Vector3.zero, new Vector3(0.88f, 0.08f, 0.88f), band);
            SpellPart(PrimitiveType.Cylinder, "BarrelBandBottom", root, new Vector3(0f, -0.32f, 0f), new Vector3(0.90f, 0.10f, 0.90f), band);
        }

        private static void BuildRageFlaskModel(Transform root)
        {
            GameObject fbxFlask = FbxModels.Instantiate("Rage", root, TeamSide.Player);
            if (fbxFlask != null)
            {
                fbxFlask.transform.localScale *= 1.92f;
                return;
            }

            Color liquid = new Color(0.95f, 0.30f, 0.75f);
            Color liquidLight = new Color(1f, 0.55f, 0.85f);
            Color glass = new Color(0.75f, 0.95f, 1f);

            SpellPart(PrimitiveType.Sphere, "FlaskLiquid", root, new Vector3(0f, -0.08f, 0f), new Vector3(0.62f, 0.55f, 0.62f), liquid);
            SpellPart(PrimitiveType.Sphere, "FlaskLiquidTop", root, new Vector3(0f, 0.16f, 0f), new Vector3(0.50f, 0.30f, 0.50f), liquidLight);
            SpellPart(PrimitiveType.Sphere, "FlaskHighlight", root, new Vector3(0.18f, 0.15f, 0.22f), Vector3.one * 0.18f, new Color(1f, 1f, 1f));
            SpellPart(PrimitiveType.Sphere, "FlaskBubble1", root, new Vector3(-0.15f, -0.18f, 0.24f), Vector3.one * 0.09f, new Color(1f, 0.85f, 0.98f));
            SpellPart(PrimitiveType.Sphere, "FlaskBubble2", root, new Vector3(0.10f, -0.30f, 0.22f), Vector3.one * 0.07f, new Color(1f, 0.85f, 0.98f));
            SpellPart(PrimitiveType.Cylinder, "FlaskNeck", root, new Vector3(0f, 0.42f, 0f), new Vector3(0.22f, 0.22f, 0.22f), glass);
            SpellPart(PrimitiveType.Cylinder, "FlaskLip", root, new Vector3(0f, 0.62f, 0f), new Vector3(0.30f, 0.08f, 0.30f), glass);
            SpellPart(PrimitiveType.Cylinder, "FlaskCork", root, new Vector3(0f, 0.75f, 0f), new Vector3(0.18f, 0.16f, 0.18f), new Color(0.80f, 0.60f, 0.35f));
        }

        private static void SpawnLog(UnitStats stats, Vector3 startPos, TeamSide team, bool presentationOnly = false)
        {
            GameObject go = new GameObject("Spell_TheLog");
            go.transform.position = startPos + Vector3.up * 0.13f;

            SpellEffect fx = go.AddComponent<SpellEffect>();

            GameObject fbxLog = FbxModels.Instantiate("TheLog", go.transform, team);
            if (fbxLog != null)
            {
                // Centre the mesh on the roll axis: zero the exporter's baked root
                // offset and lift the whole log by its radius, so rolling rotates
                // around the log's own centre instead of orbiting underground.
                // Stretch along its length to the sweep width (3.7 tiles = the AoE).
                fbxLog.transform.localPosition = Vector3.zero;
                Vector3 ls = fbxLog.transform.localScale;
                fbxLog.transform.localScale = new Vector3(ls.x * 2.32f, ls.y, ls.z);
                go.transform.position = startPos + Vector3.up * 0.45f;
                fx._fbxLog = true;
            }
            else
            {
                GameObject prim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                prim.name = "LogPrimitive";
                DestroyImmediate(prim.GetComponent<Collider>());
                prim.transform.SetParent(go.transform, false);
                prim.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                prim.transform.localScale = new Vector3(0.55f, 1.75f, 0.55f);
                prim.transform.localPosition = Vector3.up * 0.22f;
                ApplyColor(prim.GetComponent<Renderer>(), new Color(0.52f, 0.30f, 0.12f));
            }
            fx._mode = Mode.RollingLog;
            fx._stats = stats;
            fx._team = team;
            fx._startPos = go.transform.position;
            fx._duration = Mathf.Max(0.1f, stats.lineLength / LogSpeedTilesPerSecond);
            fx._traveled = 0f;
            fx._presentationOnly = presentationOnly;
        }

        private static void SpawnRage(UnitStats stats, Vector3 center, TeamSide team, bool presentationOnly = false)
        {
            // Level 11 Rage deals 179 area damage to enemies on landing (troops and,
            // with the standard spell multiplier, enemy towers). Friendly units are
            // only buffed inside the zone and never damaged.
            if (!presentationOnly)
            {
                SimpleProjectile.ApplySplashDamage(
                    new Vector3(center.x, 0f, center.z),
                    stats.spellRadius,
                    stats.damage,
                    team,
                    stats.targetType,
                    SimpleProjectile.SpellTowerDamageMultiplier);
            }
            SpawnFlashRing(center, stats.spellRadius, stats.cardTint, 0.3f);

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Spell_RageZone";
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.position = new Vector3(center.x, 0.08f, center.z);
            go.transform.localScale = new Vector3(stats.spellRadius * 2f, 0.02f, stats.spellRadius * 2f);

            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                // Transparent PreviewOverlay material: works in builds too (Standard's
                // runtime _ALPHABLEND_ON variant is stripped from players).
                Material mat = OverlayMaterial.Create(new Color(0.82f, 0.20f, 0.95f, 0.38f), 3000);
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            SpellEffect fx = go.AddComponent<SpellEffect>();
            fx._mode = Mode.RageZone;
            fx._stats = stats;
            fx._team = team;
            fx._timer = stats.rageDuration;
            fx._presentationOnly = presentationOnly;
        }

        private void Update()
        {
            if (IsStale())
            {
                Destroy(gameObject);
                return;
            }

            if (_mode == Mode.Impact)
            {
                _timer += Time.deltaTime;
                float t = Mathf.Clamp01(_timer / _duration);
                transform.position = Vector3.Lerp(_startPos, _targetPos, t);

                if (t >= 1f)
                {
                    if (!_presentationOnly)
                    {
                        SimpleProjectile.ApplySplashDamage(_targetPos, _stats.spellRadius, _stats.damage, _team, _stats.targetType, SimpleProjectile.SpellTowerDamageMultiplier);
                    }
                    SpawnFlashRing(_targetPos, _stats.spellRadius, _stats.cardTint, 0.35f);
                    if (!_presentationOnly) ApplyImpactPushback(_targetPos);
                    Destroy(gameObject);
                }
            }
            else if (_mode == Mode.RollingLog)
            {
                float dirZ = _team == TeamSide.Player ? 1f : -1f;
                float speed = _stats.lineLength / _duration;
                float step = speed * Time.deltaTime;
                transform.position += new Vector3(0f, 0f, dirZ * step);
                if (_fbxLog) transform.Rotate(Vector3.right, dirZ * (step / 0.45f) * Mathf.Rad2Deg, Space.Self);
                _traveled += step;

                if (!_presentationOnly) ApplyLogSweep(dirZ);

                if (_traveled >= _stats.lineLength)
                {
                    Destroy(gameObject);
                }
            }
            else if (_mode == Mode.BarrelFlight)
            {
                _timer += Time.deltaTime;
                float t = Mathf.Clamp01(_timer / _duration);
                Vector3 pos = Vector3.Lerp(_startPos, _targetPos, t);
                pos.y += Mathf.Sin(t * Mathf.PI) * 2.2f;
                transform.position = pos;
                transform.Rotate(Vector3.right, 540f * Time.deltaTime, Space.Self);

                if (t >= 1f)
                {
                    Vector3 ground = new Vector3(_targetPos.x, 0.04f, _targetPos.z);
                    if (_spawnUnit != null && _spawnPrefab != null)
                    {
                        SpawnBarrelUnits(_spawnUnit, _spawnCount, ground, _team, _spawnPrefab);
                    }
                    SpawnFlashRing(ground, ArenaGridCursor.BarrelPreviewRadius, new Color(0.25f, 0.85f, 0.35f, 0.7f), 0.35f);
                    Destroy(gameObject);
                }
            }
            else if (_mode == Mode.RageFlight)
            {
                _timer += Time.deltaTime;
                float t = Mathf.Clamp01(_timer / _duration);
                Vector3 pos = Vector3.Lerp(_startPos, _targetPos, t);
                pos.y = Mathf.Lerp(_startPos.y, _targetPos.y, t * t);
                transform.position = pos;
                transform.Rotate(Vector3.right, 160f * Time.deltaTime, Space.Self);

                if (t >= 1f)
                {
                    SpawnRage(_stats, new Vector3(_targetPos.x, 0.04f, _targetPos.z), _team, _presentationOnly);
                    Destroy(gameObject);
                }
            }
            else if (_mode == Mode.RageZone)
            {
                _timer -= Time.deltaTime;
                if (!_presentationOnly) ApplyRageToFriendlies();
                if (_timer <= 0f)
                {
                    Destroy(gameObject);
                }
            }
        }

        /// <summary>
        /// Fireball shoves victims 1 tile; Rocket (smaller knockback than its damage
        /// suggests) pushes 0.5 tiles. Every push staggers 0.2 s (in ApplyKnockback).
        /// </summary>
        private void ApplyImpactPushback(Vector3 center)
        {
            bool isRocket = _stats.unitName == "Rocket";
            float pushTiles = isRocket ? 0.5f : 1.0f;
            float staggerSeconds = 0.2f;
            Vector3 fallbackDir = _team == TeamSide.Player ? Vector3.forward : Vector3.back;

            for (int i = 0; i < UnitController.ActiveUnits.Count; i++)
            {
                UnitController u = UnitController.ActiveUnits[i];
                if (u == null || !u.IsAlive || u.Team == _team) continue;
                if (u.Stats != null && u.Stats.category == CardCategory.Building) continue;

                Vector3 toUnit = u.transform.position - center;
                toUnit.y = 0f;
                float dist = toUnit.magnitude;
                if (dist > _stats.spellRadius + u.CollisionRadius) continue;

                Vector3 dir = dist > 0.05f ? toUnit / dist : fallbackDir;
                u.ApplyKnockback(dir * pushTiles);
                u.ApplyStagger(staggerSeconds);
            }
        }

        private void ApplyLogSweep(float dirZ)
        {
            const float logHalfWidth = 1.85f;
            const float logHalfDepth = 0.7f;

            for (int i = 0; i < UnitController.ActiveUnits.Count; i++)
            {
                UnitController u = UnitController.ActiveUnits[i];
                if (u == null || !u.IsAlive || u.Team == _team) continue;
                if (u.Stats != null && u.Stats.isFlying) continue;
                if (_hitOnce.Contains(u.Health)) continue;

                Vector3 delta = u.transform.position - transform.position;
                if (Mathf.Abs(delta.x) <= logHalfWidth && Mathf.Abs(delta.z) <= logHalfDepth)
                {
                    _hitOnce.Add(u.Health);
                    u.Health.TakeDamage(_stats.damage);
                    u.ApplyKnockback(new Vector3(0f, 0f, dirZ * 1.1f));
                    u.ApplyStagger(0.2f);
                }
            }

            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                TowerController t = TowerController.ActiveTowers[i];
                if (t == null || !t.IsAlive || t.Team == _team) continue;
                if (_hitOnce.Contains(t.Health)) continue;

                Vector3 closest = t.GetClosestPoint(transform.position);
                Vector3 delta = closest - transform.position;
                if (Mathf.Abs(delta.x) <= logHalfWidth && Mathf.Abs(delta.z) <= logHalfDepth)
                {
                    _hitOnce.Add(t.Health);
                    t.Health.TakeDamage(_stats.damage * SimpleProjectile.SpellTowerDamageMultiplier);
                }
            }
        }

        private void ApplyRageToFriendlies()
        {
            float rSq = _stats.spellRadius * _stats.spellRadius;
            for (int i = 0; i < UnitController.ActiveUnits.Count; i++)
            {
                UnitController u = UnitController.ActiveUnits[i];
                if (u == null || !u.IsAlive || u.Team != _team) continue;

                float dx = u.transform.position.x - transform.position.x;
                float dz = u.transform.position.z - transform.position.z;
                if (dx * dx + dz * dz <= rSq)
                {
                    // Short refresh window: the boost ends almost immediately after leaving the zone.
                    u.ApplyRage(0.08f, _stats.rageSpeedMultiplier, _stats.cardTint);
                }
            }

            // Towers inside the zone are raged too (pink tint + faster shots).
            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                TowerController t = TowerController.ActiveTowers[i];
                if (t == null || !t.IsAlive || t.Team != _team) continue;
                Vector3 closest = t.GetClosestPoint(transform.position);
                float tdx = closest.x - transform.position.x;
                float tdz = closest.z - transform.position.z;
                if (tdx * tdx + tdz * tdz <= rSq)
                {
                    t.ApplyRage(0.08f, _stats.rageSpeedMultiplier, _stats.cardTint);
                }
            }
        }

        public static void SpawnFlashRing(Vector3 center, float radius, Color color, float duration)
        {
            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "ExplosionRing";
            DestroyImmediate(ring.GetComponent<Collider>());
            ring.transform.position = new Vector3(center.x, 0.1f, center.z);
            ring.transform.localScale = new Vector3(radius * 2f, 0.03f, radius * 2f);
            ApplyColor(ring.GetComponent<Renderer>(), color);
            Destroy(ring, duration);
        }

        private static readonly Dictionary<Color, Material> SpellMaterialCache = new Dictionary<Color, Material>();

        private static Material GetSpellMaterial(Color color)
        {
            if (SpellMaterialCache.TryGetValue(color, out Material cached) && cached != null) return cached;

            Material material = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
            material.color = color;
            SpellMaterialCache[color] = material;
            return material;
        }

        private static GameObject SpellPart(
            PrimitiveType type,
            string partName,
            Transform parent,
            Vector3 pos,
            Vector3 scale,
            Color color,
            Quaternion? rot = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = partName;

            Collider collider = go.GetComponent<Collider>();
            if (collider != null) Destroy(collider);

            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = GetSpellMaterial(color);
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            return go;
        }

        private static void ApplyColor(Renderer r, Color c)
        {
            if (r == null) return;
            r.sharedMaterial = GetSpellMaterial(c);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}
