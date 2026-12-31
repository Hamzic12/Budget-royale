using System.Collections.Generic;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Combat
{
    /// <summary>
    /// Bomb dropped by a dying Balloon. It falls to the ground, sits for a short fuse,
    /// then explodes: heavy damage in a radius and a one-tile knockback for opposing ground troops.
    /// </summary>
    public class BalloonDeathBomb : MonoBehaviour
    {
        public const float Damage = 240f;
        public const float Radius = 3f;
        public const float FuseSeconds = 3f;
        public const float PushDistance = 1f;

        private TeamSide _owner;
        private float _timer;
        private float _fallT;
        private Vector3 _startPos;
        private Vector3 _landPos;
        private bool _exploded;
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

        private static readonly Color BombColor = new Color(0.10f, 0.10f, 0.12f);
        private static readonly Color CapColor = new Color(0.35f, 0.36f, 0.40f);
        private static readonly Color FuseColor = new Color(0.55f, 0.40f, 0.20f);

        public static BalloonDeathBomb Spawn(TeamSide owner, Vector3 deathWorldPos)
        {
            GameObject go = new GameObject("BalloonDeathBomb");
            go.transform.position = new Vector3(deathWorldPos.x, deathWorldPos.y + 1.35f, deathWorldPos.z);

            BuildModel(go.transform);

            BalloonDeathBomb bomb = go.AddComponent<BalloonDeathBomb>();
            bomb._owner = owner;
            bomb._startPos = go.transform.position;
            bomb._landPos = new Vector3(deathWorldPos.x, 0.28f, deathWorldPos.z);
            return bomb;
        }

        private static void BuildModel(Transform root)
        {
            GameObject bomb = FbxModels.Instantiate("Bomb", root, TeamSide.Player);
            if (bomb != null)
            {
                bomb.transform.localScale *= 1.7f;
                return;
            }

            // Round black bomb body with a cap, fuse and a glowing spark tip.
            Part(PrimitiveType.Sphere, "BombBody", root, Vector3.zero, new Vector3(0.58f, 0.54f, 0.58f), BombColor);
            Part(PrimitiveType.Cylinder, "BombCap", root, new Vector3(0f, 0.28f, 0f), new Vector3(0.22f, 0.07f, 0.22f), CapColor);
            Part(PrimitiveType.Cylinder, "BombFuse", root, new Vector3(0.10f, 0.42f, 0f), new Vector3(0.05f, 0.10f, 0.05f), FuseColor, Quaternion.Euler(0f, 0f, -35f));
            Part(PrimitiveType.Sphere, "BombSpark", root, new Vector3(0.19f, 0.51f, 0f), Vector3.one * 0.10f, new Color(1f, 0.65f, 0.20f), null, true);
            Part(PrimitiveType.Sphere, "BombBand", root, new Vector3(0f, -0.02f, 0f), new Vector3(0.60f, 0.10f, 0.60f), CapColor);
        }

        private static GameObject Part(
            PrimitiveType type,
            string partName,
            Transform parent,
            Vector3 pos,
            Vector3 scale,
            Color color,
            Quaternion? rot = null,
            bool unlit = false)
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
                Shader shader = unlit
                    ? Shader.Find("Unlit/Color") ?? Shader.Find("Standard")
                    : Shader.Find("Standard");
                Material material = new Material(shader);
                material.color = color;
                if (!unlit) material.SetFloat("_Glossiness", 0.15f);
                renderer.sharedMaterial = material;
            }

            return go;
        }

        private void Update()
        {
            if (_exploded) return;

            if (IsStale())
            {
                Destroy(gameObject);
                return;
            }

            _timer += Time.deltaTime;

            if (_fallT < 1f)
            {
                _fallT = Mathf.Clamp01(_fallT + Time.deltaTime / 0.45f);
                float fall = _fallT * _fallT;
                Vector3 pos = Vector3.Lerp(_startPos, _landPos, _fallT);
                pos.y = Mathf.Lerp(_startPos.y, _landPos.y, fall);
                transform.position = pos;
            }

            if (_timer >= FuseSeconds)
            {
                Explode();
            }
        }

        private void Explode()
        {
            _exploded = true;

            Vector3 ground = new Vector3(_landPos.x, 0.04f, _landPos.z);
            SpellEffect.SpawnFlashRing(ground, Radius, new Color(1f, 0.55f, 0.18f, 0.85f), 0.4f);

            // Damage opposing ground troops AND ground buildings (Cannon) in the radius,
            // then shove the surviving troops one tile away (buildings cannot be pushed).
            var targets = new List<UnitController>();
            List<UnitController> units = UnitController.ActiveUnits;
            for (int i = 0; i < units.Count; i++)
            {
                UnitController u = units[i];
                if (u == null || !u.IsAlive || u.Team == _owner) continue;
                if (u.Stats == null || u.Stats.category == CardCategory.Spell || u.IsFlyingUnit) continue;
                if (FlatDistance(ground, u.transform.position) <= Radius + u.CollisionRadius)
                {
                    targets.Add(u);
                }
            }

            for (int i = 0; i < targets.Count; i++)
            {
                targets[i].Health.TakeDamage(Damage);
            }

            for (int i = 0; i < targets.Count; i++)
            {
                UnitController u = targets[i];
                if (u == null || !u.IsAlive) continue;
                if (u.Stats != null && u.Stats.category == CardCategory.Building) continue;

                Vector3 dir = u.transform.position - ground;
                dir.y = 0f;
                if (dir.sqrMagnitude < 0.0001f)
                {
                    float angle = u.GetEntityId().GetHashCode() / 1023f * Mathf.PI * 2f;
                    dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                }
                else
                {
                    dir.Normalize();
                }

                // Smooth knockback slide + the standard 0.2 s push stagger.
                u.ApplyKnockback(dir * PushDistance);
            }

            // Towers of the opposing team also take the blast damage (they cannot be pushed).
            List<TowerController> towers = TowerController.ActiveTowers;
            for (int i = 0; i < towers.Count; i++)
            {
                TowerController tower = towers[i];
                if (tower == null || !tower.IsAlive || tower.Team == _owner) continue;
                if (FlatDistance(ground, tower.GetClosestPoint(ground)) <= Radius)
                {
                    tower.Health.TakeDamage(Damage);
                }
            }

            Destroy(gameObject);
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
