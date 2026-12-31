using ClashRoyale.Core;
using UnityEngine;

namespace ClashRoyale.Combat
{
    /// <summary>
    /// Flat transparent splash-radius ring drawn on the ground at projectile impact.
    /// Fades out over 0.8 seconds, then destroys itself.
    /// </summary>
    public class SplashIndicator : MonoBehaviour
    {
        private const float LifetimeSeconds = 0.8f;
        private const float StartAlpha = 0.38f;

        private Material _material;
        private float _timer;

        public static SplashIndicator Spawn(Vector3 groundCenter, float radius, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "SplashIndicator";
            Destroy(go.GetComponent<Collider>());

            go.transform.position = new Vector3(groundCenter.x, 0.05f, groundCenter.z);
            go.transform.localScale = new Vector3(radius * 2f, 0.02f, radius * 2f);

            Renderer renderer = go.GetComponent<Renderer>();
            SplashIndicator indicator = go.AddComponent<SplashIndicator>();
            // Transparent PreviewOverlay material: works in builds too (Standard's
            // runtime _ALPHABLEND_ON variant is stripped from players).
            indicator._material = OverlayMaterial.Create(new Color(color.r, color.g, color.b, StartAlpha), 3200);

            if (renderer != null)
            {
                renderer.sharedMaterial = indicator._material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            return indicator;
        }

        private void Update()
        {
            _timer += Time.deltaTime;
            float t = Mathf.Clamp01(_timer / LifetimeSeconds);

            if (_material != null)
            {
                Color c = _material.color;
                c.a = StartAlpha * (1f - t);
                _material.color = c;
            }

            if (t >= 1f) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (_material != null) Destroy(_material);
        }
    }
}
