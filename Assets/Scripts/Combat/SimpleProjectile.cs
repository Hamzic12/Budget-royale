using System.Collections.Generic;
using ClashRoyale.Combat;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Multiplayer;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Combat
{
    public enum ProjectileVisualType
    {
        Arrow,
        Cannonball,
        MagicBolt
    }

    /// <summary>
    /// Homing or directional projectile supporting single-target and splash damage with TargetType filtering.
    /// </summary>
    public class SimpleProjectile : MonoBehaviour
    {
        /// <summary>
        /// Clash Royale rule: spells deal 30% of their damage to crown towers (archer and king).
        /// </summary>
        public const float SpellTowerDamageMultiplier = 0.3f;

        private HealthComponent _target;
        private Vector3 _targetPoint;
        private bool _hasTargetObject;
        private float _damage;
        private float _speed;
        private float _splashRadius;
        private TeamSide _ownerTeam;
        private TargetType _targetType;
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

        private static Material _sharedArrowMat;
        private static Material _sharedCannonballMat;
        private static Material _sharedMagicMat;

        public static SimpleProjectile Spawn(
            Vector3 origin,
            HealthComponent target,
            float damage,
            float speed,
            ProjectileVisualType visualType,
            TeamSide team,
            float splashRadius = 0f,
            TargetType targetType = TargetType.AirAndGround,
            float visualScale = 1f)
        {
            GameObject go = CreateVisual(origin, visualType, team, visualScale);
            SimpleProjectile proj = go.AddComponent<SimpleProjectile>();
            proj._target = target;
            proj._hasTargetObject = target != null;
            proj._targetPoint = target != null ? target.transform.position + Vector3.up * 0.8f : origin + Vector3.forward;
            proj._damage = damage;
            proj._speed = speed;
            proj._splashRadius = splashRadius;
            proj._ownerTeam = team;
            proj._targetType = targetType;

            Vector3 travelDir = proj._targetPoint - origin;
            if (travelDir.sqrMagnitude > 0.001f && visualType == ProjectileVisualType.Cannonball)
            {
                // Only cannon-type weapons get a muzzle flash, sized to their barrel.
                MuzzleFlash.Spawn(origin, travelDir.normalized, 1.25f, new Color(1f, 0.62f, 0.22f));
            }
            if (NetworkMatchController.Instance != null && NetworkMatchController.IsHost)
            {
                NetworkMatchController.Instance.BroadcastSimpleProjectile(origin, proj._targetPoint, speed, visualType, team, visualScale);
            }
            return proj;
        }

        public static SimpleProjectile SpawnToPoint(
            Vector3 origin,
            Vector3 destination,
            float damage,
            float speed,
            ProjectileVisualType visualType,
            TeamSide team,
            float splashRadius = 0f,
            TargetType targetType = TargetType.AirAndGround)
        {
            GameObject go = CreateVisual(origin, visualType, team);
            SimpleProjectile proj = go.AddComponent<SimpleProjectile>();
            proj._target = null;
            proj._hasTargetObject = false;
            proj._targetPoint = destination;
            proj._damage = damage;
            proj._speed = speed;
            proj._splashRadius = splashRadius;
            proj._ownerTeam = team;
            proj._targetType = targetType;

            Vector3 travelDir = destination - origin;
            if (travelDir.sqrMagnitude > 0.001f && visualType == ProjectileVisualType.Cannonball)
            {
                MuzzleFlash.Spawn(origin, travelDir.normalized, 1.25f, new Color(1f, 0.62f, 0.22f));
            }
            if (NetworkMatchController.Instance != null && NetworkMatchController.IsHost)
            {
                NetworkMatchController.Instance.BroadcastSimpleProjectile(origin, destination, speed, visualType, team, 1f);
            }
            return proj;
        }

        /// <summary>Client-side visual replay of a host projectile (no damage).</summary>
        public static SimpleProjectile SpawnPresentation(
            Vector3 origin,
            Vector3 destination,
            float speed,
            ProjectileVisualType visualType,
            TeamSide team,
            float visualScale = 1f)
        {
            GameObject go = CreateVisual(origin, visualType, team, visualScale);
            SimpleProjectile proj = go.AddComponent<SimpleProjectile>();
            proj._target = null;
            proj._hasTargetObject = false;
            proj._targetPoint = destination;
            proj._speed = Mathf.Max(0.01f, speed);
            proj._ownerTeam = team;
            proj._presentationOnly = true;

            Vector3 travelDir = destination - origin;
            if (travelDir.sqrMagnitude > 0.001f && visualType == ProjectileVisualType.Cannonball)
            {
                MuzzleFlash.Spawn(origin, travelDir.normalized, 1.25f, new Color(1f, 0.62f, 0.22f));
            }
            return proj;
        }

        private static readonly Dictionary<Color, Material> ProjMatCache = new Dictionary<Color, Material>();

        private static Material GetProjMaterial(Color color)
        {
            if (ProjMatCache.TryGetValue(color, out Material cached) && cached != null) return cached;

            Material material = new Material(Shader.Find("Standard"));
            material.color = color;
            material.SetFloat("_Glossiness", 0.1f);
            ProjMatCache[color] = material;
            return material;
        }

        private static GameObject BuildArrowVisual(Vector3 origin, TeamSide team)
        {
            GameObject go = new GameObject("Projectile_Arrow");
            go.transform.position = origin;

            if (FbxModels.Instantiate("NormalArrow", go.transform, team) != null) return go;

            Color teamColor = team == TeamSide.Player
                ? new Color(0.18f, 0.48f, 0.96f)
                : new Color(0.90f, 0.22f, 0.22f);

            ArrowPart(PrimitiveType.Cylinder, "ArrowShaft", go.transform, Vector3.zero,
                new Vector3(0.03f, 0.25f, 0.03f), new Color(0.45f, 0.30f, 0.15f), Quaternion.Euler(90f, 0f, 0f));
            ArrowPart(PrimitiveType.Sphere, "ArrowTip", go.transform, new Vector3(0f, 0f, 0.30f),
                new Vector3(0.07f, 0.07f, 0.18f), new Color(0.85f, 0.87f, 0.90f));
            ArrowPart(PrimitiveType.Cube, "ArrowFletchH", go.transform, new Vector3(0f, 0f, -0.22f),
                new Vector3(0.015f, 0.13f, 0.16f), teamColor);
            ArrowPart(PrimitiveType.Cube, "ArrowFletchV", go.transform, new Vector3(0f, 0f, -0.22f),
                new Vector3(0.13f, 0.015f, 0.16f), teamColor);

            return go;
        }

        private static GameObject ArrowPart(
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
                renderer.sharedMaterial = GetProjMaterial(color);
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            return go;
        }

        private static GameObject CreateVisual(Vector3 origin, ProjectileVisualType visualType, TeamSide team, float visualScale = 1f)
        {
            if (visualType == ProjectileVisualType.Arrow) return BuildArrowVisual(origin, team);

            if (visualType == ProjectileVisualType.Cannonball)
            {
                GameObject fbxBall = new GameObject("Projectile_Cannonball");
                fbxBall.transform.position = origin;
                GameObject ballInst = FbxModels.Instantiate("Cannonball", fbxBall.transform, team);
                if (ballInst != null)
                {
                    ballInst.transform.localScale *= visualScale;
                    return fbxBall;
                }
                Destroy(fbxBall);
            }

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = $"Projectile_{visualType}";
            DestroyImmediate(go.GetComponent<Collider>());

            go.transform.position = origin;
            go.transform.localScale = visualType == ProjectileVisualType.Arrow
                ? new Vector3(0.08f, 0.08f, 0.55f)
                : (visualType == ProjectileVisualType.MagicBolt
                    ? new Vector3(0.24f, 0.24f, 0.24f)
                    : new Vector3(0.26f, 0.26f, 0.26f));

            Renderer rend = go.GetComponent<Renderer>();
            if (rend != null)
            {
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (visualType == ProjectileVisualType.Arrow)
                {
                    if (_sharedArrowMat == null)
                    {
                        _sharedArrowMat = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
                        _sharedArrowMat.color = new Color(1f, 0.92f, 0.55f);
                    }
                    rend.sharedMaterial = _sharedArrowMat;
                }
                else if (visualType == ProjectileVisualType.MagicBolt)
                {
                    if (_sharedMagicMat == null)
                    {
                        _sharedMagicMat = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
                        _sharedMagicMat.color = new Color(1f, 0.55f, 0.15f);
                    }
                    rend.sharedMaterial = _sharedMagicMat;
                }
                else
                {
                    if (_sharedCannonballMat == null)
                    {
                        _sharedCannonballMat = new Material(Shader.Find("Standard"));
                        _sharedCannonballMat.color = new Color(0.14f, 0.16f, 0.20f);
                    }
                    rend.sharedMaterial = _sharedCannonballMat;
                }

                if (visualType != ProjectileVisualType.Cannonball)
                {
                    MaterialPropertyBlock block = new MaterialPropertyBlock();
                    rend.GetPropertyBlock(block);
                    Color tint = visualType == ProjectileVisualType.MagicBolt
                        ? new Color(1f, 0.58f, 0.18f)
                        : (team == TeamSide.Player ? new Color(0.65f, 0.90f, 1f) : new Color(1f, 0.65f, 0.55f));
                    block.SetColor("_Color", tint);
                    rend.SetPropertyBlock(block);
                }
            }

            return go;
        }

        private void Update()
        {
            if (IsStale())
            {
                Destroy(gameObject);
                return;
            }

            if (_hasTargetObject && _target != null && _target.IsAlive)
            {
                _targetPoint = _target.transform.position + Vector3.up * 0.8f;
            }

            Vector3 toTarget = _targetPoint - transform.position;
            float dist = toTarget.magnitude;
            float step = _speed * Time.deltaTime;

            if (dist <= Mathf.Max(0.25f, step))
            {
                ExplodeAt(_targetPoint);
                Destroy(gameObject);
                return;
            }

            Vector3 dir = toTarget / dist;
            transform.position += dir * step;
            if (dir.sqrMagnitude > 0.001f)
            {
                transform.rotation = Quaternion.LookRotation(dir);
            }
        }

        private void ExplodeAt(Vector3 impactPoint)
        {
            if (_presentationOnly) return;
            if (_splashRadius <= 0f)
            {
                if (_target != null && _target.IsAlive)
                {
                    _target.TakeDamage(_damage);
                }
                else if (!_hasTargetObject)
                {
                    // Point-aimed single-target shot (e.g. FP ranged LMB) hits closest matching target near impact.
                    // A homing shot whose target died mid-flight fizzles at the corpse point
                    // instead of transferring its damage to an uninvolved bystander.
                    ApplyClosestHit(impactPoint, 0.85f);
                }
                return;
            }

            ApplySplashDamage(impactPoint, _splashRadius, _damage, _ownerTeam, _targetType);
        }

        private void ApplyClosestHit(Vector3 point, float hitRadius)
        {
            float bestDist = hitRadius;
            HealthComponent bestTarget = null;

            for (int i = 0; i < UnitController.ActiveUnits.Count; i++)
            {
                UnitController u = UnitController.ActiveUnits[i];
                if (u == null || !u.IsAlive || u.Team == _ownerTeam) continue;
                if (!CanHitUnit(_targetType, u)) continue;

                float d = FlatDist(point, u.transform.position);
                if (d <= bestDist)
                {
                    bestDist = d;
                    bestTarget = u.Health;
                }
            }

            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                TowerController t = TowerController.ActiveTowers[i];
                if (t == null || !t.IsAlive || t.Team == _ownerTeam) continue;

                float d = FlatDist(point, t.GetClosestPoint(point));
                if (d <= bestDist)
                {
                    bestDist = d;
                    bestTarget = t.Health;
                }
            }

            if (bestTarget != null) bestTarget.TakeDamage(_damage);
        }

        public static void ApplySplashDamage(Vector3 center, float radius, float damage, TeamSide attackerTeam, TargetType targetType, float towerDamageMultiplier = 1f)
        {
            List<HealthComponent> unitHits = new List<HealthComponent>();
            List<HealthComponent> towerHits = new List<HealthComponent>();

            for (int i = 0; i < UnitController.ActiveUnits.Count; i++)
            {
                UnitController u = UnitController.ActiveUnits[i];
                if (u == null || !u.IsAlive || u.Team == attackerTeam) continue;
                if (!CanHitUnit(targetType, u)) continue;

                if (FlatDist(center, u.transform.position) <= radius + 0.35f)
                {
                    unitHits.Add(u.Health);
                }
            }

            for (int i = 0; i < TowerController.ActiveTowers.Count; i++)
            {
                TowerController t = TowerController.ActiveTowers[i];
                if (t == null || !t.IsAlive || t.Team == attackerTeam) continue;

                if (FlatDist(center, t.GetClosestPoint(center)) <= radius)
                {
                    towerHits.Add(t.Health);
                }
            }

            for (int i = 0; i < unitHits.Count; i++)
            {
                if (unitHits[i] != null && unitHits[i].IsAlive)
                {
                    unitHits[i].TakeDamage(damage);
                }
            }

            float towerDamage = damage * towerDamageMultiplier;
            for (int i = 0; i < towerHits.Count; i++)
            {
                if (towerHits[i] != null && towerHits[i].IsAlive)
                {
                    towerHits[i].TakeDamage(towerDamage);
                }
            }
        }

        public static bool CanHitUnit(TargetType filter, UnitController unit)
        {
            if (unit == null || unit.Stats == null) return false;
            switch (filter)
            {
                case TargetType.Ground:
                    return !unit.Stats.isFlying;
                case TargetType.BuildingsOnly:
                    return unit.Stats.category == CardCategory.Building;
                default:
                    return true;
            }
        }

        private static float FlatDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
