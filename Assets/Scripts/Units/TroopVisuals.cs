using System.Collections.Generic;
using ClashRoyale.Grid;
using UnityEngine;

namespace ClashRoyale.Units
{
    /// <summary>
    /// Builds low-poly, primitive-based troop models inspired by the Clash Royale characters.
    /// Team colour is baked into clothing accessories so both sides stay readable.
    /// </summary>
    public static class TroopVisuals
    {
        private static readonly Dictionary<Color, Material> LitCache = new Dictionary<Color, Material>();
        private static readonly Dictionary<Color, Material> UnlitCache = new Dictionary<Color, Material>();
        private static readonly Dictionary<Color, Material> EmissiveCache = new Dictionary<Color, Material>();

        // Shared palette (kept in one place so the whole roster feels consistent).
        private static readonly Color Skin = new Color(0.93f, 0.73f, 0.56f);
        private static readonly Color SkinDark = new Color(0.55f, 0.36f, 0.23f);
        private static readonly Color Steel = new Color(0.62f, 0.66f, 0.74f);
        private static readonly Color SteelDark = new Color(0.33f, 0.37f, 0.45f);
        private static readonly Color SteelBlue = new Color(0.31f, 0.38f, 0.52f);
        private static readonly Color Iron = new Color(0.22f, 0.23f, 0.27f);
        private static readonly Color Gold = new Color(0.95f, 0.76f, 0.24f);
        private static readonly Color Wood = new Color(0.44f, 0.28f, 0.15f);
        private static readonly Color WoodDark = new Color(0.30f, 0.19f, 0.10f);
        private static readonly Color Leather = new Color(0.40f, 0.25f, 0.13f);
        private static readonly Color Bone = new Color(0.90f, 0.88f, 0.77f);
        private static readonly Color Black = new Color(0.07f, 0.07f, 0.09f);
        private static readonly Color HairBrown = new Color(0.34f, 0.21f, 0.11f);
        private static readonly Color HairBlond = new Color(0.85f, 0.69f, 0.36f);
        private static readonly Color HairPurple = new Color(0.48f, 0.30f, 0.68f);
        private static readonly Color GoblinSkin = new Color(0.34f, 0.69f, 0.30f);
        private static readonly Color GoblinDark = new Color(0.19f, 0.43f, 0.17f);
        private static readonly Color Nose = new Color(0.93f, 0.71f, 0.55f);
        private static readonly Color Violet = new Color(0.43f, 0.21f, 0.56f);
        private static readonly Color VioletLight = new Color(0.58f, 0.32f, 0.72f);
        private static readonly Color Ice = new Color(0.78f, 0.92f, 1.00f);
        private static readonly Color IceDeep = new Color(0.48f, 0.76f, 0.94f);
        private static readonly Color Snow = new Color(0.93f, 0.97f, 1.00f);
        private static readonly Color PinkGlow = new Color(1.00f, 0.32f, 0.72f);
        private static readonly Color CyanGlow = new Color(0.35f, 0.90f, 1.00f);

        /// <returns>True when the Blender FBX model was used (authored size, no visualScale).</returns>
        public static bool Build(UnitStats stats, TeamSide team, Transform root)
        {
            if (stats == null || root == null) return false;

            // Blender FBX models first (same node names the animator drives); the
            // primitive builds below remain as fallback for anything unmapped.
            if (FbxModels.TryBuildTroop(stats, team, root)) return true;

            Color teamColor = team == TeamSide.Player
                ? new Color(0.18f, 0.48f, 0.96f)
                : new Color(0.90f, 0.22f, 0.22f);
            Color accent = stats.cardTint;

            switch (stats.unitName)
            {
                case "Knight": BuildKnight(root, teamColor); break;
                case "Musketeer": BuildMusketeer(root, teamColor); break;
                case "Princess": BuildPrincess(root, teamColor); break;
                case "Wizard": BuildWizard(root, teamColor, accent); break;
                case "Witch": BuildWitch(root, teamColor, accent); break;
                case "Hog Rider": BuildHogRider(root, teamColor); break;
                case "P.E.K.K.A": BuildPekka(root, teamColor); break;
                case "Mega Knight": BuildMegaKnight(root, teamColor); break;
                case "Ice Golem": BuildIceGolem(root, teamColor); break;
                case "Ice Spirit": BuildIceSpirit(root); break;
                case "Balloon": BuildBalloon(root, teamColor); break;
                case "Goblin":
                case "Goblin Gang": BuildGoblin(root, teamColor); break;
                case "Spear Goblin": BuildSpearGoblin(root, teamColor); break;
                case "Skeletons": BuildSkeleton(root); break;
                case "Elite Barbarians": BuildBarbarian(root, teamColor, true); break;
                default: BuildBarbarian(root, teamColor, false); break;
            }

            return false;
        }

        public static void ClearMaterialCaches()
        {
            foreach (Material mat in LitCache.Values)
            {
                if (mat != null) Object.Destroy(mat);
            }
            foreach (Material mat in UnlitCache.Values)
            {
                if (mat != null) Object.Destroy(mat);
            }
            foreach (Material mat in EmissiveCache.Values)
            {
                if (mat != null) Object.Destroy(mat);
            }
            LitCache.Clear();
            UnlitCache.Clear();
            EmissiveCache.Clear();
        }

        // ---------------------------------------------------------------- Knights & royals

        private static void BuildKnight(Transform root, Color team)
        {
            AddLegs(root, SteelDark, Leather, 0.17f);
            Box("Torso", root, new Vector3(0f, 0.92f, 0f), new Vector3(0.48f, 0.52f, 0.32f), Steel);
            Box("ChestPlate", root, new Vector3(0f, 1.00f, 0.03f), new Vector3(0.43f, 0.34f, 0.35f), SteelDark);
            Box("Sash", root, new Vector3(0f, 0.98f, 0.19f), new Vector3(0.13f, 0.56f, 0.03f), team, Quaternion.Euler(0f, 0f, 35f));
            Box("Belt", root, new Vector3(0f, 0.67f, 0f), new Vector3(0.52f, 0.09f, 0.35f), team);

            Arms(root, Steel, Skin, 0.31f, 0.98f, 0.22f);

            Ball("Head", root, new Vector3(0f, 1.42f, 0f), Vector3.one * 0.34f, Skin);
            Box("Helmet", root, new Vector3(0f, 1.52f, 0f), new Vector3(0.39f, 0.27f, 0.38f), Steel);
            Box("NoseGuard", root, new Vector3(0f, 1.38f, 0.17f), new Vector3(0.05f, 0.16f, 0.04f), SteelDark);
            Box("BrowL", root, new Vector3(-0.08f, 1.45f, 0.16f), new Vector3(0.09f, 0.035f, 0.03f), HairBlond, Quaternion.Euler(0f, 0f, 10f));
            Box("BrowR", root, new Vector3(0.08f, 1.45f, 0.16f), new Vector3(0.09f, 0.035f, 0.03f), HairBlond, Quaternion.Euler(0f, 0f, -10f));
            Box("MustacheL", root, new Vector3(-0.07f, 1.33f, 0.17f), new Vector3(0.11f, 0.04f, 0.04f), HairBlond, Quaternion.Euler(0f, 0f, -18f));
            Box("MustacheR", root, new Vector3(0.07f, 1.33f, 0.17f), new Vector3(0.11f, 0.04f, 0.04f), HairBlond, Quaternion.Euler(0f, 0f, 18f));

            // Saber gripped in the right hand, tilted forward like a held sword. The whole
            // sword is twisted 90° about the blade axis: sharp edge faces the enemy, flat
            // sides (and the guard) face sideways, ready for a swing rather than a thrust.
            Transform knightSword = WeaponInRightHand(root, 0.22f, Vector3.zero);
            knightSword.localRotation = Quaternion.Euler(38f, 0f, -8f) * Quaternion.Euler(0f, 90f, 0f);
            Tube("SwordGrip", knightSword, Vector3.zero, 0.06f, 0.18f, Wood);
            Box("SwordGuard", knightSword, new Vector3(0f, 0.10f, 0f), new Vector3(0.22f, 0.05f, 0.07f), Gold);
            // Blade turned 90° about its long axis with the whole sword: sharp edge faces the enemy (+Z), flat sides face sideways.
            Box("SwordBlade", knightSword, new Vector3(0f, 0.42f, 0f), new Vector3(0.07f, 0.58f, 0.035f), Steel, Quaternion.Euler(-8f, 0f, 0f));
        }

        private static void BuildMusketeer(Transform root, Color team)
        {
            AddLegs(root, SteelBlue, Leather, 0.16f);
            Box("Tunic", root, new Vector3(0f, 0.93f, 0f), new Vector3(0.44f, 0.5f, 0.3f), SteelBlue);
            Box("ChestCloth", root, new Vector3(0f, 1.0f, 0.16f), new Vector3(0.22f, 0.3f, 0.03f), team);
            Box("Belt", root, new Vector3(0f, 0.68f, 0f), new Vector3(0.47f, 0.08f, 0.32f), Leather);
            Box("Cape", root, new Vector3(0f, 1.0f, -0.21f), new Vector3(0.46f, 0.62f, 0.04f), team, Quaternion.Euler(8f, 0f, 0f));

            Arms(root, SteelBlue, Skin, 0.29f, 1.0f, 0.2f);
            Ball("ShoulderPad", root, new Vector3(-0.32f, 1.16f, 0f), Vector3.one * 0.24f, Steel);

            Ball("Head", root, new Vector3(0f, 1.42f, 0f), Vector3.one * 0.33f, Skin);
            Ball("HairBack", root, new Vector3(0f, 1.42f, -0.14f), new Vector3(0.34f, 0.3f, 0.24f), HairPurple);
            Ball("HairL", root, new Vector3(-0.18f, 1.38f, -0.02f), Vector3.one * 0.19f, HairPurple);
            Ball("HairR", root, new Vector3(0.18f, 1.38f, -0.02f), Vector3.one * 0.19f, HairPurple);
            Ball("HairTop", root, new Vector3(0f, 1.56f, -0.04f), Vector3.one * 0.2f, HairPurple);
            Box("Helmet", root, new Vector3(0f, 1.58f, 0f), new Vector3(0.36f, 0.2f, 0.36f), Steel);
            Box("HelmetBrim", root, new Vector3(0f, 1.49f, 0.12f), new Vector3(0.4f, 0.05f, 0.18f), SteelDark);
            Box("Feather", root, new Vector3(0f, 1.78f, -0.02f), new Vector3(0.05f, 0.26f, 0.1f), team, Quaternion.Euler(18f, 0f, 0f));

            // Blunderbuss held horizontally straight across the chest (muzzle forward);
            // both arms are posed forward in UnitController so the hands grip it.
            Transform musket = Empty("MusketGroup", root, Vector3.zero);
            Tube("MusketBarrel", musket, new Vector3(0.06f, 1.0f, 0.3f), 0.09f, 0.95f, SteelDark, Quaternion.Euler(68f, 0f, 0f));
            Box("MusketStock", musket, new Vector3(0.06f, 0.71f, 0.02f), new Vector3(0.12f, 0.3f, 0.14f), Wood, Quaternion.Euler(-22f, 0f, 0f));
            Tube("MusketBand", musket, new Vector3(0.06f, 1.12f, 0.5f), 0.12f, 0.06f, Gold, Quaternion.Euler(68f, 0f, 0f));
        }

        private static void BuildPrincess(Transform root, Color team)
        {
            Tube("Dress", root, new Vector3(0f, 0.34f, 0f), 0.58f, 0.52f, team);
            Box("Chest", root, new Vector3(0f, 0.78f, 0f), new Vector3(0.38f, 0.38f, 0.26f), Steel);
            Box("Belt", root, new Vector3(0f, 0.58f, 0f), new Vector3(0.44f, 0.08f, 0.3f), Gold);
            Box("Collar", root, new Vector3(0f, 0.95f, 0f), new Vector3(0.3f, 0.08f, 0.22f), team);

            Arms(root, team, Skin, 0.24f, 0.85f, 0.18f);

            Ball("Head", root, new Vector3(0f, 1.22f, 0f), Vector3.one * 0.31f, Skin);
            Ball("Hair", root, new Vector3(0f, 1.27f, -0.08f), new Vector3(0.34f, 0.3f, 0.27f), Black);
            Ball("HairSideL", root, new Vector3(-0.16f, 1.2f, -0.02f), Vector3.one * 0.15f, Black);
            Ball("HairSideR", root, new Vector3(0.16f, 1.2f, -0.02f), Vector3.one * 0.15f, Black);
            Tube("Crown", root, new Vector3(0f, 1.43f, 0f), 0.27f, 0.1f, Gold);
            Box("CrownPointL", root, new Vector3(-0.1f, 1.52f, 0f), new Vector3(0.05f, 0.12f, 0.05f), Gold);
            Box("CrownPointM", root, new Vector3(0f, 1.55f, 0f), new Vector3(0.05f, 0.16f, 0.05f), Gold);
            Box("CrownPointR", root, new Vector3(0.1f, 1.52f, 0f), new Vector3(0.05f, 0.12f, 0.05f), Gold);

            // Bow in the left hand.
            Box("BowTop", root, new Vector3(-0.38f, 1.08f, 0.2f), new Vector3(0.04f, 0.34f, 0.05f), Wood, Quaternion.Euler(0f, 0f, 28f));
            Box("BowGrip", root, new Vector3(-0.44f, 0.87f, 0.2f), new Vector3(0.045f, 0.22f, 0.05f), Wood);
            Box("BowBottom", root, new Vector3(-0.38f, 0.66f, 0.2f), new Vector3(0.04f, 0.34f, 0.05f), Wood, Quaternion.Euler(0f, 0f, -28f));
            Box("BowString", root, new Vector3(-0.31f, 0.87f, 0.2f), new Vector3(0.015f, 0.78f, 0.015f), Bone);

            // Quiver on the back.
            Tube("Quiver", root, new Vector3(0.16f, 1.0f, -0.22f), 0.11f, 0.42f, Leather, Quaternion.Euler(0f, 0f, -22f));
            Box("ArrowShaft", root, new Vector3(0.07f, 1.24f, -0.24f), new Vector3(0.02f, 0.22f, 0.02f), Wood);
            Box("ArrowFletch", root, new Vector3(0.07f, 1.36f, -0.24f), new Vector3(0.06f, 0.07f, 0.02f), team);
        }

        private static void BuildWizard(Transform root, Color team, Color accent)
        {
            Tube("Robe", root, new Vector3(0f, 0.42f, 0f), 0.52f, 0.68f, team);
            Box("RobeFront", root, new Vector3(0f, 0.55f, 0.18f), new Vector3(0.22f, 0.5f, 0.04f), team);
            Box("Shirt", root, new Vector3(0f, 0.98f, 0f), new Vector3(0.4f, 0.4f, 0.27f), HairBrown);
            Box("Belt", root, new Vector3(0f, 0.76f, 0f), new Vector3(0.46f, 0.09f, 0.3f), WoodDark);

            Arms(root, team, Skin, 0.28f, 0.98f, 0.2f);

            Ball("Head", root, new Vector3(0f, 1.41f, 0f), Vector3.one * 0.33f, Skin);
            Ball("Hair", root, new Vector3(0f, 1.47f, -0.07f), new Vector3(0.36f, 0.3f, 0.29f), HairBrown);
            Box("BrowL", root, new Vector3(-0.08f, 1.45f, 0.16f), new Vector3(0.09f, 0.03f, 0.03f), HairBrown, Quaternion.Euler(0f, 0f, 8f));
            Box("BrowR", root, new Vector3(0.08f, 1.45f, 0.16f), new Vector3(0.09f, 0.03f, 0.03f), HairBrown, Quaternion.Euler(0f, 0f, -8f));
            Box("Goatee", root, new Vector3(0f, 1.28f, 0.15f), new Vector3(0.1f, 0.12f, 0.06f), HairBrown);

            // Fireball in the right hand.
            Glow("FireOrb", root, new Vector3(0.32f, 1.0f, 0.28f), Vector3.one * 0.2f, accent);
            Glow("FireCore", root, new Vector3(0.32f, 1.0f, 0.28f), Vector3.one * 0.11f, new Color(1f, 0.85f, 0.3f));
        }

        private static void BuildWitch(Transform root, Color team, Color accent)
        {
            Tube("Dress", root, new Vector3(0f, 0.32f, 0f), 0.54f, 0.46f, team);
            Ball("Robe", root, new Vector3(0f, 0.62f, 0f), new Vector3(0.55f, 0.45f, 0.42f), Violet);
            Box("Top", root, new Vector3(0f, 0.95f, 0f), new Vector3(0.38f, 0.36f, 0.25f), SteelDark);
            Box("Belt", root, new Vector3(0f, 0.75f, 0f), new Vector3(0.44f, 0.08f, 0.3f), Gold);
            Ball("BeltSkull", root, new Vector3(0f, 0.75f, 0.17f), Vector3.one * 0.12f, Bone);

            Arms(root, VioletLight, team, 0.27f, 0.96f, 0.2f);
            Ball("SkullL", root, new Vector3(-0.27f, 1.14f, 0.12f), Vector3.one * 0.16f, Bone);
            Ball("SkullR", root, new Vector3(0.27f, 1.14f, 0.12f), Vector3.one * 0.16f, Bone);

            Ball("Head", root, new Vector3(0f, 1.38f, 0f), Vector3.one * 0.33f, new Color(0.88f, 0.76f, 0.72f));
            Ball("Hair", root, new Vector3(0f, 1.45f, -0.08f), new Vector3(0.37f, 0.33f, 0.3f), Black);
            Ball("EyeL", root, new Vector3(-0.08f, 1.4f, 0.15f), Vector3.one * 0.055f, PinkGlow, null, false);
            Ball("EyeR", root, new Vector3(0.08f, 1.4f, 0.15f), Vector3.one * 0.055f, PinkGlow, null, false);
            Box("Lips", root, new Vector3(0f, 1.3f, 0.16f), new Vector3(0.1f, 0.035f, 0.03f), new Color(0.36f, 0.12f, 0.3f));

            // Ram-skull staff.
            Tube("Staff", root, new Vector3(0.38f, 0.9f, 0.12f), 0.06f, 1.45f, WoodDark);
            Ball("StaffSkull", root, new Vector3(0.38f, 1.68f, 0.12f), Vector3.one * 0.22f, Bone);
            Tube("HornL", root, new Vector3(0.28f, 1.73f, 0.12f), 0.05f, 0.16f, Gold, Quaternion.Euler(0f, 0f, 55f));
            Tube("HornR", root, new Vector3(0.48f, 1.73f, 0.12f), 0.05f, 0.16f, Gold, Quaternion.Euler(0f, 0f, -55f));
            Glow("StaffGlow", root, new Vector3(0.38f, 1.7f, 0.23f), Vector3.one * 0.08f, accent);
        }

        // ---------------------------------------------------------------- Heavy hitters

        private static void BuildHogRider(Transform root, Color team)
        {
            // Hog.
            Pill("HogBody", root, new Vector3(0f, 0.62f, 0.02f), 0.58f, 1.15f, new Color(0.46f, 0.36f, 0.30f), Quaternion.Euler(90f, 0f, 0f));
            Ball("HogHead", root, new Vector3(0f, 0.66f, 0.62f), Vector3.one * 0.48f, new Color(0.43f, 0.33f, 0.27f));
            Tube("Snout", root, new Vector3(0f, 0.58f, 0.85f), 0.26f, 0.22f, new Color(0.72f, 0.48f, 0.43f), Quaternion.Euler(90f, 0f, 0f));
            Box("NostrilL", root, new Vector3(-0.06f, 0.58f, 0.97f), new Vector3(0.035f, 0.035f, 0.02f), Black);
            Box("NostrilR", root, new Vector3(0.06f, 0.58f, 0.97f), new Vector3(0.035f, 0.035f, 0.02f), Black);
            Tube("TuskL", root, new Vector3(-0.18f, 0.6f, 0.88f), 0.045f, 0.2f, Bone, Quaternion.Euler(0f, 0f, 35f));
            Tube("TuskR", root, new Vector3(0.18f, 0.6f, 0.88f), 0.045f, 0.2f, Bone, Quaternion.Euler(0f, 0f, -35f));
            Ball("HogEyeL", root, new Vector3(-0.15f, 0.74f, 0.84f), Vector3.one * 0.05f, Black, null, false);
            Ball("HogEyeR", root, new Vector3(0.15f, 0.74f, 0.84f), Vector3.one * 0.05f, Black, null, false);
            Box("HogEarL", root, new Vector3(-0.2f, 0.88f, 0.6f), new Vector3(0.1f, 0.14f, 0.06f), new Color(0.42f, 0.32f, 0.26f), Quaternion.Euler(0f, 0f, 25f));
            Box("HogEarR", root, new Vector3(0.2f, 0.88f, 0.6f), new Vector3(0.1f, 0.14f, 0.06f), new Color(0.42f, 0.32f, 0.26f), Quaternion.Euler(0f, 0f, -25f));
            AddHogLegs(root);
            Box("Saddle", root, new Vector3(0f, 0.92f, 0.02f), new Vector3(0.52f, 0.1f, 0.5f), team);
            Box("Bridle", root, new Vector3(0f, 0.62f, 0.78f), new Vector3(0.34f, 0.06f, 0.06f), Leather);

            // Rider.
            Box("Loincloth", root, new Vector3(0f, 1.02f, 0f), new Vector3(0.38f, 0.2f, 0.28f), Leather);
            Box("Torso", root, new Vector3(0f, 1.3f, 0f), new Vector3(0.42f, 0.42f, 0.27f), SkinDark);
            Box("RiderBelt", root, new Vector3(0f, 1.1f, 0f), new Vector3(0.45f, 0.1f, 0.3f), team);
            Arms(root, SkinDark, SkinDark, 0.26f, 1.3f, 0.2f);
            Ball("WristL", root, new Vector3(-0.31f, 1.12f, 0.03f), Vector3.one * 0.11f, team);
            Ball("WristR", root, new Vector3(0.31f, 1.12f, 0.03f), Vector3.one * 0.11f, team);

            Ball("RiderHead", root, new Vector3(0f, 1.7f, 0f), Vector3.one * 0.32f, SkinDark);
            Box("Mohawk", root, new Vector3(0f, 1.9f, -0.02f), new Vector3(0.09f, 0.18f, 0.28f), Black);
            Box("Beard", root, new Vector3(0f, 1.58f, 0.13f), new Vector3(0.2f, 0.12f, 0.08f), Black);
            Ball("Earring", root, new Vector3(-0.16f, 1.64f, 0f), Vector3.one * 0.05f, Gold, null, false);

            // War hammer gripped in the rider's right hand, tilted forward like a held weapon.
            Transform hammer = WeaponInRightHand(root, 0.2f, Vector3.zero);
            hammer.localRotation = Quaternion.Euler(30f, 0f, -8f);
            Tube("HammerHandle", hammer, new Vector3(0.04f, 0.27f, 0f), 0.055f, 0.6f, Wood, Quaternion.Euler(0f, 0f, -12f));
            Box("HammerHead", hammer, new Vector3(0.11f, 0.60f, -0.02f), new Vector3(0.3f, 0.24f, 0.24f), SteelDark, Quaternion.Euler(0f, 0f, -12f));
            Box("HammerBandL", hammer, new Vector3(-0.01f, 0.60f, -0.02f), new Vector3(0.05f, 0.26f, 0.26f), Gold, Quaternion.Euler(0f, 0f, -12f));
            Box("HammerBandR", hammer, new Vector3(0.23f, 0.60f, -0.02f), new Vector3(0.05f, 0.26f, 0.26f), Gold, Quaternion.Euler(0f, 0f, -12f));
        }

        private static void BuildPekka(Transform root, Color team)
        {
            AddLegs(root, SteelDark, Iron, 0.22f);
            Box("Torso", root, new Vector3(0f, 0.95f, 0f), new Vector3(0.6f, 0.58f, 0.4f), SteelBlue);
            Box("ChestPlate", root, new Vector3(0f, 1.02f, 0.04f), new Vector3(0.52f, 0.4f, 0.42f), SteelDark);
            Box("Belt", root, new Vector3(0f, 0.68f, 0f), new Vector3(0.64f, 0.1f, 0.42f), Iron);
            Ball("PauldronL", root, new Vector3(-0.38f, 1.22f, 0f), Vector3.one * 0.34f, SteelDark);
            Ball("PauldronR", root, new Vector3(0.38f, 1.22f, 0f), Vector3.one * 0.34f, SteelDark);
            Arms(root, SteelBlue, SteelDark, 0.34f, 1.0f, 0.24f);

            Ball("Head", root, new Vector3(0f, 1.56f, 0f), new Vector3(0.46f, 0.4f, 0.44f), SteelDark);
            Box("Visor", root, new Vector3(0f, 1.52f, 0.2f), new Vector3(0.34f, 0.1f, 0.06f), Iron);
            Ball("EyeL", root, new Vector3(-0.09f, 1.55f, 0.22f), Vector3.one * 0.07f, team, null, false);
            Ball("EyeR", root, new Vector3(0.09f, 1.55f, 0.22f), Vector3.one * 0.07f, team, null, false);
            Tube("HornL", root, new Vector3(-0.24f, 1.84f, 0f), 0.07f, 0.32f, team, Quaternion.Euler(0f, 0f, 32f));
            Tube("HornR", root, new Vector3(0.24f, 1.84f, 0f), 0.07f, 0.32f, team, Quaternion.Euler(0f, 0f, -32f));

            // Huge two-handed sword with a glowing purple-pink blade. Parented to the right arm
            // (offset to the centre-front grip spot) so both arms can swing it as one piece.
            Transform pekkaSword = WeaponInRightHand(root, 0.24f, new Vector3(-0.20f, 0.24f, 0.26f));
            pekkaSword.localRotation = Quaternion.Euler(32f, 0f, -18f) * Quaternion.Euler(0f, 90f, 0f);
            Tube("SwordGrip", pekkaSword, Vector3.zero, 0.08f, 0.30f, WoodDark);
            Box("SwordGuard", pekkaSword, new Vector3(0f, 0.18f, 0f), new Vector3(0.42f, 0.08f, 0.10f), Gold);
            Box("SwordBlade", pekkaSword, new Vector3(0f, 0.70f, 0f), new Vector3(0.14f, 0.95f, 0.05f), new Color(0.85f, 0.35f, 0.95f), null, true, true);
        }

        private static void BuildMegaKnight(Transform root, Color team)
        {
            AddLegs(root, Iron, SteelDark, 0.24f);
            Box("Torso", root, new Vector3(0f, 1.0f, 0f), new Vector3(0.7f, 0.62f, 0.46f), Iron);
            Box("ChestPlate", root, new Vector3(0f, 1.08f, 0.04f), new Vector3(0.6f, 0.42f, 0.48f), SteelDark);
            Box("ChestTrim", root, new Vector3(0f, 1.2f, 0.26f), new Vector3(0.4f, 0.06f, 0.04f), team);
            Box("Belt", root, new Vector3(0f, 0.7f, 0f), new Vector3(0.72f, 0.1f, 0.48f), SteelDark);
            Ball("PauldronL", root, new Vector3(-0.5f, 1.32f, 0f), Vector3.one * 0.46f, SteelDark);
            Ball("PauldronR", root, new Vector3(0.5f, 1.32f, 0f), Vector3.one * 0.46f, SteelDark);
            // Shoulder-pivoted arm groups so the iron fists can rise overhead and slam down.
            MegaFistArm(root, -1, team);
            MegaFistArm(root, 1, team);

            Ball("Head", root, new Vector3(0f, 1.66f, 0f), new Vector3(0.5f, 0.44f, 0.48f), SteelDark);
            Box("Visor", root, new Vector3(0f, 1.62f, 0.23f), new Vector3(0.38f, 0.11f, 0.06f), Iron);
            Ball("EyeL", root, new Vector3(-0.1f, 1.65f, 0.25f), Vector3.one * 0.075f, team, null, false);
            Ball("EyeR", root, new Vector3(0.1f, 1.65f, 0.25f), Vector3.one * 0.075f, team, null, false);
            Box("BrowL", root, new Vector3(-0.11f, 1.74f, 0.22f), new Vector3(0.13f, 0.035f, 0.04f), Black, Quaternion.Euler(0f, 0f, -12f));
            Box("BrowR", root, new Vector3(0.11f, 1.74f, 0.22f), new Vector3(0.13f, 0.035f, 0.04f), Black, Quaternion.Euler(0f, 0f, 12f));
            Box("Feather", root, new Vector3(0f, 2.02f, -0.04f), new Vector3(0.06f, 0.34f, 0.12f), team, Quaternion.Euler(16f, 0f, 0f));
            Box("FeatherTip", root, new Vector3(0f, 2.2f, -0.1f), new Vector3(0.05f, 0.12f, 0.09f), Gold, Quaternion.Euler(22f, 0f, 0f));
        }

        /// <summary>
        /// Mega Knight's arm: one thick straight arm hanging from the shoulder (slightly
        /// outward), with a plated bracer around the forearm and wrist, and the huge iron
        /// ball fist sitting at the very end of the arm, down low. Built inside an
        /// ArmGroupL / ArmGroupR pivot at the shoulder so the whole arm swings as one piece.
        /// </summary>
        private static void MegaFistArm(Transform root, int side, Color team)
        {
            string tag = side < 0 ? "L" : "R";
            Transform arm = Empty("ArmGroup" + tag, root, new Vector3(0.5f * side, 1.32f, 0f));
            float x = 0.04f * side; // arm axis, straight down and very slightly outward

            // One continuous thick arm from shoulder to wrist (no segmented pieces).
            Pill("Arm" + tag, arm, new Vector3(x, -0.32f, 0f), 0.32f, 0.68f, Iron);
            // Plated bracer sleeve around the lower forearm.
            Tube("Bracer" + tag, arm, new Vector3(x, -0.50f, 0f), 0.40f, 0.24f, SteelDark);

            // Team-coloured wrist wrap, then the fist ball at the bottom end of the arm.
            Tube("Wrist" + tag, arm, new Vector3(x, -0.66f, 0.01f), 0.38f, 0.08f, team);
            Ball("Fist" + tag, arm, new Vector3(x, -0.84f, 0.03f), Vector3.one * 0.48f, SteelDark);
            Box("Knuckle" + tag, arm, new Vector3(x, -0.80f, 0.25f), new Vector3(0.32f, 0.26f, 0.06f), Steel);
            Box("KnuckleLow" + tag, arm, new Vector3(x, -0.97f, 0.22f), new Vector3(0.27f, 0.10f, 0.05f), Steel);
            Box("RivetIn" + tag, arm, new Vector3(x - 0.20f * side, -0.86f, 0.10f), Vector3.one * 0.07f, Steel);
            Box("RivetOut" + tag, arm, new Vector3(x + 0.20f * side, -0.86f, 0.10f), Vector3.one * 0.07f, Steel);
        }

        // ---------------------------------------------------------------- Ice & air

        private static void BuildIceGolem(Transform root, Color team)
        {
            AddLegs(root, IceDeep, Snow, 0.2f);
            Ball("Body", root, new Vector3(0f, 0.72f, 0f), new Vector3(0.86f, 0.92f, 0.72f), Snow);
            Ball("Chest", root, new Vector3(0f, 1.06f, 0f), new Vector3(0.6f, 0.55f, 0.5f), Ice);
            Ball("Head", root, new Vector3(0f, 1.34f, 0.04f), new Vector3(0.46f, 0.4f, 0.42f), Snow);
            Ball("EyeL", root, new Vector3(-0.1f, 1.36f, 0.2f), Vector3.one * 0.075f, team, null, false);
            Ball("EyeR", root, new Vector3(0.1f, 1.36f, 0.2f), Vector3.one * 0.075f, team, null, false);
            Ball("CoalNose", root, new Vector3(0f, 1.25f, 0.22f), Vector3.one * 0.08f, Black);
            // Thick straight arms ending in big boxy ice gauntlets (not balls), shoulder-pivoted
            // so both arms can rise overhead and slam down Mega-Knight style.
            Transform iceArmL = Empty("ArmL", root, new Vector3(-0.42f, 1.08f, 0f));
            Pill("ArmLMesh", iceArmL, new Vector3(-0.03f, -0.24f, 0.01f), 0.30f, 0.52f, Ice);
            Tube("WristL", iceArmL, new Vector3(-0.04f, -0.50f, 0.02f), 0.40f, 0.08f, IceDeep);
            Box("GauntletL", iceArmL, new Vector3(-0.04f, -0.68f, 0.04f), new Vector3(0.42f, 0.40f, 0.44f), Ice);
            Box("KnuckleL", iceArmL, new Vector3(-0.04f, -0.64f, 0.27f), new Vector3(0.34f, 0.26f, 0.06f), IceDeep);
            Box("KnuckleLowL", iceArmL, new Vector3(-0.04f, -0.80f, 0.24f), new Vector3(0.28f, 0.10f, 0.05f), IceDeep);

            Transform iceArmR = Empty("ArmR", root, new Vector3(0.42f, 1.08f, 0f));
            Pill("ArmRMesh", iceArmR, new Vector3(0.03f, -0.24f, 0.01f), 0.30f, 0.52f, Ice);
            Tube("WristR", iceArmR, new Vector3(0.04f, -0.50f, 0.02f), 0.40f, 0.08f, IceDeep);
            Box("GauntletR", iceArmR, new Vector3(0.04f, -0.68f, 0.04f), new Vector3(0.42f, 0.40f, 0.44f), Ice);
            Box("KnuckleR", iceArmR, new Vector3(0.04f, -0.64f, 0.27f), new Vector3(0.34f, 0.26f, 0.06f), IceDeep);
            Box("KnuckleLowR", iceArmR, new Vector3(0.04f, -0.80f, 0.24f), new Vector3(0.28f, 0.10f, 0.05f), IceDeep);

            // Ice crystals and coal spine.
            Box("CrystalL", root, new Vector3(-0.18f, 1.58f, 0f), new Vector3(0.08f, 0.28f, 0.08f), IceDeep, Quaternion.Euler(0f, 0f, 18f));
            Box("CrystalM", root, new Vector3(0f, 1.66f, -0.02f), new Vector3(0.09f, 0.34f, 0.09f), IceDeep, Quaternion.Euler(4f, 0f, 0f));
            Box("CrystalR", root, new Vector3(0.18f, 1.58f, 0f), new Vector3(0.08f, 0.28f, 0.08f), IceDeep, Quaternion.Euler(0f, 0f, -18f));
            Box("Coal1", root, new Vector3(0f, 1.18f, -0.24f), new Vector3(0.09f, 0.09f, 0.07f), Black);
            Box("Coal2", root, new Vector3(0f, 0.98f, -0.34f), new Vector3(0.08f, 0.08f, 0.07f), Black);
            Box("Coal3", root, new Vector3(0f, 0.78f, -0.36f), new Vector3(0.07f, 0.07f, 0.06f), Black);
        }

        private static void BuildIceSpirit(Transform root)
        {
            Ball("Body", root, new Vector3(0f, 0.34f, 0f), new Vector3(0.52f, 0.5f, 0.5f), Snow);
            Ball("EyeL", root, new Vector3(-0.08f, 0.38f, 0.22f), Vector3.one * 0.07f, CyanGlow, null, false);
            Ball("EyeR", root, new Vector3(0.08f, 0.38f, 0.22f), Vector3.one * 0.07f, CyanGlow, null, false);
            Box("Mouth", root, new Vector3(0f, 0.27f, 0.24f), new Vector3(0.12f, 0.05f, 0.03f), IceDeep);
            Ball("ArmL", root, new Vector3(-0.3f, 0.34f, 0f), new Vector3(0.13f, 0.22f, 0.13f), Ice);
            Ball("ArmR", root, new Vector3(0.3f, 0.34f, 0f), new Vector3(0.13f, 0.22f, 0.13f), Ice);
            Box("LegL", root, new Vector3(-0.11f, 0.08f, 0f), new Vector3(0.12f, 0.16f, 0.14f), Ice);
            Box("LegR", root, new Vector3(0.11f, 0.08f, 0f), new Vector3(0.12f, 0.16f, 0.14f), Ice);
            Box("CrystalL", root, new Vector3(-0.12f, 0.64f, 0f), new Vector3(0.06f, 0.2f, 0.06f), IceDeep, Quaternion.Euler(0f, 0f, 20f));
            Box("CrystalM", root, new Vector3(0f, 0.7f, -0.02f), new Vector3(0.07f, 0.24f, 0.07f), IceDeep);
            Box("CrystalR", root, new Vector3(0.12f, 0.64f, 0f), new Vector3(0.06f, 0.2f, 0.06f), IceDeep, Quaternion.Euler(0f, 0f, -20f));
        }

        private static void BuildBalloon(Transform root, Color team)
        {
            // Basket at the bottom so the visual root can lift the whole balloon.
            Box("Basket", root, new Vector3(0f, 0.28f, 0f), new Vector3(0.5f, 0.34f, 0.42f), Wood);
            Box("BasketRim", root, new Vector3(0f, 0.45f, 0f), new Vector3(0.56f, 0.07f, 0.48f), WoodDark);
            Ball("SackL", root, new Vector3(-0.12f, 0.38f, 0f), Vector3.one * 0.18f, Leather);
            Ball("SackR", root, new Vector3(0.12f, 0.38f, 0f), Vector3.one * 0.15f, WoodDark);

            // Bomber pilot.
            Ball("PilotHead", root, new Vector3(0f, 0.6f, 0.02f), Vector3.one * 0.2f, Bone);
            Ball("PilotEyeL", root, new Vector3(-0.05f, 0.62f, 0.11f), Vector3.one * 0.04f, Black, null, false);
            Ball("PilotEyeR", root, new Vector3(0.05f, 0.62f, 0.11f), Vector3.one * 0.04f, Black, null, false);
            Box("PilotBody", root, new Vector3(0f, 0.47f, 0f), new Vector3(0.22f, 0.15f, 0.16f), Iron);
            Ball("Bomb", root, new Vector3(0.18f, 0.5f, 0.14f), Vector3.one * 0.13f, Black);
            Tube("Fuse", root, new Vector3(0.18f, 0.58f, 0.14f), 0.025f, 0.1f, Wood, Quaternion.Euler(0f, 0f, 30f));

            // Team-coloured envelope with gold bands and ropes.
            Ball("Envelope", root, new Vector3(0f, 1.15f, 0f), new Vector3(0.85f, 1.0f, 0.85f), team);
            Ball("EnvelopeTop", root, new Vector3(0f, 1.45f, 0f), new Vector3(0.55f, 0.42f, 0.55f), team);
            Tube("Band", root, new Vector3(0f, 1.05f, 0f), 0.82f, 0.07f, Gold);
            Tube("BandTop", root, new Vector3(0f, 1.36f, 0f), 0.62f, 0.06f, Gold);
            Tube("RopeL", root, new Vector3(-0.2f, 0.7f, 0f), 0.025f, 0.5f, WoodDark, Quaternion.Euler(0f, 0f, 18f));
            Tube("RopeR", root, new Vector3(0.2f, 0.7f, 0f), 0.025f, 0.5f, WoodDark, Quaternion.Euler(0f, 0f, -18f));
            Tube("RopeF", root, new Vector3(0f, 0.7f, 0.18f), 0.025f, 0.5f, WoodDark, Quaternion.Euler(18f, 0f, 0f));
            Tube("RopeB", root, new Vector3(0f, 0.7f, -0.18f), 0.025f, 0.5f, WoodDark, Quaternion.Euler(-18f, 0f, 0f));
        }

        // ---------------------------------------------------------------- Goblins & undead

        private static void BuildGoblin(Transform root, Color team)
        {
            AddLegs(root, new Color(0.33f, 0.23f, 0.10f), Leather, 0.13f, 0.4f);
            Box("Torso", root, new Vector3(0f, 0.62f, 0f), new Vector3(0.32f, 0.32f, 0.23f), GoblinSkin);
            Box("SuspenderL", root, new Vector3(-0.08f, 0.7f, 0.12f), new Vector3(0.05f, 0.26f, 0.02f), team);
            Box("SuspenderR", root, new Vector3(0.08f, 0.7f, 0.12f), new Vector3(0.05f, 0.26f, 0.02f), team);
            Box("Belt", root, new Vector3(0f, 0.5f, 0f), new Vector3(0.34f, 0.06f, 0.25f), team);
            Arms(root, GoblinSkin, GoblinSkin, 0.21f, 0.68f, 0.12f);
            Ball("WristL", root, new Vector3(-0.24f, 0.55f, 0.02f), Vector3.one * 0.08f, team);
            Ball("WristR", root, new Vector3(0.24f, 0.55f, 0.02f), Vector3.one * 0.08f, team);

            Ball("Head", root, new Vector3(0f, 0.96f, 0f), Vector3.one * 0.38f, GoblinSkin);
            Ball("EarL", root, new Vector3(-0.23f, 1.02f, -0.02f), new Vector3(0.2f, 0.07f, 0.1f), GoblinSkin, Quaternion.Euler(0f, 0f, 28f));
            Ball("EarR", root, new Vector3(0.23f, 1.02f, -0.02f), new Vector3(0.2f, 0.07f, 0.1f), GoblinSkin, Quaternion.Euler(0f, 0f, -28f));
            Ball("Nose", root, new Vector3(0f, 0.9f, 0.2f), Vector3.one * 0.13f, Nose);
            Ball("EyeL", root, new Vector3(-0.09f, 1.0f, 0.16f), Vector3.one * 0.05f, Black, null, false);
            Ball("EyeR", root, new Vector3(0.09f, 1.0f, 0.16f), Vector3.one * 0.05f, Black, null, false);
            Box("BrowL", root, new Vector3(-0.09f, 1.07f, 0.15f), new Vector3(0.09f, 0.03f, 0.03f), GoblinDark, Quaternion.Euler(0f, 0f, -12f));
            Box("BrowR", root, new Vector3(0.09f, 1.07f, 0.15f), new Vector3(0.09f, 0.03f, 0.03f), GoblinDark, Quaternion.Euler(0f, 0f, 12f));

            // Dagger gripped in the right hand, tilted forward like a held blade.
            Transform dagger = WeaponInRightHand(root, 0.12f, Vector3.zero);
            dagger.localRotation = Quaternion.Euler(40f, 0f, -8f);
            Tube("DaggerGrip", dagger, Vector3.zero, 0.045f, 0.14f, WoodDark);
            Box("DaggerBlade", dagger, new Vector3(0f, 0.20f, 0f), new Vector3(0.04f, 0.24f, 0.025f), new Color(0.60f, 0.80f, 0.65f));
        }

        private static void BuildSpearGoblin(Transform root, Color team)
        {
            AddLegs(root, new Color(0.33f, 0.23f, 0.10f), Leather, 0.12f, 0.48f, 0.13f);
            Box("Torso", root, new Vector3(0f, 0.72f, 0f), new Vector3(0.27f, 0.36f, 0.2f), GoblinSkin);
            Box("Belt", root, new Vector3(0f, 0.56f, 0f), new Vector3(0.3f, 0.06f, 0.22f), team);
            Arms(root, GoblinSkin, GoblinSkin, 0.19f, 0.78f, 0.1f);

            Ball("Head", root, new Vector3(0f, 1.13f, 0f), Vector3.one * 0.31f, GoblinSkin);
            Ball("EarL", root, new Vector3(-0.2f, 1.18f, -0.02f), new Vector3(0.2f, 0.06f, 0.09f), GoblinSkin, Quaternion.Euler(0f, 0f, 30f));
            Ball("EarR", root, new Vector3(0.2f, 1.18f, -0.02f), new Vector3(0.2f, 0.06f, 0.09f), GoblinSkin, Quaternion.Euler(0f, 0f, -30f));
            Ball("Nose", root, new Vector3(0f, 1.08f, 0.16f), Vector3.one * 0.11f, Nose);
            Ball("EyeL", root, new Vector3(-0.07f, 1.17f, 0.13f), Vector3.one * 0.04f, Black, null, false);
            Ball("EyeR", root, new Vector3(0.07f, 1.17f, 0.13f), Vector3.one * 0.04f, Black, null, false);
            Tube("Bandana", root, new Vector3(0f, 1.24f, 0f), 0.34f, 0.07f, team);
            Box("SideHairL", root, new Vector3(-0.14f, 1.28f, -0.06f), new Vector3(0.06f, 0.18f, 0.1f), GoblinDark);
            Box("SideHairR", root, new Vector3(0.14f, 1.28f, -0.06f), new Vector3(0.06f, 0.18f, 0.1f), GoblinDark);

            // Spear gripped in the right hand.
            Transform spear = WeaponInRightHand(root, 0.1f, Vector3.zero);
            Tube("SpearShaft", spear, new Vector3(0.12f, 0.12f, 0.06f), 0.04f, 1.25f, Wood, Quaternion.Euler(0f, 0f, -10f));
            Box("SpearTip", spear, new Vector3(0.23f, 0.75f, 0.06f), new Vector3(0.06f, 0.16f, 0.03f), Steel, Quaternion.Euler(0f, 0f, -10f));
            Tube("SpearRope", spear, new Vector3(0.19f, 0.62f, 0.06f), 0.06f, 0.06f, team, Quaternion.Euler(0f, 0f, -10f));

            // Spear case on the back.
            Tube("SpearCase", root, new Vector3(-0.14f, 0.9f, -0.16f), 0.09f, 0.5f, Leather, Quaternion.Euler(0f, 0f, 24f));
            Box("CaseShaftL", root, new Vector3(-0.23f, 1.18f, -0.18f), new Vector3(0.02f, 0.22f, 0.02f), Wood, Quaternion.Euler(0f, 0f, 24f));
            Box("CaseShaftR", root, new Vector3(-0.17f, 1.2f, -0.18f), new Vector3(0.02f, 0.22f, 0.02f), Wood, Quaternion.Euler(0f, 0f, 18f));
        }

        private static void BuildSkeleton(Transform root)
        {
            Box("Spine", root, new Vector3(0f, 0.6f, 0f), new Vector3(0.07f, 0.34f, 0.07f), Bone);
            Box("Rib1", root, new Vector3(0f, 0.72f, 0f), new Vector3(0.28f, 0.035f, 0.15f), Bone);
            Box("Rib2", root, new Vector3(0f, 0.64f, 0f), new Vector3(0.26f, 0.035f, 0.14f), Bone);
            Box("Rib3", root, new Vector3(0f, 0.56f, 0f), new Vector3(0.23f, 0.035f, 0.12f), Bone);
            Box("Pelvis", root, new Vector3(0f, 0.45f, 0f), new Vector3(0.22f, 0.09f, 0.14f), Bone);
            Bones(root, 0.16f, 0.37f, 0.1f);
            // Bone arms on shoulder pivots so the sword hand can swing with the arm.
            Transform skelArmL = Empty("ArmL", root, new Vector3(-0.2f, 0.66f, 0f));
            Box("BoneArmLMesh", skelArmL, new Vector3(0f, -0.045f, 0f), new Vector3(0.05f, 0.12f, 0.05f), Bone, Quaternion.Euler(0f, 0f, 12f));
            Transform skelArmR = Empty("ArmR", root, new Vector3(0.2f, 0.66f, 0f));
            Box("BoneArmRMesh", skelArmR, new Vector3(0f, -0.045f, 0f), new Vector3(0.05f, 0.12f, 0.05f), Bone, Quaternion.Euler(0f, 0f, -12f));

            Ball("Skull", root, new Vector3(0f, 0.9f, 0f), new Vector3(0.31f, 0.29f, 0.29f), Bone);
            Box("Jaw", root, new Vector3(0f, 0.77f, 0.05f), new Vector3(0.2f, 0.07f, 0.18f), Bone);
            Ball("EyeL", root, new Vector3(-0.07f, 0.92f, 0.13f), Vector3.one * 0.065f, Black, null, false);
            Ball("EyeR", root, new Vector3(0.07f, 0.92f, 0.13f), Vector3.one * 0.065f, Black, null, false);
            Box("Scar", root, new Vector3(-0.07f, 1.01f, 0.13f), new Vector3(0.09f, 0.02f, 0.02f), WoodDark, Quaternion.Euler(0f, 0f, -20f));

            // Short sword gripped in the right bone hand, tilted forward like a held blade.
            Transform skelSword = Empty("WeaponGroup", skelArmR, new Vector3(0f, -0.11f, 0.06f));
            skelSword.localRotation = Quaternion.Euler(35f, 0f, -8f) * Quaternion.Euler(0f, 90f, 0f);
            Tube("SwordGrip", skelSword, Vector3.zero, 0.04f, 0.12f, WoodDark);
            Box("SwordBlade", skelSword, new Vector3(0f, 0.17f, 0f), new Vector3(0.045f, 0.24f, 0.025f), Steel);
        }

        private static void BuildBarbarian(Transform root, Color team, bool elite)
        {
            AddLegs(root, elite ? new Color(0.35f, 0.22f, 0.12f) : Leather, WoodDark, 0.2f);
            Box("Torso", root, new Vector3(0f, 0.95f, 0f), new Vector3(0.56f, 0.55f, 0.34f), Skin);
            Box("Belt", root, new Vector3(0f, 0.68f, 0f), new Vector3(0.6f, 0.1f, 0.36f), team);
            Arms(root, Skin, Skin, 0.34f, 0.98f, 0.22f);

            Ball("Head", root, new Vector3(0f, 1.45f, 0f), Vector3.one * 0.34f, Skin);
            Box("Beard", root, new Vector3(0f, 1.31f, 0.14f), new Vector3(0.26f, 0.16f, 0.08f), HairBlond);
            Box("MustacheL", root, new Vector3(-0.08f, 1.38f, 0.17f), new Vector3(0.12f, 0.04f, 0.04f), HairBlond, Quaternion.Euler(0f, 0f, -16f));
            Box("MustacheR", root, new Vector3(0.08f, 1.38f, 0.17f), new Vector3(0.12f, 0.04f, 0.04f), HairBlond, Quaternion.Euler(0f, 0f, 16f));
            Box("BrowL", root, new Vector3(-0.08f, 1.5f, 0.16f), new Vector3(0.1f, 0.035f, 0.03f), HairBlond, Quaternion.Euler(0f, 0f, 10f));
            Box("BrowR", root, new Vector3(0.08f, 1.5f, 0.16f), new Vector3(0.1f, 0.035f, 0.03f), HairBlond, Quaternion.Euler(0f, 0f, -10f));

            if (elite)
            {
                Box("Helmet", root, new Vector3(0f, 1.6f, 0f), new Vector3(0.4f, 0.26f, 0.4f), SteelDark);
                Box("HelmetStripe", root, new Vector3(0f, 1.62f, 0.19f), new Vector3(0.1f, 0.18f, 0.04f), team);
                Tube("HornL", root, new Vector3(-0.23f, 1.76f, 0f), 0.06f, 0.26f, Bone, Quaternion.Euler(0f, 0f, 38f));
                Tube("HornR", root, new Vector3(0.23f, 1.76f, 0f), 0.06f, 0.26f, Bone, Quaternion.Euler(0f, 0f, -38f));
            }
            else
            {
                Box("Bandana", root, new Vector3(0f, 1.6f, 0f), new Vector3(0.36f, 0.11f, 0.37f), team);
                Box("Hair", root, new Vector3(0f, 1.55f, -0.12f), new Vector3(0.3f, 0.2f, 0.16f), HairBrown);
            }

            // Big sword gripped in the right hand, tilted forward like a held blade.
            Transform barbSword = WeaponInRightHand(root, 0.22f, Vector3.zero);
            barbSword.localRotation = Quaternion.Euler(38f, 0f, -8f) * Quaternion.Euler(0f, 90f, 0f);
            Tube("SwordGrip", barbSword, Vector3.zero, 0.06f, 0.2f, WoodDark);
            Box("SwordGuard", barbSword, new Vector3(0f, 0.11f, 0f), new Vector3(0.3f, 0.06f, 0.08f), Gold);
            Box("SwordBlade", barbSword, new Vector3(0f, 0.53f, 0f), new Vector3(0.11f, 0.72f, 0.045f), Steel, Quaternion.Euler(-6f, 0f, 0f));
        }

        // ---------------------------------------------------------------- Shared body helpers

        private static void AddLegs(Transform root, Color legColor, Color shoeColor, float width, float height = 0.52f, float legGap = 0.14f)
        {
            // Legs pivot at the hip (not the mesh centre) so the step reads as a real stride.
            float hipY = height + 0.06f;
            Transform legL = Empty("LegL", root, new Vector3(-legGap, hipY, 0f));
            Transform legR = Empty("LegR", root, new Vector3(legGap, hipY, 0f));
            Box("LegLMesh", legL, new Vector3(0f, -height * 0.5f, 0f), new Vector3(width, height, 0.2f), legColor);
            Box("LegRMesh", legR, new Vector3(0f, -height * 0.5f, 0f), new Vector3(width, height, 0.2f), legColor);
            Box("ShoeL", legL, new Vector3(0f, -height + 0.01f, 0.05f), new Vector3(width + 0.02f, 0.12f, 0.3f), shoeColor);
            Box("ShoeR", legR, new Vector3(0f, -height + 0.01f, 0.05f), new Vector3(width + 0.02f, 0.12f, 0.3f), shoeColor);
        }

        private static void AddHogLegs(Transform root)
        {
            Color leg = new Color(0.3f, 0.23f, 0.19f);
            Box("HogLegFL", root, new Vector3(-0.18f, 0.22f, 0.38f), new Vector3(0.12f, 0.34f, 0.12f), leg);
            Box("HogLegFR", root, new Vector3(0.18f, 0.22f, 0.38f), new Vector3(0.12f, 0.34f, 0.12f), leg);
            Box("HogLegBL", root, new Vector3(-0.18f, 0.22f, -0.34f), new Vector3(0.12f, 0.34f, 0.12f), leg);
            Box("HogLegBR", root, new Vector3(0.18f, 0.22f, -0.34f), new Vector3(0.12f, 0.34f, 0.12f), leg);
        }

        private static void Arms(Transform root, Color sleeveColor, Color handColor, float x, float y, float length)
        {
            // Shoulder-pivot groups keep the hands attached while the arm swings.
            float shoulderY = y + length * 0.9f;
            Transform armL = Empty("ArmL", root, new Vector3(-x, shoulderY, 0f));
            Transform armR = Empty("ArmR", root, new Vector3(x, shoulderY, 0f));
            Pill("ArmLMesh", armL, new Vector3(0f, -length * 0.9f, 0f), 0.13f, length * 2f, sleeveColor, Quaternion.Euler(0f, 0f, 8f));
            Pill("ArmRMesh", armR, new Vector3(0f, -length * 0.9f, 0f), 0.13f, length * 2f, sleeveColor, Quaternion.Euler(0f, 0f, -8f));
            Ball("HandL", armL, new Vector3(-0.02f, -length * 1.9f, 0.02f), Vector3.one * 0.15f, handColor);
            Ball("HandR", armR, new Vector3(0.02f, -length * 1.9f, 0.02f), Vector3.one * 0.15f, handColor);
        }

        /// <summary>
        /// Creates the WeaponGroup as a child of the right arm, exactly at the hand ball
        /// (plus an optional offset), so the weapon is gripped in the hand and follows the
        /// arm through walk swings and attacks instead of floating next to it.
        /// </summary>
        private static Transform WeaponInRightHand(Transform root, float armLength, Vector3 extraOffset)
        {
            Transform armR = null;
            foreach (Transform child in root)
            {
                if (child.name == "ArmR") { armR = child; break; }
            }

            Vector3 handLocal = new Vector3(0.02f, -1.9f * armLength, 0.02f) + extraOffset;
            return Empty("WeaponGroup", armR != null ? armR : root, handLocal);
        }

        private static void Bones(Transform root, float x, float y, float length)
        {
            Box("BoneArmL", root, new Vector3(-x, y, 0f), new Vector3(0.05f, length, 0.05f), Bone, Quaternion.Euler(0f, 0f, 12f));
            Box("BoneArmR", root, new Vector3(x, y, 0f), new Vector3(0.05f, length, 0.05f), Bone, Quaternion.Euler(0f, 0f, -12f));
        }

        // ---------------------------------------------------------------- Primitive helpers

        private static Transform Empty(string name, Transform parent, Vector3 pos, float rotY = 0f)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
            return go.transform;
        }

        private static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Color color, Quaternion? rot = null, bool shadow = true, bool emissive = false)
        {
            return Part(PrimitiveType.Cube, name, parent, pos, size, color, rot, shadow, false, emissive);
        }

        private static GameObject Ball(string name, Transform parent, Vector3 pos, Vector3 scale, Color color, Quaternion? rot = null, bool shadow = true, bool unlit = false)
        {
            return Part(PrimitiveType.Sphere, name, parent, pos, scale, color, rot, shadow, unlit);
        }

        private static GameObject Tube(string name, Transform parent, Vector3 pos, float diameter, float height, Color color, Quaternion? rot = null, bool shadow = true)
        {
            return Part(PrimitiveType.Cylinder, name, parent, pos, new Vector3(diameter, height * 0.5f, diameter), color, rot, shadow, false);
        }

        private static GameObject Pill(string name, Transform parent, Vector3 pos, float diameter, float height, Color color, Quaternion? rot = null, bool shadow = true)
        {
            return Part(PrimitiveType.Capsule, name, parent, pos, new Vector3(diameter, height * 0.5f, diameter), color, rot, shadow, false);
        }

        private static GameObject Glow(string name, Transform parent, Vector3 pos, Vector3 scale, Color color)
        {
            return Part(PrimitiveType.Sphere, name, parent, pos, scale, color, null, false, true);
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
            bool unlit,
            bool emissive = false)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;

            Collider collider = go.GetComponent<Collider>();
            if (collider != null) Object.DestroyImmediate(collider);

            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = GetMaterial(color, unlit, emissive);
                renderer.shadowCastingMode = shadow
                    ? UnityEngine.Rendering.ShadowCastingMode.On
                    : UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            return go;
        }

        private static Material GetMaterial(Color color, bool unlit, bool emissive = false)
        {
            if (emissive)
            {
                if (EmissiveCache.TryGetValue(color, out Material cachedEmissive) && cachedEmissive != null) return cachedEmissive;

                Material emissiveMaterial = new Material(Shader.Find("Standard"));
                emissiveMaterial.color = color;
                emissiveMaterial.SetFloat("_Glossiness", 0.2f);
                emissiveMaterial.EnableKeyword("_EMISSION");
                emissiveMaterial.SetColor("_EmissionColor", new Color(color.r * 1.4f, color.g * 1.4f, color.b * 1.4f, 1f));
                EmissiveCache[color] = emissiveMaterial;
                return emissiveMaterial;
            }

            Dictionary<Color, Material> cache = unlit ? UnlitCache : LitCache;
            if (cache.TryGetValue(color, out Material cached) && cached != null)
            {
                return cached;
            }

            Shader shader = unlit
                ? Shader.Find("Unlit/Color") ?? Shader.Find("Standard")
                : Shader.Find("Standard");
            Material material = new Material(shader);
            material.color = color;
            if (!unlit)
            {
                material.SetFloat("_Glossiness", 0.08f);
            }

            cache[color] = material;
            return material;
        }
    }
}
