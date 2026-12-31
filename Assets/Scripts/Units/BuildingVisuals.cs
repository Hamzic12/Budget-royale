using System.Collections.Generic;
using ClashRoyale.Grid;
using UnityEngine;

namespace ClashRoyale.Units
{
    /// <summary>
    /// Builds simple primitive-based models for buildings. The Cannon is intentionally a
    /// low-poly placeholder: stone plinth, carriage with wheels and a rotating barrel.
    /// </summary>
    public static class BuildingVisuals
    {
        /// <summary>Authored X width of the Cannon FBX at scale 1 (measured on the model).</summary>
        public const float CannonFbxAuthoredWidth = 0.92f;

        /// <summary>Per-side expansion Unity applies when carving a NavMeshObstacle (agent radius
        /// plus voxel rasterisation). The raw obstacle box must be this much smaller per side than
        /// the collision hole it should carve, so rawWidth = collisionWidth - 2 * this.</summary>
        public const float CarvingExpansionPerSide = 0.5f;

        /// <summary>Canonical Cannon width in tiles: the collision diameter. The runtime model,
        /// placement ghost, CapsuleCollider and NavMeshObstacle carve are all derived from it so
        /// they match the card's collision width exactly.</summary>
        public static float GetCannonCollisionWidth(UnitStats stats)
        {
            if (stats == null) return 1.92f;
            return Mathf.Max(0.4f, stats.EffectiveCollisionRadius * 2f);
        }

        private static readonly Dictionary<Color, Material> MaterialCache = new Dictionary<Color, Material>();

        private static readonly Color StoneColor = new Color(0.19f, 0.20f, 0.22f);
        private static readonly Color WoodColor = new Color(0.34f, 0.22f, 0.13f);
        private static readonly Color WoodDarkColor = new Color(0.24f, 0.15f, 0.08f);
        private static readonly Color CarriageColor = new Color(0.52f, 0.55f, 0.60f);
        private static readonly Color IronColor = new Color(0.27f, 0.28f, 0.31f);
        private static readonly Color MuzzleColor = new Color(0.13f, 0.13f, 0.15f);
        private static readonly Color BrassColor = new Color(0.85f, 0.65f, 0.25f);

        private static Transform FindDeep(Transform root, string targetName)
        {
            if (root == null) return null;
            if (root.name == targetName) return root;
            foreach (Transform child in root)
            {
                Transform found = FindDeep(child, targetName);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>
        /// Builds a Cannon model whose visible width equals <paramref name="collisionWidth"/> world
        /// units (the canonical collision width from the card). Returns the rotating turret pivot
        /// and the renderer used for team tinting. Uses the Blender FBX Cannon (Root -> Base ->
        /// Turret -> Barrel) when available.
        /// </summary>
        public static void BuildCannon(Transform visualRoot, float collisionWidth, TeamSide team, out Transform turret, out Renderer carriageRenderer)
        {
            turret = null;
            carriageRenderer = null;
            if (visualRoot == null) return;

            float targetWorldWidth = Mathf.Max(0.4f, collisionWidth);

            GameObject fbx = FbxModels.Instantiate("Cannon", visualRoot, team);
            if (fbx != null)
            {
                // The FBX is authored 0.92 wide at scale 1. Scale it so the world X width is
                // exactly the collision width, also under scaled ghost roots (counter-scale).
                float parentScale = Mathf.Max(0.01f, Mathf.Abs(visualRoot.lossyScale.x));
                fbx.transform.localScale = Vector3.one * (targetWorldWidth / (CannonFbxAuthoredWidth * parentScale));
                turret = FindDeep(fbx.transform, "Turret");
                return;
            }

            // Primitive fallback: the plinth is 1.64 * u wide, so make that equal to the
            // collision width to keep the fallback model the same size as the FBX one.
            float u = targetWorldWidth / 1.64f;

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

            // Wooden frame beams the carriage sits on.
            CreatePrimitive(PrimitiveType.Cube, "CannonBeamL", visualRoot,
                new Vector3(-0.30f * u, 0.30f * u, 0f),
                new Vector3(0.16f * u, 0.16f * u, 1.15f * u),
                WoodDarkColor);
            CreatePrimitive(PrimitiveType.Cube, "CannonBeamR", visualRoot,
                new Vector3(0.30f * u, 0.30f * u, 0f),
                new Vector3(0.16f * u, 0.16f * u, 1.15f * u),
                WoodDarkColor);

            // Two large spoked wheels with hubs.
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

            CreatePrimitive(PrimitiveType.Cylinder, "CannonHubL", visualRoot,
                new Vector3(-0.58f * u, 0.44f * u, 0f),
                new Vector3(0.24f * u, 0.26f * u, 0.24f * u),
                IronColor,
                Quaternion.Euler(0f, 0f, 90f));
            CreatePrimitive(PrimitiveType.Cylinder, "CannonHubR", visualRoot,
                new Vector3(0.58f * u, 0.44f * u, 0f),
                new Vector3(0.24f * u, 0.26f * u, 0.24f * u),
                IronColor,
                Quaternion.Euler(0f, 0f, 90f));

            float[] spokeAngles = { 0f, 45f, 90f, 135f };
            for (int i = 0; i < spokeAngles.Length; i++)
            {
                CreatePrimitive(PrimitiveType.Cube, "CannonSpokeL", visualRoot,
                    new Vector3(-0.58f * u, 0.44f * u, 0f),
                    new Vector3(0.07f * u, 0.82f * u, 0.10f * u),
                    WoodDarkColor,
                    Quaternion.Euler(spokeAngles[i], 0f, 0f));
                CreatePrimitive(PrimitiveType.Cube, "CannonSpokeR", visualRoot,
                    new Vector3(0.58f * u, 0.44f * u, 0f),
                    new Vector3(0.07f * u, 0.82f * u, 0.10f * u),
                    WoodDarkColor,
                    Quaternion.Euler(spokeAngles[i], 0f, 0f));
            }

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

            // Carriage cheeks holding the barrel, plus a rear trail resting on the plinth.
            CreatePrimitive(PrimitiveType.Cube, "CannonCheekL", turret,
                new Vector3(-0.34f * u, 0.42f * u, 0.05f * u),
                new Vector3(0.14f * u, 0.34f * u, 0.80f * u),
                WoodDarkColor,
                Quaternion.Euler(-8f, 0f, 0f));
            CreatePrimitive(PrimitiveType.Cube, "CannonCheekR", turret,
                new Vector3(0.34f * u, 0.42f * u, 0.05f * u),
                new Vector3(0.14f * u, 0.34f * u, 0.80f * u),
                WoodDarkColor,
                Quaternion.Euler(-8f, 0f, 0f));
            CreatePrimitive(PrimitiveType.Cube, "CannonTrail", turret,
                new Vector3(0f, 0.02f * u, -0.58f * u),
                new Vector3(0.42f * u, 0.14f * u, 0.72f * u),
                WoodColor,
                Quaternion.Euler(12f, 0f, 0f));

            // Short, thick barrel with brass bands, a flared muzzle and a cascabel knob.
            CreatePrimitive(PrimitiveType.Cylinder, "CannonBarrel", turret,
                new Vector3(0f, 0.32f * u, 0.40f * u),
                new Vector3(0.30f * u, 0.45f * u, 0.30f * u),
                IronColor,
                Quaternion.Euler(90f, 0f, 0f));

            CreatePrimitive(PrimitiveType.Cylinder, "CannonBandRear", turret,
                new Vector3(0f, 0.32f * u, 0.18f * u),
                new Vector3(0.34f * u, 0.07f * u, 0.34f * u),
                BrassColor,
                Quaternion.Euler(90f, 0f, 0f));
            CreatePrimitive(PrimitiveType.Cylinder, "CannonBandFront", turret,
                new Vector3(0f, 0.32f * u, 0.68f * u),
                new Vector3(0.34f * u, 0.07f * u, 0.34f * u),
                BrassColor,
                Quaternion.Euler(90f, 0f, 0f));

            CreatePrimitive(PrimitiveType.Sphere, "CannonCascabel", turret,
                new Vector3(0f, 0.32f * u, -0.10f * u),
                new Vector3(0.22f * u, 0.22f * u, 0.22f * u),
                IronColor);

            CreatePrimitive(PrimitiveType.Cylinder, "CannonMuzzle", turret,
                new Vector3(0f, 0.32f * u, 0.88f * u),
                new Vector3(0.36f * u, 0.10f * u, 0.36f * u),
                MuzzleColor,
                Quaternion.Euler(90f, 0f, 0f));

            // A small stack of cannonballs waiting on the plinth.
            CreatePrimitive(PrimitiveType.Sphere, "CannonBall1", visualRoot,
                new Vector3(0.55f * u, 0.34f * u, -0.52f * u),
                new Vector3(0.26f * u, 0.26f * u, 0.26f * u),
                MuzzleColor);
            CreatePrimitive(PrimitiveType.Sphere, "CannonBall2", visualRoot,
                new Vector3(0.55f * u, 0.34f * u, -0.28f * u),
                new Vector3(0.26f * u, 0.26f * u, 0.26f * u),
                MuzzleColor);
            CreatePrimitive(PrimitiveType.Sphere, "CannonBall3", visualRoot,
                new Vector3(0.55f * u, 0.56f * u, -0.40f * u),
                new Vector3(0.26f * u, 0.26f * u, 0.26f * u),
                MuzzleColor);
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

        public static void ClearMaterialCache()
        {
            foreach (Material mat in MaterialCache.Values)
            {
                if (mat != null) Object.Destroy(mat);
            }
            MaterialCache.Clear();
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
