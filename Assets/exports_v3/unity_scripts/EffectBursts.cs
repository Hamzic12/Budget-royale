using UnityEngine;

namespace BudgetRoyale
{
    /// <summary>
    /// Runtime one-shot particle effects (no prefabs / no textures needed).
    /// The FBX models only carry emission materials (glowing eyes, blades,
    /// flames, cores) — all dynamic effects (hits, deaths, muzzle flashes,
    /// projectile trails, spawn poofs) are spawned from code like this.
    ///
    /// Usage:
    ///   EffectBursts.Hit(transformPoint, new Color(1f, 0.6f, 0.2f));
    ///   EffectBursts.DeathPoof(transform.position);
    ///   EffectBursts.MuzzleFlash(muzzleWorldPos, muzzleWorldForward);
    ///   EffectBursts.AddTrail(projectileGameObject, new Color(1f, 0.5f, 0.15f));
    /// </summary>
    public static class EffectBursts
    {
        private static Material _mat;

        private static Material GetMaterial()
        {
            if (_mat != null) return _mat;
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Standard");
            _mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            return _mat;
        }

        public static void Burst(Vector3 pos, Color color, int count = 18, float speed = 2.4f,
                                 float life = 0.45f, float size = 0.09f, float gravity = 2.5f)
        {
            var go = new GameObject("EffectBurst");
            go.transform.position = pos;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.05f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.5f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size * 1.4f);
            main.startColor = color;
            main.gravityModifier = gravity * 0.12f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBurst(0, new ParticleSystem.Burst(0f, (short)count));
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.08f;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.material = GetMaterial();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            ps.Play();
            Object.Destroy(go, life + 1.2f);
        }

        /// <summary>Melee hit sparks / impact puff at the target.</summary>
        public static void Hit(Vector3 pos, Color color)
        {
            Burst(pos, color, count: 20, speed: 3.0f, life: 0.35f, size: 0.08f);
            Burst(pos, new Color(1f, 1f, 1f, 0.9f), count: 6, speed: 1.2f, life: 0.2f, size: 0.12f);
        }

        /// <summary>Death poof when a unit is destroyed.</summary>
        public static void DeathPoof(Vector3 pos)
        {
            Burst(pos + Vector3.up * 0.4f, new Color(0.75f, 0.72f, 0.68f, 0.9f),
                  count: 26, speed: 1.6f, life: 0.8f, size: 0.16f, gravity: -0.5f);
        }

        /// <summary>Deploy/spawn puff when a card lands.</summary>
        public static void SpawnPoof(Vector3 pos, Color teamColor)
        {
            Burst(pos + Vector3.up * 0.25f, teamColor, count: 22, speed: 1.8f, life: 0.6f, size: 0.12f, gravity: 0.5f);
        }

        /// <summary>Cannon/musket muzzle flash cone burst along forward.</summary>
        public static void MuzzleFlash(Vector3 muzzlePos, Vector3 forward)
        {
            var go = new GameObject("MuzzleFlash");
            go.transform.position = muzzlePos;
            go.transform.forward = forward;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.05f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.10f, 0.22f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.22f);
            main.startColor = new Color(1f, 0.75f, 0.3f, 1f);
            main.gravityModifier = 0f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBurst(0, new ParticleSystem.Burst(0f, 14));
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.radius = 0.10f;
            shape.angle = 18f;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.material = GetMaterial();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            ps.Play();
            Object.Destroy(go, 1.2f);
        }

        /// <summary>Attach a fading trail to a projectile (Fireball/Rocket/Arrows).</summary>
        public static TrailRenderer AddTrail(GameObject projectile, Color color, float time = 0.35f, float width = 0.14f)
        {
            var trail = projectile.AddComponent<TrailRenderer>();
            trail.time = time;
            trail.startWidth = width;
            trail.endWidth = 0.01f;
            trail.minVertexDistance = 0.05f;
            trail.material = GetMaterial();
            trail.startColor = color;
            trail.endColor = new Color(color.r, color.g, color.b, 0f);
            trail.emitting = true;
            return trail;
        }

        /// <summary>
        /// Rage spell aura: tint-friendly pulsing point light + ring burst.
        /// Call when Rage lands; keep/destroy the returned light with the buff.
        /// </summary>
        public static Light RageAura(Vector3 pos, float radius = 3.5f, float duration = 6f)
        {
            var go = new GameObject("RageAura");
            go.transform.position = pos + Vector3.up * 1.2f;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.85f, 0.25f, 1f);
            light.intensity = 18f;
            light.range = radius;
            Object.Destroy(go, duration);
            Burst(pos, new Color(0.8f, 0.3f, 1f, 0.9f), count: 30, speed: 2.2f, life: 0.7f, size: 0.14f, gravity: -1f);
            return light;
        }
    }
}
