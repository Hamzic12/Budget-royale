using UnityEngine;
using UnityEngine.Events;

namespace BudgetRoyale
{
    public enum UnitArchetype { Heavy, Fast, Normal, Flying, Mounted, Static }

    /// <summary>
    /// Procedural animation for the Blender-exported models.
    /// Finds parts by name (LegL, LegR, ArmL, ArmR, Weapon, Head, Body) —
    /// model pivots are authored exactly in the joints, so plain local
    /// rotations produce correct walk/idle/attack motion. No Animator clips.
    ///
    /// Usage:
    ///   var anim = unit.GetComponentInChildren<UnitProceduralAnimator>() on the Root;
    ///   anim.archetype = UnitArchetype.Heavy;  // MegaKnight / PEKKA / IceGolem
    ///   anim.SetMoving(true, speedUnitsPerSec); // call every frame or on change
    ///   anim.PlayAttack();                      // on melee swing
    ///
    /// Character faces -Z (Unity forward). All angles in degrees internally via Euler.
    /// </summary>
    public class UnitProceduralAnimator : MonoBehaviour
    {
        [Header("Archetype (controls cadence / roll / pitch / lag)")]
        public UnitArchetype archetype = UnitArchetype.Normal;

        [Header("Archer (bow with Draw blendshape, e.g. Tower_Princess)")]
        [Tooltip("Auto-detected from the Draw blendshape too. When true, PlayAttack() draws the bow, snaps the string, hides the nocked arrow and fires OnShoot.")]
        public bool isArcher;
        [Tooltip("String draw weight at idle (0..1). Model rest pose is authored drawn, so idle keeps it drawn.")]
        [Range(0f, 1f)] public float idleDrawWeight = 0.85f;
        [Tooltip("Spawn your NormalArrow projectile here (world position/rotation of the arrow tip).")]
        public UnityEvent OnShoot;
        public Transform arrowTip; // optional: set from gameplay for projectile spawn transform

        [Header("Attack")]
        [Tooltip("Total attack duration in seconds (windup 35% / swing 15% / hit-stop+recover 50%)")]
        public float attackDuration = 0.55f;
        [Tooltip("Extra windup rotation applied to the weapon arm, degrees")]
        public float attackWindupDeg = 55f;
        [Tooltip("Swing-through rotation applied to the weapon arm, degrees")]
        public float attackSwingDeg = 150f;

        private Transform body, head, armL, armR, weaponL, weaponR, legL, legR;
        private SkinnedMeshRenderer bowRenderer;
        private int bowDrawIndex = -1;
        private Transform arrowRoot; // "WeaponR" node holding the nocked arrow (Tower_Princess)
        private Renderer[] arenaArrowRenderers; // arena Princess: arrow meshes live inside the bow "Weapon" group
        private bool shotFired;

        private void SetArrowVisible(bool visible)
        {
            if (arrowRoot != null) arrowRoot.gameObject.SetActive(visible);
            if (arenaArrowRenderers != null)
                foreach (var r in arenaArrowRenderers) if (r != null) r.enabled = visible;
        }
        private Quaternion bodyBase, headBase, armLBase, armRBase, legLBase, legRBase;
        private Vector3 bodyBasePos;
        private float phase;
        private float moveBlend;
        private float speed;
        private bool moving;
        private float attackT = -1f;
        private float time;

        // ---- archetype tuning (from the design spec) ----
        private float Cadence(float spd)
        {
            switch (archetype)
            {
                case UnitArchetype.Heavy:  return Mathf.Clamp(2.6f + spd * 1.9f, 2.6f, 6.2f);
                case UnitArchetype.Fast:   return Mathf.Clamp(4.2f + spd * 2.4f, 4.2f, 12.5f);
                case UnitArchetype.Mounted:return Mathf.Clamp(4.6f + spd * 2.2f, 4.6f, 12.0f);
                case UnitArchetype.Normal: return Mathf.Clamp(3.4f + spd * 2.0f, 3.4f, 9.0f);
                default: return 3.0f;
            }
        }
        private float RollAmp  => archetype == UnitArchetype.Heavy ? 8f : archetype == UnitArchetype.Fast ? 3.2f : archetype == UnitArchetype.Normal ? 4f : 2f;
        private float PitchAmp => archetype == UnitArchetype.Heavy ? 5f : archetype == UnitArchetype.Fast ? 17f : archetype == UnitArchetype.Normal ? 9.5f : 3f;
        private float YawAmp   => archetype == UnitArchetype.Fast ? 7f : archetype == UnitArchetype.Heavy ? 3f : 4f;
        private float PhaseLag => archetype == UnitArchetype.Heavy ? 0.55f : archetype == UnitArchetype.Normal ? 0.25f : 0.12f;
        private float BobAmp   => archetype == UnitArchetype.Heavy ? 0.030f : archetype == UnitArchetype.Fast ? 0.055f : 0.040f;
        private float LegSwing => archetype == UnitArchetype.Heavy ? 26f : archetype == UnitArchetype.Fast ? 44f : archetype == UnitArchetype.Normal ? 34f : 30f;

        private void Awake()
        {
            body = FindDeep(transform, "Body");
            head = FindDeep(transform, "Head");
            armL = FindDeep(transform, "ArmL");
            armR = FindDeep(transform, "ArmR");
            weaponL = FindDeep(transform, "WeaponL");
            weaponR = FindDeep(transform, "Weapon");
            if (weaponR == null) weaponR = FindDeep(transform, "WeaponR");
            legL = FindDeep(transform, "LegL");
            legR = FindDeep(transform, "LegR");

            if (body) { bodyBase = body.localRotation; bodyBasePos = body.localPosition; }
            if (head) headBase = head.localRotation;
            if (armL) armLBase = armL.localRotation;
            if (armR) armRBase = armR.localRotation;
            if (legL) legLBase = legL.localRotation;
            if (legR) legRBase = legR.localRotation;

            // Archer setup: find the bow's "Draw" blendshape + the nocked-arrow group.
            arrowRoot = FindDeep(transform, "WeaponR");
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                {
                    if (smr.sharedMesh.GetBlendShapeName(i) == "Draw")
                    {
                        bowRenderer = smr;
                        bowDrawIndex = i;
                        isArcher = true;
                    }
                }
            }
            if (bowRenderer != null) SetDraw(idleDrawWeight);

            // Arena Princess: collect the flaming-arrow renderers inside the bow group.
            var arrows = new System.Collections.Generic.List<Renderer>();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                string n = r.name;
                if (n.StartsWith("ArrowShaft") || n.StartsWith("ArrowFlame") ||
                    n.StartsWith("ArrowFletch") || n.StartsWith("ArrowCore") ||
                    n.StartsWith("P_Arrow") || n.StartsWith("TP_Arrow") ||
                    n.Contains("Fletching"))
                    arrows.Add(r);
            }
            if (arrows.Count > 0) arenaArrowRenderers = arrows.ToArray();
            if (bowRenderer == null && arenaArrowRenderers != null)
                Debug.LogWarning("[UnitProceduralAnimator] Draw blendshape found only on MeshRenderers — " +
                                 "bow weights need SkinnedMeshRenderer (check FBX import: Blend Shapes ON).", this);
        }

        private void SetDraw(float w01)
        {
            if (bowRenderer != null && bowDrawIndex >= 0)
                bowRenderer.SetBlendShapeWeight(bowDrawIndex, Mathf.Clamp01(w01) * 100f);
        }

        private static Transform FindDeep(Transform root, string nodeName)
        {
            if (root.name == nodeName) return root;
            foreach (Transform child in root)
            {
                var hit = FindDeep(child, nodeName);
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>Call from gameplay movement code (speed in world units/sec).</summary>
        public void SetMoving(bool isMoving, float speedUnitsPerSec)
        {
            moving = isMoving;
            speed = speedUnitsPerSec;
        }

        /// <summary>Start the melee swing curve on the weapon arm(s).
        /// For archers: draw cycle — pull string to full draw, release (arrow hidden,
        /// OnShoot fired for the projectile), then nock a fresh arrow and re-draw.</summary>
        public void PlayAttack()
        {
            attackT = 0f;
            shotFired = false;
            SetArrowVisible(true);
        }

        private float Smooth01(float x) => x * x * (3f - 2f * x);
        private float EaseOut(float x) => 1f - (1f - x) * (1f - x);

        // Attack envelope: 0..0.35 windup (back), 0.35..0.50 fast swing through,
        // 0.50..0.62 hit-stop hold, 0.62..1 recover to rest. Returns extra pitch deg for the arm.
        private float AttackPitch(float t)
        {
            if (t < 0.35f)
            {
                float k = Smooth01(Mathf.Clamp01(t / 0.35f));
                return -attackWindupDeg * k;
            }
            if (t < 0.50f)
            {
                float k = EaseOut(Mathf.Clamp01((t - 0.35f) / 0.15f));
                return Mathf.Lerp(-attackWindupDeg, attackSwingDeg - attackWindupDeg, k);
            }
            if (t < 0.62f) return attackSwingDeg - attackWindupDeg; // hit-stop
            float k2 = Smooth01(Mathf.Clamp01((t - 0.62f) / 0.38f));
            return Mathf.Lerp(attackSwingDeg - attackWindupDeg, 0f, k2);
        }

        private void Update()
        {
            time += Time.deltaTime;

            if (archetype == UnitArchetype.Flying)
            {
                moveBlend = Mathf.Lerp(moveBlend, 1f, Time.deltaTime * 3f);
                if (body)
                {
                    float bob = Mathf.Sin(time * 2.1f) * 0.06f + Mathf.Sin(time * 5.3f) * 0.015f;
                    body.localPosition = bodyBasePos + Vector3.up * bob;
                    body.localRotation = bodyBase * Quaternion.Euler(
                        Mathf.Sin(time * 1.7f) * 3f,
                        Mathf.Sin(time * 0.9f) * 4f,
                        Mathf.Sin(time * 1.3f) * 5f);
                }
                if (head) head.localRotation = headBase * Quaternion.Euler(Mathf.Sin(time * 4.2f) * 2f, 0f, Mathf.Sin(time * 0.8f) * 4f);
                return;
            }

            moveBlend = Mathf.Lerp(moveBlend, moving ? 1f : 0f, Time.deltaTime * 8f);
            phase += Time.deltaTime * Cadence(speed) * Mathf.PI * 2f * 0.5f * (moving ? 1f : 0.35f);
            float s = Mathf.Sin(phase);
            float lag_s = Mathf.Sin(phase - PhaseLag);

            // ---- Body: bob |sin|, pitch lean + oscillation, roll, counter-yaw ----
            if (body)
            {
                float bob = BobAmp * Mathf.Abs(s) * moveBlend;
                body.localPosition = bodyBasePos + Vector3.up * bob;
                float pitch = PitchAmp * (0.55f + 0.45f * s) * moveBlend;
                float roll = RollAmp * s * moveBlend;
                float yaw = -YawAmp * s * moveBlend;
                // idle breathing micro-sway
                pitch += Mathf.Sin(time * Mathf.PI * 4f) * 0.6f * (1f - moveBlend);
                body.localRotation = bodyBase * Quaternion.Euler(pitch, yaw, roll);
            }

            // ---- Legs: swing around hip pivots, counter-phase ----
            float swing = LegSwing * moveBlend;
            if (archetype == UnitArchetype.Mounted) swing *= 0.75f;
            if (legL) legL.localRotation = legLBase * Quaternion.Euler(swing * s, 0f, 0f);
            if (legR) legR.localRotation = legRBase * Quaternion.Euler(-swing * s, 0f, 0f);

            // ---- Arms: counter-phase to legs, slight inward cross, phase lag ----
            float armSwing = swing * 0.72f;
            float cross = 6f;
            float atkR = 0f, atkL = 0f;
            if (isArcher)
            {
                if (attackT < 0f)
                {
                    // Idle held at full-ish draw with a subtle breathing sway.
                    SetDraw(idleDrawWeight + Mathf.Sin(time * Mathf.PI) * 0.03f);
                }
                else
                {
                    attackT += Time.deltaTime / Mathf.Max(attackDuration, 0.01f);
                    float t = attackT;
                    if (t >= 1f)
                    {
                        attackT = -1f;
                        shotFired = false;
                        SetArrowVisible(true);
                        SetDraw(idleDrawWeight);
                    }
                    else if (t < 0.35f)
                    {
                        float k = Smooth01(t / 0.35f);
                        SetDraw(Mathf.Lerp(idleDrawWeight * 0.85f, 1f, k));
                        atkR = -8f * k;                       // draw hand pulls back to the cheek
                    }
                    else if (t < 0.50f)
                    {
                        SetDraw(1f);
                        atkR = -8f;
                    }
                    else if (t < 0.58f)
                    {
                        float k = EaseOut((t - 0.50f) / 0.08f);   // release: string snaps straight
                        SetDraw(Mathf.Lerp(1f, 0f, k));
                        atkR = Mathf.Lerp(-8f, 16f, k);           // draw hand snaps forward
                        if (!shotFired)
                        {
                            shotFired = true;
                            SetArrowVisible(false);
                            OnShoot?.Invoke();                    // gameplay spawns NormalArrow projectile here
                        }
                    }
                    else if (t < 0.85f)
                    {
                        SetDraw(0f);
                        atkR = Mathf.Lerp(16f, 4f, Smooth01((t - 0.58f) / 0.27f));
                    }
                    else
                    {
                        float k = Smooth01((t - 0.85f) / 0.15f);  // nock a fresh arrow, re-draw
                        SetDraw(Mathf.Lerp(0f, idleDrawWeight, k));
                        atkR = Mathf.Lerp(4f, 0f, k);
                        if (t > 0.88f) SetArrowVisible(true);
                    }
                }
            }
            else if (attackT >= 0f)
            {
                attackT += Time.deltaTime / Mathf.Max(attackDuration, 0.01f);
                if (attackT >= 1f) { attackT = -1f; }
                else
                {
                    float p = AttackPitch(attackT);
                    if (weaponR != null) atkR = p;          // main weapon arm
                    if (weaponL != null) { atkR = p; atkL = p * 0.92f; } // MegaKnight: both fists
                }
            }
            if (armL) armL.localRotation = armLBase * Quaternion.Euler(-armSwing * lag_s + atkL, 0f, -cross * (1f - moveBlend * 0.4f));
            if (armR) armR.localRotation = armRBase * Quaternion.Euler(armSwing * lag_s + atkR, 0f, cross * (1f - moveBlend * 0.4f));

            // ---- Head: breathing 2 Hz idle + lagged nod while moving ----
            if (head)
            {
                float breathe = Mathf.Sin(time * Mathf.PI * 4f) * 1.6f * (1f - moveBlend);
                float nod = lag_s * 2.2f * moveBlend;
                float tilt = Mathf.Sin(time * 0.7f) * 1.2f;
                head.localRotation = headBase * Quaternion.Euler(breathe + nod, 0f, tilt);
            }
        }
    }
}
