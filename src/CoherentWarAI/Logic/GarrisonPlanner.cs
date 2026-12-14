using System;
using System.Collections.Generic;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// Engine-free garrison sizing.
    ///
    /// Vanilla sizes garrisons purely economically - prosperity, food, the owner
    /// clan's wealth - with no notion of whether a settlement is a quiet interior
    /// holding or the gate the enemy marches through. So border fiefs are no better
    /// defended than safe ones, and auto-recruitment (capped at one troop a day)
    /// cannot refill them in time.
    ///
    /// This scales the vanilla result by how exposed a settlement actually is, and
    /// by whether it is a chokepoint worth holding.
    /// </summary>
    public static class GarrisonPlanner
    {
        public const float DefaultInteriorBase = 0.8f;
        public const float DefaultBorderBase = 1.4f;
        public const float DefaultThreatGain = 0.15f;
        public const float DefaultThreatCap = 4f;
        public const float DefaultPeaceCap = 1.1f;
        public const float DefaultChokepointGain = 0.5f;
        public const float DefaultChokepointSaturation = 2f;
        public const int DefaultRecruitCapMax = 3;

        /// <summary>
        /// Smallest defence <see cref="ActiveThreat"/> divides by, in the units of
        /// vanilla's PartyBase.EstimatedStrength (DefaultMilitaryPowerModel: about
        /// 0.66 per tier-1 recruit, 1.3 per tier-3 and 2.1 per tier-5 troop). 50 is
        /// roughly a skeleton garrison of 40 mid-tier troops. Below that the ratio is
        /// noise, and an emptied fief still reaches the cap against any real force
        /// at its gate (about 150 mid-tier troops, i.e. a full lord party).
        /// </summary>
        public const float MinDefenceStrength = 50f;

        /// <summary>
        /// How much of a gateway a settlement is: high only when it both faces enemy
        /// ground AND covers friendly ground behind it. A fief with enemies on every
        /// side is an exposed outpost, not a chokepoint; one deep inside our own
        /// territory is not a gate at all.
        ///
        /// Uses the harmonic mean of the two neighbour counts (low whenever either
        /// side is low), then saturates into 0..1 so a hub with many links outranks a
        /// minor crossing without growing without bound.
        /// </summary>
        public static float ChokepointScore(int enemyNeighbors, int friendlyNeighbors, float saturation)
        {
            if (enemyNeighbors <= 0 || friendlyNeighbors <= 0)
            {
                return 0f;
            }
            if (saturation <= 0f)
            {
                return 1f;
            }

            float harmonic = 2f * enemyNeighbors * friendlyNeighbors / (enemyNeighbors + friendlyNeighbors);
            return harmonic / (harmonic + saturation);
        }

        /// <summary>
        /// Exposure factor from position and current pressure. Interior fiefs shrink
        /// (freeing troops for the field), border fiefs grow, and active threat grows
        /// them further. In peacetime the result is capped so realms do not bankrupt
        /// themselves garrisoning against nobody.
        /// </summary>
        public static float ThreatFactor(bool isBorder, float activeThreat, bool atWar,
            float interiorBase, float borderBase, float threatGain, float threatCap, float peaceCap)
        {
            float baseFactor = isBorder ? borderBase : interiorBase;
            float threat = activeThreat < 0f ? 0f : Math.Min(activeThreat, Math.Max(0f, threatCap));

            float factor = baseFactor * (1f + threatGain * threat);

            if (!atWar && factor > peaceCap)
            {
                factor = peaceCap;
            }
            return factor < 0f ? 0f : factor;
        }

        /// <summary>
        /// Active threat on a settlement for <see cref="ThreatFactor"/>: hostile lord
        /// strength nearby, as a multiple of what defends it (garrison and militia,
        /// plus <paramref name="allyWeight"/> of the friendly lords nearby). 1 means
        /// the enemy at the gate matches the defence; <paramref name="threatCap"/> is
        /// reached only at that multiple, i.e. a real overmatch.
        ///
        /// Vanilla's NearbyLandThreatIntensity is deliberately not used: it adds
        /// bandits and the owner's own alarmed caravans and villagers, accumulates
        /// with only a mild decay (no fixed scale), and ignores every party in an
        /// army - so it sat at the cap almost permanently while a marching enemy
        /// army did not register at all.
        ///
        /// Only lord forces count. An army counts once, through its leader, whose
        /// strength is the whole army's; attached members are skipped. Each force is
        /// weighted by how close it is (<see cref="ProximityWeight"/>).
        /// </summary>
        public static float ActiveThreat(IReadOnlyList<NearbyForce> forces, float defenderStrength,
            float allyWeight, float threatCap)
        {
            float cap = Math.Max(0f, threatCap);
            float hostile = 0f;
            float friendly = 0f;

            // Index loop: this runs on the hourly AI path, and an interface foreach
            // would box the list enumerator on every call.
            for (int i = 0; i < forces.Count; i++)
            {
                NearbyForce force = forces[i];
                if (!force.IsLordForce || force.IsAttachedToArmy || force.Strength <= 0f)
                {
                    continue;
                }
                // The lord asking about this garrison is not its defender.
                if (force.Stance == ForceStance.Friendly && force.BelongsToRequester)
                {
                    continue;
                }
                float weighted = force.Strength * ProximityWeight(force.Distance, force.SearchRadius);
                if (force.Stance == ForceStance.Hostile)
                {
                    hostile += weighted;
                }
                else if (force.Stance == ForceStance.Friendly)
                {
                    friendly += weighted;
                }
            }

            if (hostile <= 0f)
            {
                return 0f;
            }

            // A floor rather than a special case for "undefended": the ratio stays
            // finite and continuous, so an enemy fading in at the radius edge of an
            // empty fief raises the threat gradually instead of jumping to the cap.
            float defence = Math.Max(0f, defenderStrength) + Math.Max(0f, allyWeight) * friendly;
            defence = Math.Max(defence, MinDefenceStrength);
            return Math.Min(hostile / defence, cap);
        }

        /// <summary>
        /// How much a force at <paramref name="distance"/> counts: fully at the
        /// search centre, fading linearly to nothing at the search radius. Linear
        /// keeps the measure free of a step at the edge, so a party drifting in and
        /// out of range does not flip the garrison multiplier.
        /// </summary>
        public static float ProximityWeight(float distance, float radius)
        {
            if (radius <= 0f || distance >= radius)
            {
                return 0f;
            }
            return distance <= 0f ? 1f : 1f - distance / radius;
        }

        /// <summary>
        /// Final multiplier applied to vanilla's garrison numbers: exposure, further
        /// raised for chokepoints so the gates of a realm are held hardest.
        /// </summary>
        public static float GarrisonMultiplier(float threatFactor, float chokepointScore, float chokepointGain)
        {
            float score = chokepointScore < 0f ? 0f : (chokepointScore > 1f ? 1f : chokepointScore);
            float multiplier = threatFactor * (1f + chokepointGain * score);
            return multiplier < 0f ? 0f : multiplier;
        }

        /// <summary>
        /// Scales a vanilla troop count by the multiplier, keeping the result a sane
        /// non-negative integer. Used to let a passing lord take less from an exposed
        /// garrison.
        /// </summary>
        public static int ScaleTroopCount(int vanillaCount, float multiplier)
        {
            if (vanillaCount <= 0)
            {
                return 0;
            }
            if (multiplier <= 0f)
            {
                return 0;
            }
            int scaled = (int)Math.Round(vanillaCount * multiplier, MidpointRounding.AwayFromZero);
            return scaled < 0 ? 0 : scaled;
        }

        /// <summary>
        /// Daily auto-recruitment allowance. Vanilla grants 1 plus building bonuses,
        /// which cannot refill a frontier garrison between raids; threatened
        /// settlements are allowed more, quiet ones keep the vanilla rate.
        ///
        /// Float because vanilla's allowance is an explained number; its consumer
        /// recruits while the troop index is below it, so fractions round up there.
        /// <paramref name="maxCap"/> bounds the boosted total but never lowers a
        /// vanilla allowance that is already higher (e.g. from buildings).
        /// </summary>
        public static float RecruitmentCap(float multiplier, float vanillaCap, int maxCap)
        {
            if (vanillaCap < 0f)
            {
                vanillaCap = 0f;
            }
            if (multiplier <= 1f || maxCap <= vanillaCap)
            {
                return vanillaCap;
            }

            // Each full multiple above parity buys one extra recruit per day.
            float extra = (float)Math.Floor(multiplier - 1f);
            float cap = vanillaCap + extra;
            return cap > maxCap ? maxCap : cap;
        }
    }
}
