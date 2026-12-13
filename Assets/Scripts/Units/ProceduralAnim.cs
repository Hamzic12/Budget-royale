using UnityEngine;

namespace ClashRoyale.Units
{
    /// <summary>
    /// Shared easing curves and the three-phase melee swing timing used by both the
    /// third-person unit models and the first-person possession viewmodel.
    ///
    /// The swing is deliberately non-linear:
    ///   anticipation (35 %) - slow, readable ease-out windup
    ///   strike       (15 %) - cubic acceleration into the impact
    ///   hit-stop            - the pose freezes for a few frames on impact
    ///   recovery     (50 %) - smooth settle back into the idle pose
    /// </summary>
    public static class ProceduralAnim
    {
        public const float AnticipationPortion = 0.35f;
        public const float StrikePortion = 0.15f;
        public const float HitStopSeconds = 0.08f;

        public static float EaseOutCubic(float t)
        {
            t = Mathf.Clamp01(t);
            float u = 1f - t;
            return 1f - u * u * u;
        }

        public static float EaseInCubic(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t;
        }

        public static float EaseInOutCubic(float t)
        {
            t = Mathf.Clamp01(t);
            return t < 0.5f
                ? 4f * t * t * t
                : 1f - Mathf.Pow(-2f * t + 2f, 3f) * 0.5f;
        }

        public static float EaseOutQuart(float t)
        {
            t = Mathf.Clamp01(t);
            float u = 1f - t;
            return 1f - u * u * u * u;
        }

        /// <summary>Sample of the attack curve at a moment in time.</summary>
        public struct SwingPose
        {
            /// <summary>0..1 pose driven by the anticipation (windup) phase.</summary>
            public float Windup;
            /// <summary>0..1 pose driven by the strike; held at 1 during hit-stop.</summary>
            public float Strike;
            /// <summary>0..1 progress through the recovery phase (0 outside it).</summary>
            public float Recovery;
            /// <summary>1 at the impact frame, then decays to 0 (used for hit feedback).</summary>
            public float Impact;
            /// <summary>True while the impact pose is frozen.</summary>
            public bool HitStop;
            /// <summary>Raw normalised time, including hit-stop.</summary>
            public float Normalized;
        }

        public static SwingPose EvaluateSwing(float elapsed, float duration)
        {
            duration = Mathf.Max(0.05f, duration);
            elapsed = Mathf.Clamp(elapsed, 0f, duration);

            float anticipation = duration * AnticipationPortion;
            float strike = duration * StrikePortion;
            float hitStop = Mathf.Min(HitStopSeconds, duration * 0.16f);
            float recovery = Mathf.Max(0.01f, duration - anticipation - strike - hitStop);

            SwingPose pose = default;
            pose.Normalized = elapsed / duration;

            float impactStart = anticipation + strike;

            if (elapsed <= anticipation)
            {
                // Slow, readable windup that decelerates into the held pose.
                pose.Windup = EaseOutCubic(elapsed / anticipation);
            }
            else if (elapsed <= impactStart)
            {
                // Cubic snap: the weapon accelerates into the target.
                pose.Windup = 1f;
                pose.Strike = EaseInCubic((elapsed - anticipation) / strike);
            }
            else if (elapsed <= impactStart + hitStop)
            {
                // Impact freeze - the weapon "sticks" in the target for a few frames.
                pose.Windup = 1f;
                pose.Strike = 1f;
                pose.HitStop = true;
            }
            else
            {
                // Follow-through and settle back to rest.
                float k = Mathf.Clamp01((elapsed - impactStart - hitStop) / recovery);
                pose.Strike = 1f - EaseInOutCubic(k);
                pose.Recovery = k;
            }

            if (elapsed >= impactStart)
            {
                float impactLength = Mathf.Max(0.05f, hitStop + duration * 0.1f);
                pose.Impact = 1f - Mathf.Clamp01((elapsed - impactStart) / impactLength);
            }

            return pose;
        }
    }
}
