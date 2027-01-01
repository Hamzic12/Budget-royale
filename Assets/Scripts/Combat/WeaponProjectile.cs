using System.Collections.Generic;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Multiplayer;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Combat
{
    /// <summary>
    /// Visual-only projectiles for Spear Goblin (thrown spear), Musketeer (fast lead bullet
    /// with a short muzzle flash) and Balloon (bomb dropped from the basket onto its target).
    /// Damage is applied on arrival, mirroring the previous instant/simple-projectile timing
    /// closely enough for gameplay while looking like a real thrown/fired/dropped object.
    /// Models are plain Unity primitives with simple materials.
    /// </summary>
    public class WeaponProjectile : MonoBehaviour
    {
        private enum Kind
        {
            Spear,
            Bullet,
            BombDrop
        }

        private Kind _kind;
        private UnitStats _stats;
        private HealthComponent _target;
        private Vector3 _start;
        private Vector3 _end;
        private Vector3 _groundEnd;
        private float _timer;
        private float _duration;
        private bool _done;
        private bool _presentationOnly;
        private int _spawnEpoch;

        private void Awake()
        {
            _spawnEpoch = MatchManager.CombatEffectEpoch;
        }

        private bool IsStale()
        {
            if (_spawnEpoch != MatchManager.CombatEffectEpoch) return true;
            return MatchManager.Active != null && !MatchManager.Active.IsMatchActive;
        }

        private static readonly Dictionary<Color, Material> MatCache = new Dictionary<Color, Material>();

        public static WeaponProjectile SpawnSpear(UnitStats stats, Vector3 origin, Vector3 targetPoint, HealthComponent target, TeamSide team)
        {
            WeaponProjectile proj = Create(Kind.Spear, "WeaponProjectile_Spear", origin, targetPoint, target);
            BuildSpearModel(proj.transform, team);
            float dist = Vector3.Distance(origin, targetPoint);
            proj._duration = Mathf.Clamp(dist / 16f, 0.3f, 0.9f);
            proj._stats = stats;
            proj._team = team;
            proj._target = target;
            if (stats != null && NetworkMatchController.Instance != null && NetworkMatchController.IsHost)
            {
                NetworkMatchController.Instance.BroadcastWeaponProjectile((byte)Kind.Spear, stats, origin, targetPoint, team);
            }
            return proj;
        }

        public static WeaponProjectile SpawnBullet(UnitStats stats, Vector3 origin, Vector3 targetPoint, HealthComponent target, TeamSide team)
        {
            WeaponProjectile proj = Create(Kind.Bullet, "WeaponProjectile_Bullet", origin, targetPoint, target);
            BuildBulletModel(proj.transform);
            float dist = Vector3.Distance(origin, targetPoint);
            proj._duration = Mathf.Clamp(dist / 30f, 0.08f, 0.4f);
            proj._stats = stats;
            proj._team = team;
            proj._target = target;

            Vector3 dir = targetPoint - origin;
            if (dir.sqrMagnitude > 0.001f)
            {
                // Small flash right on the muzzle tip, no wider than the barrel itself.
                MuzzleFlash.Spawn(origin, dir.normalized, 0.55f);
            }
            if (stats != null && NetworkMatchController.Instance != null && NetworkMatchController.IsHost)
            {
                NetworkMatchController.Instance.BroadcastWeaponProjectile((byte)Kind.Bullet, stats, origin, targetPoint, team);
            }
            return proj;
        }

        public static WeaponProjectile SpawnBombDrop(UnitStats stats, Vector3 origin, Vector3 targetPoint, HealthComponent target, TeamSide team)
        {
            WeaponProjectile proj = Create(Kind.BombDrop, "WeaponProjectile_BombDrop", origin, targetPoint, target);
            BuildBombModel(proj.transform);
            proj._duration = 0.45f;
            proj._stats = stats;
            proj._team = team;
            proj._target = target;
            if (stats != null && NetworkMatchController.Instance != null && NetworkMatchController.IsHost)
            {
                NetworkMatchController.Instance.BroadcastWeaponProjectile((byte)Kind.BombDrop, stats, origin, targetPoint, team);
            }
            return proj;
        }

        /// <summary>Client-side visual replay of a host weapon projectile (no damage).</summary>
        public static WeaponProjectile CreatePresentation(byte kindByte, UnitStats stats, Vector3 origin, Vector3 targetPoint, TeamSide team)
        {
            if (stats == null) return null;

            Kind kind = kindByte == (byte)Kind.Spear ? Kind.Spear
                : kindByte == (byte)Kind.Bullet ? Kind.Bullet
                : Kind.BombDrop;
            string objectName = kind == Kind.Spear
                ? "WeaponProjectile_Spear"
                : kind == Kind.Bullet ? "WeaponProjectile_Bullet" : "WeaponProjectile_BombDrop";

            WeaponProjectile proj = Create(kind, objectName, origin, targetPoint, null);
            proj._stats = stats;
            proj._team = team;
            proj._target = null;
            proj._presentationOnly = true;

            float dist = Vector3.Distance(origin, targetPoint);
            if (kind == Kind.Spear)
            {
                BuildSpearModel(proj.transform, team);
                proj._duration = Mathf.Clamp(dist / 16f, 0.3f, 0.9f);
            }
            else if (kind == Kind.Bullet)
            {
                BuildBulletModel(proj.transform);
                proj._duration = Mathf.Clamp(dist / 30f, 0.08f, 0.4f);
                Vector3 dir = targetPoint - origin;
                if (dir.sqrMagnitude > 0.001f) MuzzleFlash.Spawn(origin, dir.normalized, 0.55f);
            }
            else
            {
                BuildBombModel(proj.transform);
                proj._duration = 0.45f;
            }
            return proj;
        }

        private TeamSide _team;

        private static WeaponProjectile Create(Kind kind, string objectName, Vector3 origin, Vector3 targetPoint, HealthComponent target)
        {
            GameObject go = new GameObject(objectName);
            go.transform.position = origin;

            Vector3 end = kind == Kind.BombDrop
                ? new Vector3(targetPoint.x, 0.25f, targetPoint.z)
                : targetPoint;

            Vector3 travel = end - origin;
            if (travel.sqrMagnitude > 0.001f)
            {
                go.transform.rotation = Quaternion.LookRotation(travel.normalized);
            }

            WeaponProjectile proj = go.AddComponent<WeaponProjectile>();
            proj._kind = kind;
            proj._start = origin;
            proj._end = end;
            proj._groundEnd = new Vector3(targetPoint.x, 0.04f, targetPoint.z);
            return proj;
        }

        private void Update()
        {
            if (_done) return;

            if (IsStale())
            {
                _done = true;
                Destroy(gameObject);
                return;
            }

            _timer += Time.deltaTime;
            float t = Mathf.Clamp01(_duration > 0f ? _timer / _duration : 1f);

            if (_kind == Kind.BombDrop)
            {
                Vector3 pos = Vector3.Lerp(_start, _end, t);
                pos.y = Mathf.Lerp(_start.y, _end.y, t * t);
                transform.position = pos;
                transform.Rotate(Vector3.right, 200f * Time.deltaTime, Space.Self);
            }
            else
            {
                transform.position = Vector3.Lerp(_start, _end, t);
            }

            if (t >= 1f) Arrive();
        }

        private void Arrive()
        {
            _done = true;

            if (_kind == Kind.BombDrop)
            {
                SpellEffect.SpawnFlashRing(_groundEnd, 0.8f, new Color(1f, 0.55f, 0.18f, 0.85f), 0.25f);
            }

            if (_presentationOnly)
            {
                Destroy(gameObject);
                return;
            }

            // These shots fly to a fixed impact point (not homing): damage the original
            // target only if it is actually still there; otherwise whoever stands at the
            // impact point takes it. A dodged target is not hit from across the arena.
            Vector3 impact = _kind == Kind.BombDrop ? _groundEnd : _end;
            if (_target != null && _target.IsAlive && FlatDistance(impact, _target.transform.position) <= 0.85f)
            {
                _target.TakeDamage(_stats.damage);
            }
            else
            {
                ApplyClosestHit(impact, 0.85f);
            }

            Destroy(gameObject);
        }

        private void ApplyClosestHit(Vector3 point, float hitRadius)
        {
            float bestDist = hitRadius;
            HealthComponent bestTarget = null;

            for (int i = 0; i < UnitController.ActiveUnits.Count; i++)
            {
                UnitController u = UnitController.ActiveUnits[i];
                if (u == null || !u.IsAlive || u.Team == _team) continue;
                if (!SimpleProjectile.CanHitUnit(_stats.targetType, u)) continue;

                float d = FlatDistance(point, u.transform.position);
                if (d <= bestDist)
                {
                    bestDist = d;
                    bestTarget = u.Health;
                }
            }

            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                TowerController tower = TowerController.ActiveTowers[i];
                if (tower == null || !tower.IsAlive || tower.Team == _team) continue;

                float d = FlatDistance(point, tower.GetClosestPoint(point));
                if (d <= bestDist)
                {
                    bestDist = d;
                    bestTarget = tower.Health;
                }
            }

            if (bestTarget != null) bestTarget.TakeDamage(_stats.damage);
        }

        // ---------------------------------------------------------------- Models (primitives only)

        private static void BuildSpearModel(Transform root, TeamSide team)
        {
            if (FbxModels.Instantiate("Spear", root, team) != null) return;

            Color teamColor = team == TeamSide.Player
                ? new Color(0.18f, 0.48f, 0.96f)
                : new Color(0.90f, 0.22f, 0.22f);

            Part(PrimitiveType.Cylinder, "SpearShaft", root, Vector3.zero, new Vector3(0.05f, 0.55f, 0.05f),
                new Color(0.45f, 0.30f, 0.15f), Quaternion.Euler(90f, 0f, 0f));
            Part(PrimitiveType.Sphere, "SpearTip", root, new Vector3(0f, 0f, 0.62f),
                new Vector3(0.10f, 0.10f, 0.24f), new Color(0.85f, 0.87f, 0.90f));
            Part(PrimitiveType.Cube, "SpearFletch", root, new Vector3(0f, 0f, -0.50f),
                new Vector3(0.18f, 0.02f, 0.22f), teamColor);
        }

        private static void BuildBulletModel(Transform root)
        {
            Part(PrimitiveType.Sphere, "BulletLead", root, Vector3.zero,
                new Vector3(0.13f, 0.13f, 0.30f), new Color(0.15f, 0.15f, 0.17f));
            Part(PrimitiveType.Sphere, "BulletTracer", root, new Vector3(0f, 0f, -0.20f),
                new Vector3(0.08f, 0.08f, 0.22f), new Color(1f, 0.70f, 0.25f));
        }

        private static void BuildBombModel(Transform root)
        {
            GameObject bomb = FbxModels.Instantiate("Bomb", root, TeamSide.Player);
            if (bomb != null)
            {
                bomb.transform.localScale *= 1.1f;
                return;
            }

            Part(PrimitiveType.Sphere, "BombBody", root, Vector3.zero,
                new Vector3(0.36f, 0.34f, 0.36f), new Color(0.10f, 0.10f, 0.12f));
            Part(PrimitiveType.Cylinder, "BombCap", root, new Vector3(0f, 0.18f, 0f),
                new Vector3(0.14f, 0.05f, 0.14f), new Color(0.35f, 0.36f, 0.40f));
            Part(PrimitiveType.Cylinder, "BombFuse", root, new Vector3(0.06f, 0.26f, 0f),
                new Vector3(0.035f, 0.07f, 0.035f), new Color(0.55f, 0.40f, 0.20f), Quaternion.Euler(0f, 0f, -35f));
        }

        private static GameObject Part(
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
                renderer.sharedMaterial = GetMaterial(color);
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            return go;
        }

        private static Material GetMaterial(Color color)
        {
            if (MatCache.TryGetValue(color, out Material cached) && cached != null) return cached;

            Material material = new Material(Shader.Find("Standard"));
            material.color = color;
            material.SetFloat("_Glossiness", 0.2f);
            MatCache[color] = material;
            return material;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }

    /// <summary>
    /// Short-lived flash blob at the weapon's mouth (musket muzzle, casting hand, staff
    /// skull, cannon...). Spawned exactly at the shooter's weapon position so it clearly
    /// comes out of the weapon/hand, never from the middle of the character.
    /// </summary>
    public class MuzzleFlash : MonoBehaviour
    {
        private float _timer;

        public static MuzzleFlash Spawn(Vector3 origin, Vector3 dir, float scale = 1f, Color? flashColor = null)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "MuzzleFlash";
            Destroy(go.GetComponent<Collider>());
            go.transform.position = origin + dir * 0.04f;
            go.transform.rotation = Quaternion.LookRotation(dir);
            go.transform.localScale = new Vector3(0.22f, 0.22f, 0.38f) * scale;

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
                renderer.sharedMaterial.color = flashColor ?? new Color(1f, 0.80f, 0.30f);
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            return go.AddComponent<MuzzleFlash>();
        }

        private void Update()
        {
            _timer += Time.deltaTime;
            if (_timer >= 0.07f) Destroy(gameObject);
        }
    }
}
