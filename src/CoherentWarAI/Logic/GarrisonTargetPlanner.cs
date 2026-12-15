using System;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// Engine-free arithmetic of the garrison target, shared by the defense panel (strength)
    /// and the guard patrols (men). Both read the same target so they cannot disagree.
    /// </summary>
    public static class GarrisonTargetPlanner
    {
        /// <summary>Target strength = vanilla ideal garrison strength x our exposure multiplier.</summary>
        public static float TargetStrength(float vanillaIdealStrength, float multiplier)
        {
            return Math.Max(0f, vanillaIdealStrength) * Math.Max(0f, multiplier);
        }

        /// <summary>
        /// The target in men, using the garrison's average strength per man
        /// (<paramref name="currentStrength"/> / <paramref name="currentMen"/>).
        /// 0 for an empty garrison or one without strength, where no ratio exists.
        /// </summary>
        public static int TargetMen(float targetStrength, float currentStrength, int currentMen)
        {
            if (currentMen <= 0 || currentStrength <= 0f || targetStrength <= 0f)
            {
                return 0;
            }
            float strengthPerMan = currentStrength / currentMen;
            return (int)Math.Round(targetStrength / strengthPerMan, MidpointRounding.AwayFromZero);
        }
    }
}
