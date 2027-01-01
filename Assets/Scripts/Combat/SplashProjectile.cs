using System.Collections.Generic;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Multiplayer;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Combat
{
    /// <summary>
    /// Spot-projectile for the splash ranged troops (Wizard, Witch, Princess).
    /// Wizard and Witch fire a glowing sphere on a straight line; Princess looses a
    /// cluster of four arrows on a ballistic arc. On arrival the projectile deals
    /// full splash damage (stats.splashRadius, AirAndGround) and spawns a fading
    /// ground indicator of exactly that radius. Models are plain Unity primitives
    /// with bright unlit materials — no external assets.
    /// </summary>
    public class SplashProjectile : MonoBehaviour
    {
        private enum Kind
        {
            Wizard,
            Witch,
            PrincessArrows
        }

        private Kind _kind;
        private UnitStats _stats;
        private TeamSide _team;
        private Vector3 _start;
        private Vector3 _end;
        private Vector3 _groundCenter;
        private float _timer;
        private float _duration;
        private float _peakHeight;
        private bool _exploded;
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

        private Transform[] _arrows;
        private Vector3[] _arrowStartOffsets;
        private Vector3[] _arrowLandOffsets;

        private static readonly Dictionary<Color, Material> MatCache = new Dictionary<Color, Material>();

        public static bool IsSplashUnit(UnitStats stats)
        {
            return stats != null
                && (stats.unitName == "Wizard" || stats.unitName == "Witch" || stats.unitName == "Princess");
        }

        public static SplashProjectile Spawn(UnitStats stats, Vector3 origin, Vector3 targetPoint, TeamSide team)
        {
            SplashProjectile proj = Create(stats, origin, targetPoint, team, false);
            if (proj != null && NetworkMatchController.Instance != null && NetworkMatchController.IsHost)
            {
                NetworkMatchController.Instance.BroadcastSplashProjectile(stats, origin, targetPoint, team);
            }
            return proj;
        }

        /// <summary>Client-side visual replay of a host splash projectile (no damage).</summary>
        public static SplashProjectile SpawnPresentation(UnitStats stats, Vector3 origin, Vector3 targetPoint, TeamSide team)
        {
            return Create(stats, origin, targetPoint, team, true);
        }

        private static SplashProjectile Create(UnitStats stats, Vector3 origin, Vector3 targetPoint, TeamSide team, bool presentationOnly)
        {
            if (stats == null) return null;

            Kind kind = stats.unitName == "Wizard" ? Kind.Wizard
                : stats.unitName == "Witch" ? Kind.Witch
                : Kind.PrincessArrows;

            Vector3 ground = new Vector3(targetPoint.x, 0.04f, targetPoint.z);
            Vector3 end = kind == Kind.PrincessArrows
                ? ground + Vector3.up * 0.3f
                : ground + Vector3.up * 0.8f;

            GameObject go = new GameObject("SplashProjectile_" + stats.unitName);
            go.transform.position = origin;

            Vector3 travel = end - origin;
            // Princess arrows orient themselves along their ballistic curve in Update,
            // so the root stays unrotated for them.
            if (kind != Kind.PrincessArrows && travel.sqrMagnitude > 0.001f)
            {
                go.transform.rotation = Quaternion.LookRotation(travel.normalized);
                // No muzzle flash for casters/arrows: the glowing projectile itself is the
                // visual at the hand/staff/bow. Flash is only for gun/cannon weapons.
            }

            SplashProjectile proj = go.AddComponent<SplashProjectile>();
            proj._kind = kind;
            proj._stats = stats;
            proj._team = team;
            proj._start = origin;
            proj._end = end;
            proj._groundCenter = ground;
            proj._presentationOnly = presentationOnly;

            float dist = Vector3.Distance(origin, end);
            switch (kind)
            {
                case Kind.Wizard:
                    BuildWizardModel(go.transform, team);
                    proj._duration = Mathf.Clamp(dist / 18f, 0.25f, 1f);
                    break;
                case Kind.Witch:
                    BuildWitchModel(go.transform, team);
                    proj._duration = Mathf.Clamp(dist / 16f, 0.25f, 1f);
                    break;
                default:
                    proj.BuildPrincessArrows(go.transform);
                    proj._duration = Mathf.Clamp(dist / 11f, 0.55f, 1.25f);
                    proj._peakHeight = 1.6f + dist * 0.22f;
                    break;
            }

            return proj;
        }

        private void Update()
        {
            if (_exploded) return;

            if (IsStale())
            {
                _exploded = true;
                Destroy(gameObject);
                return;
            }

            _timer += Time.deltaTime;
            float t = Mathf.Clamp01(_timer / _duration);

            if (_kind == Kind.PrincessArrows)
            {
                // Each arrow flies its own parabola and pitches along the curve:
                // steep launch, flat over the apex, diving into the ground.
                if (_arrows != null)
                {
                    for (int i = 0; i < _arrows.Length; i++)
                    {
                        Vector3 a = _start + _arrowStartOffsets[i];
                        Vector3 b = _end + _arrowLandOffsets[i];
                        Vector3 pos = PrincessArrowPoint(a, b, t);
                        Vector3 ahead = PrincessArrowPoint(a, b, Mathf.Min(1f, t + 0.03f));
                        Vector3 behind = PrincessArrowPoint(a, b, Mathf.Max(0f, t - 0.03f));
                        _arrows[i].position = pos;
                        Vector3 dir = ahead - behind;
                        if (dir.sqrMagnitude > 0.000001f)
                        {
                            _arrows[i].rotation = Quaternion.LookRotation(dir.normalized);
                        }
                    }
                }
            }
            else
            {
                transform.position = Vector3.Lerp(_start, _end, t);
                transform.Rotate(Vector3.forward, 240f * Time.deltaTime, Space.Self);
            }

            if (t >= 1f) Explode();
        }

        private void Explode()
        {
            _exploded = true;

            Color indicatorColor = _kind == Kind.Wizard
                ? new Color(1f, 0.50f, 0.12f)
                : _kind == Kind.Witch
                    ? new Color(0.65f, 0.30f, 0.95f)
                    : new Color(1f, 0.75f, 0.25f);

            SplashIndicator.Spawn(_groundCenter, _stats.splashRadius, indicatorColor);
            if (!_presentationOnly)
            {
                SimpleProjectile.ApplySplashDamage(
                    _groundCenter, _stats.splashRadius, _stats.damage, _team, TargetType.AirAndGround, 1f);
            }

            Destroy(gameObject);
        }

        // ---------------------------------------------------------------- Models (primitives only)

        private static void BuildWizardModel(Transform root, TeamSide team)
        {
            GameObject orb = FbxModels.Instantiate("WizardOrb", root, team);
            if (orb != null)
            {
                orb.transform.localScale *= 2.4f;
                return;
            }

            Part(PrimitiveType.Sphere, "FireballOuter", root, Vector3.zero, Vector3.one * 0.62f, new Color(1f, 0.48f, 0.12f));
            Part(PrimitiveType.Sphere, "FireballCore", root, new Vector3(0f, 0f, 0.15f), Vector3.one * 0.38f, new Color(1f, 0.85f, 0.30f));
            Part(PrimitiveType.Sphere, "FireballTail", root, new Vector3(0f, 0f, -0.36f), Vector3.one * 0.44f, new Color(0.92f, 0.30f, 0.08f));
        }

        private static void BuildWitchModel(Transform root, TeamSide team)
        {
            GameObject orb = FbxModels.Instantiate("WitchOrb", root, team);
            if (orb != null)
            {
                orb.transform.localScale *= 2.0f;
                return;
            }

            Part(PrimitiveType.Sphere, "WitchBoltOuter", root, Vector3.zero, Vector3.one * 0.44f, new Color(0.62f, 0.30f, 0.95f));
            Part(PrimitiveType.Sphere, "WitchBoltCore", root, new Vector3(0f, 0f, 0.10f), Vector3.one * 0.26f, new Color(0.85f, 0.60f, 1f));
            Part(PrimitiveType.Sphere, "WitchBoltTail", root, new Vector3(0f, 0f, -0.28f), Vector3.one * 0.30f, new Color(0.40f, 0.18f, 0.70f));
            Part(PrimitiveType.Sphere, "WitchOrbit1", root, new Vector3(0.30f, 0.18f, 0f), Vector3.one * 0.12f, new Color(0.85f, 0.60f, 1f));
            Part(PrimitiveType.Sphere, "WitchOrbit2", root, new Vector3(-0.30f, -0.15f, -0.10f), Vector3.one * 0.10f, new Color(0.62f, 0.30f, 0.95f));
        }

        private Vector3 PrincessArrowPoint(Vector3 a, Vector3 b, float t)
        {
            Vector3 p = Vector3.Lerp(a, b, t);
            p.y += Mathf.Sin(t * Mathf.PI) * _peakHeight;
            return p;
        }

        private void BuildPrincessArrows(Transform root)
        {
            // Five arrows: one dead-centre plus one at each corner of the splash area.
            _arrows = new Transform[5];
            _arrowStartOffsets = new Vector3[5];
            _arrowLandOffsets = new Vector3[5];

            Vector3[] landOffsets =
            {
                Vector3.zero,
                new Vector3(0.9f, 0f, 0.9f),
                new Vector3(-0.9f, 0f, 0.9f),
                new Vector3(0.9f, 0f, -0.9f),
                new Vector3(-0.9f, 0f, -0.9f)
            };

            for (int i = 0; i < landOffsets.Length; i++)
            {
                Vector3 startOffset = landOffsets[i] * 0.08f;
                _arrowStartOffsets[i] = startOffset;
                _arrowLandOffsets[i] = landOffsets[i];

                GameObject arrow = new GameObject("PrincessArrow" + i);
                arrow.transform.SetParent(root, false);
                arrow.transform.localPosition = startOffset;
                _arrows[i] = arrow.transform;

                if (FbxModels.Instantiate("FlamingArrow", arrow.transform, _team) == null)
                {
                    Part(PrimitiveType.Cylinder, "ArrowShaft", arrow.transform, Vector3.zero,
                        new Vector3(0.05f, 0.45f, 0.05f), new Color(1f, 0.75f, 0.25f), Quaternion.Euler(90f, 0f, 0f));
                    Part(PrimitiveType.Sphere, "ArrowTip", arrow.transform, new Vector3(0f, 0f, 0.50f),
                        new Vector3(0.09f, 0.09f, 0.18f), new Color(0.95f, 0.45f, 0.15f));
                    Part(PrimitiveType.Cube, "ArrowFletch", arrow.transform, new Vector3(0f, 0f, -0.42f),
                        new Vector3(0.16f, 0.02f, 0.20f), new Color(0.90f, 0.55f, 0.15f));
                }
            }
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

            Material material = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
            material.color = color;
            MatCache[color] = material;
            return material;
        }
    }
}
