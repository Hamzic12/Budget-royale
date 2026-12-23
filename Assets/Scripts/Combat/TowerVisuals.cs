using System.Collections.Generic;
using ClashRoyale.Grid;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Combat
{
    /// <summary>
    /// Builds nicer low-poly Princess and King Tower models from primitives.
    /// Princess Towers are intentionally narrower than their 3x3 tile slot; King Towers are wider/taller.
    /// The builder also hides the old scene placeholder primitives while keeping tower colliders/gameplay.
    /// </summary>
    public static class TowerVisuals
    {
        private static readonly Dictionary<Color, Material> LitCache = new Dictionary<Color, Material>();
        private static readonly Dictionary<Color, Material> UnlitCache = new Dictionary<Color, Material>();

        private static readonly Color StoneLight = new Color(0.66f, 0.67f, 0.70f);
        private static readonly Color StoneMid = new Color(0.51f, 0.53f, 0.59f);
        private static readonly Color StoneDark = new Color(0.34f, 0.36f, 0.42f);
        private static readonly Color Wood = new Color(0.45f, 0.30f, 0.16f);
        private static readonly Color WoodDark = new Color(0.29f, 0.19f, 0.10f);
        private static readonly Color Gold = new Color(0.95f, 0.76f, 0.24f);
        private static readonly Color Iron = new Color(0.22f, 0.23f, 0.27f);
        private static readonly Color Skin = new Color(0.93f, 0.73f, 0.56f);
        private static readonly Color HairBlack = new Color(0.07f, 0.07f, 0.09f);
        private static readonly Color HairGrey = new Color(0.84f, 0.84f, 0.80f);
        private static readonly Color Bone = new Color(0.90f, 0.88f, 0.77f);
        private static readonly Color Black = new Color(0.07f, 0.07f, 0.09f);

        public static void Build(
            TeamSide team,
            bool isKingTower,
            Transform root,
            out Transform turretHead,
            out GameObject kingCannonVisual,
            out Transform firePoint)
        {
            turretHead = null;
            kingCannonVisual = null;
            firePoint = null;
            if (root == null) return;

            RemoveGeneratedVisuals(root);
            HideOldVisuals(root);

            GameObject visuals = new GameObject(isKingTower ? "KingTowerVisual" : "PrincessTowerVisual");
            visuals.transform.SetParent(root, false);

            // Tower roots are unit cubes scaled to their footprint. Counter-scale the authored model
            // and place its origin at the cube bottom so parts can be authored in world/tile units.
            Vector3 rootScale = root.localScale;
            visuals.transform.localPosition = new Vector3(0f, -0.5f, 0f);
            // Towers read a touch smaller than their full tile footprint (0.85x authored size).
            const float TowerVisualScale = 0.85f;
            visuals.transform.localScale = new Vector3(
                InverseScale(rootScale.x) * TowerVisualScale,
                InverseScale(rootScale.y) * TowerVisualScale,
                InverseScale(rootScale.z) * TowerVisualScale);

            Transform model = visuals.transform;
            Color teamColor = team == TeamSide.Player
                ? new Color(0.18f, 0.48f, 0.96f)
                : new Color(0.90f, 0.22f, 0.22f);
            float forward = team == TeamSide.Enemy ? -1f : 1f;

            if (isKingTower)
            {
                BuildKing(model, team, teamColor, forward, out turretHead, out kingCannonVisual, out firePoint);
            }
            else
            {
                BuildPrincess(model, team, teamColor, forward, out turretHead, out firePoint);
            }
        }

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

        private static float InverseScale(float value)
        {
            float abs = Mathf.Abs(value);
            return abs > 0.001f ? 1f / abs : 1f;
        }

        private static void RemoveGeneratedVisuals(Transform root)
        {
            Transform princess = root.Find("PrincessTowerVisual");
            if (princess != null) DestroyGenerated(princess.gameObject);

            Transform king = root.Find("KingTowerVisual");
            if (king != null) DestroyGenerated(king.gameObject);
        }

        private static void DestroyGenerated(GameObject go)
        {
            if (go == null) return;
            go.SetActive(false);
            DestroySafe(go);
        }

        private static void HideOldVisuals(Transform root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null) continue;
                if (IsHealthBarChild(renderer.transform, root)) continue;
                renderer.enabled = false;
            }
        }

        private static bool IsHealthBarChild(Transform current, Transform root)
        {
            while (current != null && current != root)
            {
                if (current.name == "HealthBar") return true;
                current = current.parent;
            }
            return false;
        }

        // ---------------------------------------------------------------- Princess / Archer Tower

        private static void BuildPrincess(
            Transform model,
            TeamSide team,
            Color teamColor,
            float forward,
            out Transform turretHead,
            out Transform firePoint)
        {
            // Narrower than the 3x3 slot (visual width 2.45 max).
            Box("PrincessPlinth", model, new Vector3(0f, 0.11f, 0f), new Vector3(2.45f, 0.22f, 2.45f), StoneDark);
            Box("PrincessStep", model, new Vector3(0f, 0.31f, 0f), new Vector3(2.20f, 0.18f, 2.20f), StoneMid);

            Box("PrincessShaftLower", model, new Vector3(0f, 0.68f, 0f), new Vector3(1.85f, 0.56f, 1.85f), StoneLight);
            Box("PrincessShaftMid", model, new Vector3(0f, 1.24f, 0f), new Vector3(1.70f, 0.56f, 1.70f), StoneMid);
            Box("PrincessShaftUpper", model, new Vector3(0f, 1.73f, 0f), new Vector3(1.55f, 0.42f, 1.55f), StoneLight);

            // Corner stones give the shaft a built-stone silhouette.
            float[] xs = { -0.82f, 0.82f };
            float[] zs = { -0.82f, 0.82f };
            for (int i = 0; i < xs.Length; i++)
            {
                for (int j = 0; j < zs.Length; j++)
                {
                    Box("PrincessCornerStone", model, new Vector3(xs[i], 1.16f, zs[j]), new Vector3(0.20f, 1.52f, 0.20f), StoneDark);
                }
            }

            Box("PrincessTeamBand", model, new Vector3(0f, 1.48f, 0f), new Vector3(1.78f, 0.16f, 1.78f), teamColor);
            Box("PrincessGoldTrim", model, new Vector3(0f, 1.92f, 0f), new Vector3(1.66f, 0.08f, 1.66f), Gold);

            // Door and windows face the enemy lane direction.
            Box("PrincessDoor", model, new Vector3(0f, 0.72f, forward * 0.94f), new Vector3(0.44f, 0.66f, 0.06f), WoodDark);
            Ball("PrincessDoorArch", model, new Vector3(0f, 1.05f, forward * 0.94f), new Vector3(0.44f, 0.22f, 0.06f), WoodDark);
            Ball("PrincessDoorKnob", model, new Vector3(0.14f, 0.72f, forward * 0.99f), Vector3.one * 0.07f, Gold);
            Box("PrincessWindowL", model, new Vector3(-0.87f, 1.25f, 0f), new Vector3(0.05f, 0.30f, 0.36f), Iron);
            Box("PrincessWindowR", model, new Vector3(0.87f, 1.25f, 0f), new Vector3(0.05f, 0.30f, 0.36f), Iron);
            Box("PrincessWindowBack", model, new Vector3(0f, 1.25f, -forward * 0.87f), new Vector3(0.36f, 0.30f, 0.05f), Iron);

            Box("PrincessBannerL", model, new Vector3(-0.58f, 1.18f, forward * 0.89f), new Vector3(0.30f, 0.62f, 0.05f), teamColor);
            Box("PrincessBannerR", model, new Vector3(0.58f, 1.18f, forward * 0.89f), new Vector3(0.30f, 0.62f, 0.05f), teamColor);

            // Static wooden fighting platform with stone battlements.
            Box("PrincessPlatformTrim", model, new Vector3(0f, 1.99f, 0f), new Vector3(2.20f, 0.12f, 2.20f), StoneDark);
            Box("PrincessPlatform", model, new Vector3(0f, 2.09f, 0f), new Vector3(2.05f, 0.18f, 2.05f), Wood);

            float[] battlementXs = { -0.92f, 0f, 0.92f };
            float[] battlementZs = { -0.92f, 0.92f };
            for (int i = 0; i < battlementXs.Length; i++)
            {
                for (int j = 0; j < battlementZs.Length; j++)
                {
                    Box("PrincessBattlement", model, new Vector3(battlementXs[i], 2.30f, battlementZs[j]), new Vector3(0.26f, 0.30f, 0.24f), StoneMid);
                }
            }
            Box("PrincessBattlement", model, new Vector3(-0.92f, 2.30f, 0f), new Vector3(0.24f, 0.30f, 0.26f), StoneMid);
            Box("PrincessBattlement", model, new Vector3(0.92f, 2.30f, 0f), new Vector3(0.24f, 0.30f, 0.26f), StoneMid);

            // Rotating archer on the platform. The figure itself is grouped so TowerController
            // can animate idle bob/sway and a small recoil when she shoots.
            Transform turret = Empty("PrincessTurret", model, new Vector3(0f, 2.18f, 0f), forward < 0f ? 180f : 0f);
            turretHead = turret;
            Transform figure = Empty("PrincessFigure", turret, Vector3.zero, 0f);

            GameObject fbxFigure = FbxModels.Instantiate("Tower_Princess", figure, team);
            if (fbxFigure != null)
            {
                // Authored full-size figure; scale down to the primitive figure's height.
                fbxFigure.transform.localScale *= 0.75f;
            }
            else
            {
            Tube("PrincessDress", figure, new Vector3(0f, 0.25f, 0f), 0.54f, 0.50f, teamColor);
            Box("PrincessTorso", figure, new Vector3(0f, 0.62f, 0f), new Vector3(0.36f, 0.36f, 0.25f), StoneLight);
            Box("PrincessSash", figure, new Vector3(0f, 0.62f, 0.14f), new Vector3(0.10f, 0.42f, 0.03f), teamColor, Quaternion.Euler(0f, 0f, 35f));
            Pill("PrincessArmL", figure, new Vector3(-0.25f, 0.62f, 0.04f), 0.12f, 0.44f, teamColor, Quaternion.Euler(0f, 0f, 12f));
            Pill("PrincessArmR", figure, new Vector3(0.25f, 0.62f, 0.04f), 0.12f, 0.44f, teamColor, Quaternion.Euler(0f, 0f, -12f));
            Ball("PrincessHandL", figure, new Vector3(-0.31f, 0.43f, 0.08f), Vector3.one * 0.12f, Skin);
            Ball("PrincessHandR", figure, new Vector3(0.31f, 0.43f, 0.08f), Vector3.one * 0.12f, Skin);

            Ball("PrincessHead", figure, new Vector3(0f, 0.96f, 0f), Vector3.one * 0.30f, Skin);
            Ball("PrincessHair", figure, new Vector3(0f, 1.00f, -0.07f), new Vector3(0.33f, 0.29f, 0.27f), HairBlack);
            Ball("PrincessHairL", figure, new Vector3(-0.16f, 0.94f, -0.02f), Vector3.one * 0.15f, HairBlack);
            Ball("PrincessHairR", figure, new Vector3(0.16f, 0.94f, -0.02f), Vector3.one * 0.15f, HairBlack);
            Ball("PrincessEyeL", figure, new Vector3(-0.07f, 0.98f, 0.14f), Vector3.one * 0.045f, Black, null, false, true);
            Ball("PrincessEyeR", figure, new Vector3(0.07f, 0.98f, 0.14f), Vector3.one * 0.045f, Black, null, false, true);
            Tube("PrincessCrown", figure, new Vector3(0f, 1.17f, 0f), 0.27f, 0.10f, Gold);
            Box("PrincessCrownPointL", figure, new Vector3(-0.10f, 1.27f, 0f), new Vector3(0.05f, 0.12f, 0.05f), Gold);
            Box("PrincessCrownPointM", figure, new Vector3(0f, 1.30f, 0f), new Vector3(0.05f, 0.15f, 0.05f), Gold);
            Box("PrincessCrownPointR", figure, new Vector3(0.10f, 1.27f, 0f), new Vector3(0.05f, 0.12f, 0.05f), Gold);

            // Bow held toward the front-left of the rotating turret, pointing forward with
            // the turret: grip bulges toward the enemy (+Z), limbs bend back, string behind
            // the grip, arrow straight ahead over the grip.
            Transform bow = Empty("PrincessBow", figure, new Vector3(-0.38f, 0.62f, 0.20f), 0f);
            Box("BowTop", bow, new Vector3(0f, 0.20f, 0.0f), new Vector3(0.045f, 0.32f, 0.05f), Wood, Quaternion.Euler(-20f, 0f, 0f));
            Box("BowTipU", bow, new Vector3(0f, 0.42f, -0.10f), new Vector3(0.04f, 0.26f, 0.045f), Wood, Quaternion.Euler(-48f, 0f, 0f));
            Box("BowGrip", bow, new Vector3(0f, 0f, 0.06f), new Vector3(0.05f, 0.22f, 0.05f), Wood);
            Box("BowBottom", bow, new Vector3(0f, -0.20f, 0.0f), new Vector3(0.045f, 0.32f, 0.05f), Wood, Quaternion.Euler(20f, 0f, 0f));
            Box("BowTipD", bow, new Vector3(0f, -0.42f, -0.10f), new Vector3(0.04f, 0.26f, 0.045f), Wood, Quaternion.Euler(48f, 0f, 0f));
            Box("BowString", bow, new Vector3(0f, 0f, -0.17f), new Vector3(0.015f, 0.78f, 0.015f), Bone);
            Tube("PrincessArrow", bow, new Vector3(0f, 0f, 0.26f), 0.035f, 0.50f, Wood, Quaternion.Euler(90f, 0f, 0f));
            Box("PrincessArrowTip", bow, new Vector3(0f, 0f, 0.54f), new Vector3(0.05f, 0.05f, 0.16f), StoneDark);

            Tube("PrincessQuiver", figure, new Vector3(0.17f, 0.66f, -0.20f), 0.10f, 0.42f, WoodDark, Quaternion.Euler(0f, 0f, -22f));
            }

            firePoint = Empty("FirePoint", turret, new Vector3(-0.36f, 0.62f, 0.62f), 0f);
        }

        // ---------------------------------------------------------------- King Tower

        private static void BuildKing(
            Transform model,
            TeamSide team,
            Color teamColor,
            float forward,
            out Transform turretHead,
            out GameObject kingCannonVisual,
            out Transform firePoint)
        {
            Box("KingPlinth", model, new Vector3(0f, 0.12f, 0f), new Vector3(3.55f, 0.24f, 3.55f), StoneDark);
            Box("KingStep", model, new Vector3(0f, 0.34f, 0f), new Vector3(3.25f, 0.20f, 3.25f), StoneMid);

            Box("KingShaftLower", model, new Vector3(0f, 0.77f, 0f), new Vector3(2.85f, 0.66f, 2.85f), StoneLight);
            Box("KingShaftMid", model, new Vector3(0f, 1.43f, 0f), new Vector3(2.65f, 0.66f, 2.65f), StoneMid);
            Box("KingShaftUpper", model, new Vector3(0f, 2.03f, 0f), new Vector3(2.45f, 0.54f, 2.45f), StoneLight);

            float[] xs = { -1.28f, 1.28f };
            float[] zs = { -1.28f, 1.28f };
            for (int i = 0; i < xs.Length; i++)
            {
                for (int j = 0; j < zs.Length; j++)
                {
                    Box("KingCornerPillar", model, new Vector3(xs[i], 1.28f, zs[j]), new Vector3(0.28f, 2.28f, 0.28f), StoneDark);
                }
            }

            Box("KingTeamBand", model, new Vector3(0f, 1.74f, 0f), new Vector3(2.76f, 0.20f, 2.76f), teamColor);
            Box("KingGoldTrim", model, new Vector3(0f, 2.34f, 0f), new Vector3(2.58f, 0.09f, 2.58f), Gold);

            Box("KingDoor", model, new Vector3(0f, 0.88f, forward * 1.45f), new Vector3(0.66f, 0.98f, 0.07f), WoodDark);
            Ball("KingDoorArch", model, new Vector3(0f, 1.37f, forward * 1.45f), new Vector3(0.66f, 0.30f, 0.07f), WoodDark);
            Ball("KingDoorKnob", model, new Vector3(0.20f, 0.88f, forward * 1.51f), Vector3.one * 0.08f, Gold);
            Box("KingWindowL", model, new Vector3(-1.34f, 1.35f, 0f), new Vector3(0.05f, 0.36f, 0.48f), Iron);
            Box("KingWindowR", model, new Vector3(1.34f, 1.35f, 0f), new Vector3(0.05f, 0.36f, 0.48f), Iron);
            Box("KingBannerL", model, new Vector3(-0.78f, 1.28f, forward * 1.36f), new Vector3(0.44f, 0.86f, 0.06f), teamColor);
            Box("KingBannerR", model, new Vector3(0.78f, 1.28f, forward * 1.36f), new Vector3(0.44f, 0.86f, 0.06f), teamColor);
            Box("KingBannerTrimL", model, new Vector3(-0.78f, 0.88f, forward * 1.39f), new Vector3(0.44f, 0.07f, 0.06f), Gold);
            Box("KingBannerTrimR", model, new Vector3(0.78f, 0.88f, forward * 1.39f), new Vector3(0.44f, 0.07f, 0.06f), Gold);

            // Wide fighting platform, wooden deck and low battlements.
            Box("KingPlatformTrim", model, new Vector3(0f, 2.43f, 0f), new Vector3(3.45f, 0.14f, 3.45f), StoneDark);
            Box("KingPlatform", model, new Vector3(0f, 2.56f, 0f), new Vector3(3.30f, 0.20f, 3.30f), StoneMid);
            Box("KingDeck", model, new Vector3(0f, 2.69f, 0f), new Vector3(3.05f, 0.08f, 3.05f), Wood);

            float[] edge = { -1.42f, -0.71f, 0f, 0.71f, 1.42f };
            for (int i = 0; i < edge.Length; i++)
            {
                Box("KingBattlement", model, new Vector3(edge[i], 2.82f, -1.42f), new Vector3(0.30f, 0.24f, 0.26f), StoneMid);
                Box("KingBattlement", model, new Vector3(edge[i], 2.82f, 1.42f), new Vector3(0.30f, 0.24f, 0.26f), StoneMid);
                Box("KingBattlement", model, new Vector3(-1.42f, 2.82f, edge[i]), new Vector3(0.26f, 0.24f, 0.30f), StoneMid);
                Box("KingBattlement", model, new Vector3(1.42f, 2.82f, edge[i]), new Vector3(0.26f, 0.24f, 0.30f), StoneMid);
            }

            float[] cornerXs = { -1.42f, 1.42f };
            float[] cornerZs = { -1.42f, 1.42f };
            for (int i = 0; i < cornerXs.Length; i++)
            {
                for (int j = 0; j < cornerZs.Length; j++)
                {
                    Ball("KingCornerFinial", model, new Vector3(cornerXs[i], 3.00f, cornerZs[j]), Vector3.one * 0.13f, Gold);
                }
            }

            // Sleeping/waiting King behind the cannon position (Blender FBX seated king).
            Transform king = Empty("KingFigure", model, new Vector3(0f, 2.73f, -forward * 0.42f), forward < 0f ? 180f : 0f);
            if (FbxModels.Instantiate("King", king, team) == null)
            {
            Tube("KingRobe", king, new Vector3(0f, 0.35f, 0f), 0.78f, 0.70f, teamColor);
            Box("KingTorso", king, new Vector3(0f, 0.92f, 0f), new Vector3(0.64f, 0.55f, 0.42f), StoneDark);
            Box("KingChestTrim", king, new Vector3(0f, 1.05f, 0.22f), new Vector3(0.46f, 0.14f, 0.05f), teamColor);
            Box("KingBelt", king, new Vector3(0f, 0.68f, 0f), new Vector3(0.70f, 0.12f, 0.46f), Gold);
            Pill("KingArmL", king, new Vector3(-0.42f, 0.92f, 0.02f), 0.15f, 0.56f, teamColor, Quaternion.Euler(0f, 0f, 10f));
            Pill("KingArmR", king, new Vector3(0.42f, 0.92f, 0.02f), 0.15f, 0.56f, teamColor, Quaternion.Euler(0f, 0f, -10f));
            Ball("KingHandL", king, new Vector3(-0.48f, 0.66f, 0.05f), Vector3.one * 0.17f, Skin);
            Ball("KingHandR", king, new Vector3(0.48f, 0.66f, 0.05f), Vector3.one * 0.17f, Skin);

            Ball("KingHead", king, new Vector3(0f, 1.36f, 0f), Vector3.one * 0.46f, Skin);
            Box("KingBeard", king, new Vector3(0f, 1.19f, 0.20f), new Vector3(0.40f, 0.34f, 0.14f), HairGrey);
            Box("KingMustacheL", king, new Vector3(-0.11f, 1.30f, 0.24f), new Vector3(0.17f, 0.05f, 0.05f), HairGrey, Quaternion.Euler(0f, 0f, -18f));
            Box("KingMustacheR", king, new Vector3(0.11f, 1.30f, 0.24f), new Vector3(0.17f, 0.05f, 0.05f), HairGrey, Quaternion.Euler(0f, 0f, 18f));
            Box("KingBrowL", king, new Vector3(-0.12f, 1.43f, 0.22f), new Vector3(0.14f, 0.04f, 0.04f), HairGrey, Quaternion.Euler(0f, 0f, 10f));
            Box("KingBrowR", king, new Vector3(0.12f, 1.43f, 0.22f), new Vector3(0.14f, 0.04f, 0.04f), HairGrey, Quaternion.Euler(0f, 0f, -10f));
            Tube("KingCrown", king, new Vector3(0f, 1.66f, 0f), 0.44f, 0.16f, Gold);
            Box("KingCrownPointL", king, new Vector3(-0.14f, 1.82f, 0f), new Vector3(0.07f, 0.18f, 0.07f), Gold);
            Box("KingCrownPointM", king, new Vector3(0f, 1.86f, 0f), new Vector3(0.07f, 0.22f, 0.07f), Gold);
            Box("KingCrownPointR", king, new Vector3(0.14f, 1.82f, 0f), new Vector3(0.07f, 0.18f, 0.07f), Gold);
            Ball("KingCrownGem", king, new Vector3(0f, 1.66f, 0.24f), Vector3.one * 0.09f, teamColor, null, false, true);
            }

            // Cannon that appears/aims only after the King Tower wakes up.
            Transform cannon = Empty("KingCannon", model, new Vector3(0f, 2.73f, forward * 1.02f), forward < 0f ? 180f : 0f);
            turretHead = cannon;
            kingCannonVisual = cannon.gameObject;

            GameObject kingCannonFbx = FbxModels.Instantiate("KingTowerCannon", cannon, team);
            if (kingCannonFbx != null)
            {
                // Authored ~1.0 wide; scale up to the primitive cannon's platform presence.
                // 2.2 * 0.8: King cannon shrunk by 20%.
                kingCannonFbx.transform.localScale *= 1.76f;
                Transform fbxTurret = FindDeep(kingCannonFbx.transform, "Turret");
                if (fbxTurret != null) turretHead = fbxTurret;
                firePoint = Empty("FirePoint", cannon, new Vector3(0f, 0.40f, 1.024f), 0f);
            }
            else
            {
            // King cannon shrunk by 20% (matches the FBX scale above).
            cannon.transform.localScale = Vector3.one * 0.8f;
            Box("KingCannonCarriage", cannon, new Vector3(0f, 0.22f, 0f), new Vector3(0.66f, 0.30f, 0.90f), Iron);
            Box("KingCannonTop", cannon, new Vector3(0f, 0.42f, 0.05f), new Vector3(0.50f, 0.18f, 0.62f), StoneDark);
            Tube("KingCannonWheelL", cannon, new Vector3(-0.40f, 0.21f, -0.05f), 0.42f, 0.12f, WoodDark, Quaternion.Euler(0f, 0f, 90f));
            Tube("KingCannonWheelR", cannon, new Vector3(0.40f, 0.21f, -0.05f), 0.42f, 0.12f, WoodDark, Quaternion.Euler(0f, 0f, 90f));
            Tube("KingCannonBarrel", cannon, new Vector3(0f, 0.48f, 0.50f), 0.27f, 1.15f, Iron, Quaternion.Euler(90f, 0f, 0f));
            Tube("KingCannonBand", cannon, new Vector3(0f, 0.48f, 0.82f), 0.31f, 0.10f, Gold, Quaternion.Euler(90f, 0f, 0f));
            Tube("KingCannonMuzzle", cannon, new Vector3(0f, 0.48f, 1.08f), 0.36f, 0.20f, Black, Quaternion.Euler(90f, 0f, 0f));
            Ball("KingCannonBreech", cannon, new Vector3(0f, 0.48f, -0.08f), Vector3.one * 0.18f, StoneDark);

            firePoint = Empty("FirePoint", cannon, new Vector3(0f, 0.50f, 1.28f), 0f);
            }
            kingCannonVisual.SetActive(false);
        }

        // ---------------------------------------------------------------- Primitive helpers

        private static Transform Empty(string name, Transform parent, Vector3 pos, float rotY)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
            return go.transform;
        }

        private static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Color color, Quaternion? rot = null)
        {
            return Part(PrimitiveType.Cube, name, parent, pos, size, color, rot, true, false);
        }

        private static GameObject Ball(string name, Transform parent, Vector3 pos, Vector3 scale, Color color, Quaternion? rot = null, bool shadow = true, bool unlit = false)
        {
            return Part(PrimitiveType.Sphere, name, parent, pos, scale, color, rot, shadow, unlit);
        }

        private static GameObject Tube(string name, Transform parent, Vector3 pos, float diameter, float height, Color color, Quaternion? rot = null)
        {
            return Part(PrimitiveType.Cylinder, name, parent, pos, new Vector3(diameter, height * 0.5f, diameter), color, rot, true, false);
        }

        private static GameObject Pill(string name, Transform parent, Vector3 pos, float diameter, float height, Color color, Quaternion? rot = null)
        {
            return Part(PrimitiveType.Capsule, name, parent, pos, new Vector3(diameter, height * 0.5f, diameter), color, rot, true, false);
        }

        private static GameObject Part(
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 pos,
            Vector3 scale,
            Color color,
            Quaternion? rot,
            bool shadow,
            bool unlit)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;

            Collider collider = go.GetComponent<Collider>();
            if (collider != null) DestroySafe(collider);

            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = GetMaterial(color, unlit);
                renderer.shadowCastingMode = shadow
                    ? UnityEngine.Rendering.ShadowCastingMode.On
                    : UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            return go;
        }

        private static void DestroySafe(Object obj)
        {
            if (obj == null) return;

            // Play Mode: defer. Edit Mode (Awake/OnEnable/delayCall): immediate is required there.
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }

        private static Material GetMaterial(Color color, bool unlit)
        {
            Dictionary<Color, Material> cache = unlit ? UnlitCache : LitCache;
            if (cache.TryGetValue(color, out Material cached) && cached != null) return cached;

            Shader shader = unlit
                ? Shader.Find("Unlit/Color") ?? Shader.Find("Standard")
                : Shader.Find("Standard");
            Material material = new Material(shader);
            material.color = color;
            if (!unlit) material.SetFloat("_Glossiness", 0.08f);

            cache[color] = material;
            return material;
        }
    }
}
