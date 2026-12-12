using System.Collections.Generic;
using UnityEngine;

namespace ClashRoyale.Units
{
    /// <summary>
    /// Builds simple primitive-based models for buildings. The Cannon is intentionally a
    /// low-poly placeholder: stone plinth, carriage with wheels and a rotating barrel.
    /// </summary>
    public static class BuildingVisuals
    {
        private static readonly Dictionary<Color, Material> MaterialCache = new Dictionary<Color, Material>();

        private static readonly Color StoneColor = new Color(0.19f, 0.20f, 0.22f);
        private static readonly Color WoodColor = new Color(0.34f, 0.22f, 0.13f);
        private static readonly Color CarriageColor = new Color(0.52f, 0.55f, 0.60f);
        private static readonly Color IronColor = new Color(0.27f, 0.28f, 0.31f);
        private static readonly Color MuzzleColor = new Color(0.13f, 0.13f, 0.15f);

        /// <summary>
        /// Builds a Cannon model sized to <paramref name="footprintWorldSize"/> world units.
        /// Returns the rotating turret pivot and the renderer used for team tinting.
        /// </summary>
        public static void BuildCannon(Transform visualRoot, float footprintWorldSize, out Transform turret, out Renderer carriageRenderer)
        {
            turret = null;
            carriageRenderer = null;
            if (visualRoot == null) return;

            // Dimensions below are authored for a 2x2 footprint (2 world units).
            float u = Mathf.Max(0.5f, footprintWorldSize) * 0.5f;

            CreatePrimitive(PrimitiveType.Cube, "CannonPlinth", visualRoot,
                new Vector3(0f, 0.11f * u, 0f),
                new Vector3(1.64f * u, 0.22f * u, 1.64f * u),
                StoneColor);

            // Axle across the carriage.
            CreatePrimitive(PrimitiveType.Cylinder, "CannonAxle", visualRoot,
                new Vector3(0f, 0.42f * u, 0f),
                new Vector3(0.10f * u, 0.62f * u, 0.10f * u),
                IronColor,
                Quaternion.Euler(0f, 0f, 90f));

            // Two wheels.
            CreatePrimitive(PrimitiveType.Cylinder, "CannonWheelL", visualRoot,
                new Vector3(-0.56f * u, 0.44f * u, 0f),
                new Vector3(0.90f * u, 0.18f * u, 0.90f * u),
                WoodColor,
                Quaternion.Euler(0f, 0f, 90f));

            CreatePrimitive(PrimitiveType.Cylinder, "CannonWheelR", visualRoot,
                new Vector3(0.56f * u, 0.44f * u, 0f),
                new Vector3(0.90f * u, 0.18f * u, 0.90f * u),
                WoodColor,
                Quaternion.Euler(0f, 0f, 90f));

            GameObject turretGo = new GameObject("CannonTurret");
            turretGo.transform.SetParent(visualRoot, false);
            turretGo.transform.localPosition = new Vector3(0f, 0.58f * u, 0f);
            turretGo.transform.localRotation = Quaternion.identity;
            turret = turretGo.transform;

            GameObject carriage = CreatePrimitive(PrimitiveType.Cube, "CannonCarriage", turret,
                new Vector3(0f, 0.21f * u, 0f),
                new Vector3(0.86f * u, 0.42f * u, 0.95f * u),
                CarriageColor);
            carriageRenderer = carriage.GetComponent<Renderer>();

            // Barrel points along local +Z.
            CreatePrimitive(PrimitiveType.Cylinder, "CannonBarrel", turret,
                new Vector3(0f, 0.32f * u, 0.48f * u),
                new Vector3(0.20f * u, 0.66f * u, 0.20f * u),
                IronColor,
                Quaternion.Euler(90f, 0f, 0f));

            CreatePrimitive(PrimitiveType.Cylinder, "CannonMuzzle", turret,
                new Vector3(0f, 0.32f * u, 1.10f * u),
                new Vector3(0.25f * u, 0.08f * u, 0.25f * u),
                MuzzleColor,
                Quaternion.Euler(90f, 0f, 0f));
        }

        private static GameObject CreatePrimitive(
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPosition,
            Vector3 localScale,
            Color color,
            Quaternion? localRotation = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;

            Collider collider = go.GetComponent<Collider>();
            if (collider != null)
            {
                Object.Destroy(collider);
            }

            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation ?? Quaternion.identity;
            go.transform.localScale = localScale;

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = GetMaterial(color);
            }

            return go;
        }

        private static Material GetMaterial(Color color)
        {
            if (MaterialCache.TryGetValue(color, out Material cached) && cached != null)
            {
                return cached;
            }

            Material material = new Material(Shader.Find("Standard"));
            material.color = color;
            material.SetFloat("_Glossiness", 0.12f);
            MaterialCache[color] = material;
            return material;
        }
    }
}
