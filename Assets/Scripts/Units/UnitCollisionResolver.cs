using System.Collections.Generic;
using ClashRoyale.Combat;
using ClashRoyale.Grid;
using UnityEngine;

namespace ClashRoyale.Units
{
    /// <summary>
    /// Deterministic soft-collision pushing in the XZ plane (no Rigidbody physics).
    /// Runs in LateUpdate after unit movement and separates overlapping units by mass:
    /// a much heavier unit (>= 3 mass difference) does not move at all, close masses split
    /// roughly 70/30 in favour of the lighter unit, and an attacking unit anchors a runner
    /// into a tangential slide instead of being shoved out of range.
    ///
    /// Hooks in automatically: UnitController.Awake calls EnsureExists(), which creates a
    /// single persistent resolver scene object on first use. Optionally place an empty
    /// GameObject with this component in the scene instead.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class UnitCollisionResolver : MonoBehaviour
    {
        private const int Iterations = 2;
        private const float MaxPushPerIteration = 0.5f;

        private static UnitCollisionResolver _instance;

        private readonly Dictionary<UnitController, Vector3> _offsets = new Dictionary<UnitController, Vector3>();
        private ArenaGrid _arenaGrid;
        private float _tileSize = 1f;

        public static bool EnsureExists()
        {
            if (_instance != null) return true;

            UnitCollisionResolver existing = FindAnyObjectByType<UnitCollisionResolver>();
            if (existing != null)
            {
                _instance = existing;
                return true;
            }

            GameObject go = new GameObject("UnitCollisionResolver");
            _instance = go.AddComponent<UnitCollisionResolver>();
            return true;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            CacheArenaGrid();
        }

        private void OnEnable()
        {
            if (_instance == null) _instance = this;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void LateUpdate()
        {
            if (Time.timeScale <= 0f) return;
            Resolve();
        }

        public void Resolve()
        {
            CacheArenaGrid();

            for (int iteration = 0; iteration < Iterations; iteration++)
            {
                _offsets.Clear();
                AccumulateUnitPairs();
                AccumulateBuildingsAndTowers();
                if (_offsets.Count == 0) break;

                bool anyApplied = false;
                foreach (KeyValuePair<UnitController, Vector3> entry in _offsets)
                {
                    UnitController unit = entry.Key;
                    if (unit == null || !unit.IsAlive) continue;

                    Vector3 offset = Vector3.ClampMagnitude(entry.Value, MaxPushPerIteration);
                    if (offset.sqrMagnitude < 0.0000001f) continue;
                    if (unit.ApplyPushOffset(offset)) anyApplied = true;
                }

                if (!anyApplied) break;
            }
        }

        private void CacheArenaGrid()
        {
            if (_arenaGrid == null)
            {
                _arenaGrid = FindAnyObjectByType<ArenaGrid>();
            }
            if (_arenaGrid != null)
            {
                _tileSize = Mathf.Max(0.01f, _arenaGrid.TileSize);
            }
        }

        private void AccumulateUnitPairs()
        {
            List<UnitController> units = UnitController.ActiveUnits;
            for (int i = 0; i < units.Count; i++)
            {
                UnitController a = units[i];
                if (!IsPushablePairCandidate(a)) continue;

                for (int j = i + 1; j < units.Count; j++)
                {
                    UnitController b = units[j];
                    if (!IsPushablePairCandidate(b)) continue;
                    if (a.IsFlyingUnit != b.IsFlyingUnit) continue; // separate air/ground layers

                    Vector3 delta = b.transform.position - a.transform.position;
                    delta.y = 0f;

                    float minDist = a.CollisionRadius + b.CollisionRadius;
                    if (minDist <= 0.0001f) continue;

                    float distSq = delta.sqrMagnitude;
                    if (distSq >= minDist * minDist) continue;

                    float dist = Mathf.Sqrt(distSq);
                    float penetration = minDist - dist;
                    Vector3 normal = dist > 0.0001f ? delta / dist : DeterministicNormal(a, b);

                    ComputeShares(a, b, normal, out Vector3 dirA, out float shareA, out Vector3 dirB, out float shareB);

                    AddOffset(a, dirA * (penetration * shareA));
                    AddOffset(b, dirB * (penetration * shareB));
                }
            }
        }

        private static bool IsPushablePairCandidate(UnitController unit)
        {
            return unit != null
                && unit.IsAlive
                && unit.Stats != null
                && !unit.IsBuildingUnit
                && !unit.IsJumping;
        }

        private static void ComputeShares(
            UnitController a,
            UnitController b,
            Vector3 normalAB,
            out Vector3 dirA,
            out float shareA,
            out Vector3 dirB,
            out float shareB)
        {
            dirA = -normalAB;
            dirB = normalAB;

            float massA = a.CollisionMass;
            float massB = b.CollisionMass;
            float diff = Mathf.Abs(massA - massB);

            if (a.IsFrozen && !b.IsFrozen)
            {
                shareA = 0f;
                shareB = 1f;
            }
            else if (b.IsFrozen && !a.IsFrozen)
            {
                shareA = 1f;
                shareB = 0f;
            }
            else if (diff >= 3f)
            {
                // Much heavier unit does not move at all.
                if (massA > massB)
                {
                    shareA = 0f;
                    shareB = 1f;
                }
                else
                {
                    shareA = 1f;
                    shareB = 0f;
                }
            }
            else if (diff < 0.01f)
            {
                shareA = 0.5f;
                shareB = 0.5f;
            }
            else
            {
                // Close masses: heavier 30%, lighter 70% (enables the classic Hog push).
                if (massA > massB)
                {
                    shareA = 0.3f;
                    shareB = 0.7f;
                }
                else
                {
                    shareA = 0.7f;
                    shareB = 0.3f;
                }
            }

            // An attacking unit anchors in place; the runner slides tangentially around it,
            // unless the runner is significantly heavier (mass diff >= 3 keeps the heavy rule).
            bool aAttacking = a.IsInAttackState;
            bool bAttacking = b.IsInAttackState;

            if (aAttacking && !bAttacking && massB < massA + 3f && !IsPushThroughMover(b, massB, massA))
            {
                shareA = 0f;
                shareB = 1f;
                dirB = SlideDirection(normalAB, b);
            }
            else if (bAttacking && !aAttacking && massA < massB + 3f && !IsPushThroughMover(a, massA, massB))
            {
                shareB = 0f;
                shareA = 1f;
                dirA = SlideDirection(-normalAB, a);
            }
        }

        // A heavier building-targeting unit (e.g. Hog Rider) keeps running at the tower and
        // plows through a lighter defender instead of sliding around its attack anchor.
        private static bool IsPushThroughMover(UnitController mover, float moverMass, float attackerMass)
        {
            return mover != null
                && mover.Stats != null
                && mover.Stats.targetType == TargetType.BuildingsOnly
                && moverMass > attackerMass;
        }

        private static Vector3 SlideDirection(Vector3 radialAway, UnitController mover)
        {
            Vector3 tangent = new Vector3(-radialAway.z, 0f, radialAway.x);
            Vector3 reference = mover.PlanarVelocity;
            if (reference.sqrMagnitude < 0.001f) reference = mover.transform.forward;
            reference.y = 0f;

            // Flip only on a strong opposing alignment; near-zero alignment (stationary mover)
            // keeps a stable tangent side instead of oscillating around the attacker.
            if (reference.sqrMagnitude > 0.0001f && Vector3.Dot(tangent, reference.normalized) < -0.25f)
            {
                tangent = -tangent;
            }

            Vector3 dir = radialAway * 0.35f + tangent * 0.94f;
            return dir.sqrMagnitude > 0.0001f ? dir.normalized : radialAway;
        }

        private void AccumulateBuildingsAndTowers()
        {
            List<UnitController> units = UnitController.ActiveUnits;

            for (int i = 0; i < units.Count; i++)
            {
                UnitController unit = units[i];
                if (unit == null || !unit.IsAlive || unit.Stats == null) continue;
                if (unit.IsBuildingUnit || unit.IsFlyingUnit || unit.IsJumping) continue;

                // Immovable buildings (Cannon): push the troop out 100%.
                for (int j = 0; j < units.Count; j++)
                {
                    UnitController building = units[j];
                    if (building == null || building == unit || !building.IsAlive || !building.IsBuildingUnit) continue;

                    float buildingRadius = Mathf.Max(1, building.Stats.footprintTiles) * _tileSize * 0.5f;
                    float minDist = buildingRadius + unit.CollisionRadius;

                    Vector3 delta = unit.transform.position - building.transform.position;
                    delta.y = 0f;
                    float distSq = delta.sqrMagnitude;
                    if (distSq >= minDist * minDist) continue;

                    float dist = Mathf.Sqrt(distSq);
                    Vector3 dir = dist > 0.0001f ? delta / dist : DeterministicNormal(building, unit);
                    AddOffset(unit, dir * (minDist - dist));
                }

                // Immovable towers: push the troop out of the expanded footprint rectangle.
                List<TowerController> towers = TowerController.ActiveTowers;
                for (int j = 0; j < towers.Count; j++)
                {
                    TowerController tower = towers[j];
                    if (tower == null || !tower.IsAlive) continue;

                    Vector3 half = new Vector3(
                        Mathf.Abs(tower.transform.lossyScale.x) * 0.5f + unit.CollisionRadius,
                        0f,
                        Mathf.Abs(tower.transform.lossyScale.z) * 0.5f + unit.CollisionRadius);

                    float dx = unit.transform.position.x - tower.transform.position.x;
                    float dz = unit.transform.position.z - tower.transform.position.z;
                    if (Mathf.Abs(dx) >= half.x || Mathf.Abs(dz) >= half.z) continue;

                    float penX = half.x - Mathf.Abs(dx);
                    float penZ = half.z - Mathf.Abs(dz);
                    Vector3 push = penX < penZ
                        ? new Vector3(dx >= 0f ? penX : -penX, 0f, 0f)
                        : new Vector3(0f, 0f, dz >= 0f ? penZ : -penZ);
                    AddOffset(unit, push);
                }
            }
        }

        private void AddOffset(UnitController unit, Vector3 offset)
        {
            if (unit == null || offset.sqrMagnitude < 0.0000001f) return;

            if (_offsets.TryGetValue(unit, out Vector3 existing))
            {
                _offsets[unit] = existing + offset;
            }
            else
            {
                _offsets[unit] = offset;
            }
        }

        private static Vector3 DeterministicNormal(UnitController a, UnitController b)
        {
            int seed = ((a.GetEntityId().GetHashCode() * 397) ^ b.GetEntityId().GetHashCode()) & 1023;
            float angle = seed / 1023f * Mathf.PI * 2f;
            return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        }
    }
}
