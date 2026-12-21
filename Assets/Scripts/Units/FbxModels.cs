using System.Collections.Generic;
using ClashRoyale.Grid;
using UnityEngine;
using UnityEngine.Rendering;

namespace ClashRoyale.Units
{
    /// <summary>
    /// Loads the Blender-exported FBX models (Assets/Resources/ModelsFBX, copied from
    /// Assets/exports_v3) for troops, buildings, spells, projectiles and FP viewmodels.
    /// Models share the procedural-animation node contract (Root/Body/Head/ArmL/ArmR/
    /// LegL/LegR/Weapon) and are authored at final size: instantiate at scale 1 in world.
    /// Team-coloured parts use one material named Mat_TeamColor; enemy instances get a
    /// red clone swapped in at runtime (see UNITY_AGENT_INSTRUCTIONS section 5).
    /// </summary>
    public static class FbxModels
    {
        private static readonly Dictionary<string, GameObject> PrefabCache = new Dictionary<string, GameObject>();
        private static Material _enemyTeamMaterial;

        private static readonly Dictionary<string, string> TroopFiles = new Dictionary<string, string>
        {
            { "Knight", "Knight" },
            { "Musketeer", "Musketeer" },
            { "Princess", "Princess" },
            { "Wizard", "Wizard" },
            { "Witch", "Witch" },
            { "Hog Rider", "HogRider" },
            { "P.E.K.K.A", "PEKKA" },
            { "Mega Knight", "MegaKnight" },
            { "Ice Golem", "IceGolem" },
            { "Ice Spirit", "IceSpirit" },
            { "Balloon", "Balloon" },
            { "Goblin", "Goblins" },
            { "Goblin Gang", "Goblins" },
            { "Spear Goblin", "SpearGoblins" },
            { "Skeletons", "Skeletons" },
            { "Elite Barbarians", "EliteBarbarians" },
        };

        /// <summary>Filename (without extension) of the FBX for a troop card, or null.</summary>
        public static string TroopFileFor(UnitStats stats)
        {
            if (stats == null) return null;
            return TroopFiles.TryGetValue(stats.unitName, out string file) ? file : null;
        }

        /// <summary>
        /// Builds the FBX model for a troop under <paramref name="root"/>.
        /// Returns true when an FBX model was used (authored size, no visualScale).
        /// </summary>
        public static bool TryBuildTroop(UnitStats stats, TeamSide team, Transform root)
        {
            string file = TroopFileFor(stats);
            if (file == null || root == null) return false;
            return Instantiate(file, root, team) != null;
        }

        /// <summary>
        /// Instantiates a model by Resources path under ModelsFBX (e.g. "Knight",
        /// "weapons/Weapon_Knight_Sword", "TheLog"). Keeps the prefab's authored root
        /// transform (axis conversion rotation is part of the export). Counter-scales
        /// against the parent so the world size stays the authored one (ghost previews
        /// scale their root by visualScale). Enemy team swaps Mat_TeamColor to red.
        /// </summary>
        public static GameObject Instantiate(string assetName, Transform parent, TeamSide team)
        {
            GameObject prefab = Load(assetName);
            if (prefab == null || parent == null) return null;

            GameObject inst = Object.Instantiate(prefab, parent, false);
            inst.name = prefab.name; // strip "(Clone)" so node-name lookups (Find) work
            float parentScale = Mathf.Max(0.01f, Mathf.Abs(parent.lossyScale.x));
            inst.transform.localScale = Vector3.one / parentScale;

            if (team == TeamSide.Enemy) ApplyEnemyTeamColor(inst);
            return inst;
        }

        public static GameObject Load(string assetName)
        {
            if (PrefabCache.TryGetValue(assetName, out GameObject cached)) return cached;
            GameObject prefab = Resources.Load<GameObject>($"ModelsFBX/{assetName}");
            PrefabCache[assetName] = prefab;
            return prefab;
        }

        public static bool HasModel(string assetName) => Load(assetName) != null;

        private static readonly Dictionary<string, string> CardIconFiles = new Dictionary<string, string>
        {
            { "Knight", "Knight" }, { "Musketeer", "Musketeer" }, { "Princess", "Princess" },
            { "Wizard", "Wizard" }, { "Witch", "Witch" }, { "Hog Rider", "HogRider" },
            { "P.E.K.K.A", "PEKKA" }, { "Mega Knight", "MegaKnight" }, { "Ice Golem", "IceGolem" },
            { "Ice Spirit", "IceSpirit" }, { "Balloon", "Balloon" }, { "Goblin", "Goblins" },
            { "Goblin Gang", "GoblinGang" }, { "Spear Goblin", "SpearGoblins" },
            { "Skeletons", "Skeletons" }, { "Elite Barbarians", "EliteBarbarians" },
            { "Cannon", "Cannon" }, { "The Log", "TheLog" }, { "Fireball", "Fireball" },
            { "Rocket", "Rocket" }, { "Rage", "Rage" }, { "Goblin Barrel", "GoblinBarrel" },
        };

        private static readonly Dictionary<string, Sprite> CardIconCache = new Dictionary<string, Sprite>();

        /// <summary>Card icon sprite from Resources/CardIcons for a card, or null if unmapped/missing.</summary>
        public static Sprite LoadCardIcon(UnitStats card)
        {
            if (card == null || !CardIconFiles.TryGetValue(card.unitName, out string file)) return null;
            if (CardIconCache.TryGetValue(file, out Sprite cached)) return cached;
            Sprite sprite = Resources.Load<Sprite>($"CardIcons/Icon_{file}");
            CardIconCache[file] = sprite;
            return sprite;
        }

        /// <summary>
        /// Collects every renderer under <paramref name="root"/> whose mesh carries the
        /// "Draw" blendshape (bow limbs/string/grips), converting MeshRenderers to
        /// SkinnedMeshRenderers on the spot (the only type that can drive weights at
        /// runtime). Returns (renderer, blendshapeIndex) pairs ready for
        /// SetBlendShapeWeight. Meshes themselves are shared; weights are per-instance.
        /// </summary>
        public static void CollectDrawRenderers(GameObject root, List<(SkinnedMeshRenderer renderer, int index)> into)
        {
            if (root == null || into == null) return;

            foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                int idx = DrawIndex(mf.sharedMesh);
                if (idx < 0) continue;

                Material[] mats = mr.sharedMaterials;
                ShadowCastingMode shadowMode = mr.shadowCastingMode;
                GameObject go = mr.gameObject;
                var smr = go.AddComponent<SkinnedMeshRenderer>(); // replaces the MeshRenderer
                smr.sharedMesh = mf.sharedMesh;
                smr.sharedMaterials = mats;
                smr.shadowCastingMode = shadowMode;
                into.Add((smr, idx));
            }

            foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                bool alreadyAdded = false;
                foreach (var existing in into) if (existing.renderer == smr) { alreadyAdded = true; break; }
                if (alreadyAdded) continue;
                int idx = DrawIndex(smr.sharedMesh);
                if (idx >= 0) into.Add((smr, idx));
            }
        }

        private static int DrawIndex(Mesh mesh)
        {
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                if (mesh.GetBlendShapeName(i) == "Draw") return i;
            }
            return -1;
        }

        /// <summary>Sets the "Draw" blendshape weight (0=stright string, 1=full draw) on all collected renderers.</summary>
        public static void SetDrawWeight(List<(SkinnedMeshRenderer renderer, int index)> drawRenderers, float weight01)
        {
            if (drawRenderers == null) return;
            float w = Mathf.Clamp01(weight01) * 100f;
            foreach (var (smr, idx) in drawRenderers)
            {
                if (smr != null) smr.SetBlendShapeWeight(idx, w);
            }
        }

        private static void ApplyEnemyTeamColor(GameObject root)
        {
            foreach (Renderer rend in root.GetComponentsInChildren<Renderer>(true))
            {
                if (rend == null) continue;
                Material[] mats = rend.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null && mats[i].name == "Mat_TeamColor")
                    {
                        if (_enemyTeamMaterial == null)
                        {
                            _enemyTeamMaterial = new Material(mats[i]);
                            _enemyTeamMaterial.name = "Mat_TeamColor_Enemy";
                            _enemyTeamMaterial.color = new Color(0.85f, 0.16f, 0.16f);
                        }
                        mats[i] = _enemyTeamMaterial;
                        changed = true;
                    }
                }
                if (changed) rend.sharedMaterials = mats;
            }
        }
    }
}
