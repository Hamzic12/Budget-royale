using System.Collections.Generic;
using ClashRoyale.Grid;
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
        private const float LogSpeedTilesPerSecond = 2.5f;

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
        private readonly HashSet<HealthComponent> _hitOnce = new HashSet<HealthComponent>();

        public static void Cast(UnitStats spellStats, Vector3 targetWorldPos, TeamSide casterTeam, UnitController unitPrefab)
        {
            if (spellStats == null) return;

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

        private static void SpawnImpactSpell(UnitStats stats, Vector3 targetPos, TeamSide team)
        {
            bool isRocket = stats.elixirCost >= 6;
            Vector3 startPos = GetSpellLaunchPoint(team, targetPos);

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = $"Spell_{stats.unitName}";
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.position = startPos;
            go.transform.localScale = Vector3.one * (isRocket ? 0.7f : 0.55f);

            ApplyColor(go.GetComponent<Renderer>(), stats.cardTint);

            SpellEffect fx = go.AddComponent<SpellEffect>();
            fx._mode = Mode.Impact;
            fx._stats = stats;
            fx._team = team;
            fx._startPos = startPos;
            fx._targetPos = targetPos + Vector3.up * 0.2f;
            float distance = Vector3.Distance(startPos, fx._targetPos);
            fx._duration = Mathf.Clamp(distance / 25f, 0.35f, 1.1f);
            fx._timer = 0f;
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

        private static void SpawnBarrelFlight(UnitStats stats, Vector3 targetPos, TeamSide team, UnitController prefab)
        {
            Vector3 startPos = GetSpellLaunchPoint(team, targetPos);

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = $"Spell_{stats.unitName}";
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.position = startPos;
            go.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
            go.transform.localScale = new Vector3(0.42f, 0.32f, 0.42f);

            ApplyColor(go.GetComponent<Renderer>(), new Color(0.55f, 0.33f, 0.15f));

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
        }

        private static void SpawnRageFlight(UnitStats stats, Vector3 targetPos, TeamSide team)
        {
            Vector3 startPos = GetSpellLaunchPoint(team, targetPos);

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = $"Spell_{stats.unitName}";
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.position = startPos;
            go.transform.localScale = Vector3.one * 0.5f;

            ApplyColor(go.GetComponent<Renderer>(), new Color(0.82f, 0.20f, 0.95f));

            SpellEffect fx = go.AddComponent<SpellEffect>();
            fx._mode = Mode.RageFlight;
            fx._stats = stats;
            fx._team = team;
            fx._startPos = startPos;
            fx._targetPos = targetPos + Vector3.up * 0.2f;
            float distance = Vector3.Distance(startPos, fx._targetPos);
            fx._duration = Mathf.Clamp(distance / 20f, 0.4f, 1.1f);
            fx._timer = 0f;
        }

        private static void SpawnLog(UnitStats stats, Vector3 startPos, TeamSide team)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Spell_TheLog";
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.position = startPos + Vector3.up * 0.35f;
            go.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
            go.transform.localScale = new Vector3(0.55f, 1.75f, 0.55f);

            ApplyColor(go.GetComponent<Renderer>(), new Color(0.52f, 0.30f, 0.12f));

            SpellEffect fx = go.AddComponent<SpellEffect>();
            fx._mode = Mode.RollingLog;
            fx._stats = stats;
            fx._team = team;
            fx._startPos = go.transform.position;
            fx._duration = Mathf.Max(0.1f, stats.lineLength / LogSpeedTilesPerSecond);
            fx._traveled = 0f;
        }

        private static void SpawnRage(UnitStats stats, Vector3 center, TeamSide team)
        {
            // Initial spell damage
            SimpleProjectile.ApplySplashDamage(center, stats.spellRadius, stats.damage, team, stats.targetType, SimpleProjectile.SpellTowerDamageMultiplier);

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Spell_RageZone";
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.position = new Vector3(center.x, 0.08f, center.z);
            go.transform.localScale = new Vector3(stats.spellRadius * 2f, 0.02f, stats.spellRadius * 2f);

            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                Material mat = new Material(Shader.Find("Standard"));
                mat.SetFloat("_Mode", 3f);
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.EnableKeyword("_ALPHABLEND_ON");
                mat.renderQueue = 3000;
                mat.color = new Color(0.82f, 0.20f, 0.95f, 0.38f);
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            SpellEffect fx = go.AddComponent<SpellEffect>();
            fx._mode = Mode.RageZone;
            fx._stats = stats;
            fx._team = team;
            fx._timer = stats.rageDuration;
        }

        private void Update()
        {
            if (_mode == Mode.Impact)
            {
                _timer += Time.deltaTime;
                float t = Mathf.Clamp01(_timer / _duration);
                transform.position = Vector3.Lerp(_startPos, _targetPos, t);

                if (t >= 1f)
                {
                    SimpleProjectile.ApplySplashDamage(_targetPos, _stats.spellRadius, _stats.damage, _team, _stats.targetType, SimpleProjectile.SpellTowerDamageMultiplier);
                    SpawnFlashRing(_targetPos, _stats.spellRadius, _stats.cardTint, 0.35f);
                    Destroy(gameObject);
                }
            }
            else if (_mode == Mode.RollingLog)
            {
                float dirZ = _team == TeamSide.Player ? 1f : -1f;
                float speed = _stats.lineLength / _duration;
                float step = speed * Time.deltaTime;
                transform.position += new Vector3(0f, 0f, dirZ * step);
                _traveled += step;

                ApplyLogSweep(dirZ);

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
                pos.y += Mathf.Sin(t * Mathf.PI) * 1.6f;
                transform.position = pos;

                if (t >= 1f)
                {
                    SpawnRage(_stats, new Vector3(_targetPos.x, 0.04f, _targetPos.z), _team);
                    Destroy(gameObject);
                }
            }
            else if (_mode == Mode.RageZone)
            {
                _timer -= Time.deltaTime;
                ApplyRageToFriendlies();
                if (_timer <= 0f)
                {
                    Destroy(gameObject);
                }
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
                    u.ApplyRage(0.2f, _stats.rageSpeedMultiplier);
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

        private static void ApplyColor(Renderer r, Color c)
        {
            if (r == null) return;
            Material m = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
            m.color = c;
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}
