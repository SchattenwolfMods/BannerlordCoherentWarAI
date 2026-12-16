using System;
using System.Collections.Generic;
using CoherentWarAI.Behaviors;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;

namespace CoherentWarAI.UI.WarSituation
{
    /// <summary>
    /// Reads the player's own realm into a <see cref="WarSituationSnapshot"/>: only the getters
    /// of the war situation slice 1 (sighting network, command chain, posture), nothing live.
    /// Runs when the window opens or refreshes, not on an AI path.
    /// </summary>
    internal static class WarSituationSnapshotBuilder
    {
        /// <summary>The player's realm, or null without one (no UI then, AK5).</summary>
        public static Kingdom PlayerRealm()
        {
            Kingdom kingdom = Clan.PlayerClan?.Kingdom;
            return kingdom == null || kingdom.IsEliminated ? null : kingdom;
        }

        /// <summary>The snapshot, or null without a realm, with the feature off or when reading failed (logged once).</summary>
        public static WarSituationSnapshot Build()
        {
            try
            {
                CoherentWarAISettings settings = CoherentWarAISettings.Current;
                Kingdom kingdom = PlayerRealm();
                if (settings == null || !settings.EnableWarSituationWindow || kingdom == null)
                {
                    return null;
                }

                WarSituationSnapshot snapshot = new WarSituationSnapshot
                {
                    RealmName = kingdom.Name?.ToString() ?? string.Empty,
                    ThreatShare = WarPostureBehavior.GetThreatRatio(kingdom),
                    PrimaryEnemy = WarCoordinatorBehavior.GetPrimaryEnemy(kingdom)?.Name?.ToString()
                };

                foreach (WarPartyComponent component in kingdom.WarPartyComponents)
                {
                    MobileParty party = component?.MobileParty;
                    if (!WarPostureBehavior.IsEligibleCandidate(party, settings))
                    {
                        continue;
                    }
                    snapshot.LordCount++;
                    // With the roles off nobody is held back: every lord may attack.
                    if (!settings.EnableDefensivePosture || WarPostureBehavior.GetPosture(party) == Posture.Aggressive)
                    {
                        snapshot.AttackersAllowed++;
                    }
                }

                AddNames(snapshot.OffenseHolders, CommandBehavior.GetDomainHolders(kingdom, Domain.Offense));
                AddNames(snapshot.DefenseHolders, CommandBehavior.GetDomainHolders(kingdom, Domain.Defense));
                AddNames(snapshot.NavalHolders, CommandBehavior.GetDomainHolders(kingdom, Domain.Naval));

                foreach (ThreatenedFief<Settlement> fief in WarPostureBehavior.GetThreatenedFiefs(kingdom))
                {
                    snapshot.ThreatenedFiefs.Add(new ThreatenedFief<string>(
                        fief.Fief?.Name?.ToString() ?? string.Empty, fief.Reason, fief.Threat));
                }

                SightingNetworkBehavior.CollectKnownSightings(kingdom, snapshot.Sightings);

                foreach (CommandBehavior.ActiveNavalPatrol patrol in CommandBehavior.GetActiveNavalPatrols(kingdom))
                {
                    Settlement port = string.IsNullOrEmpty(patrol.PortId) ? null : Settlement.Find(patrol.PortId);
                    snapshot.Patrols.Add(new PatrolEntry(patrol.Lord?.Name?.ToString(), port?.Name?.ToString()));
                }

                return snapshot;
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("WarSituation.Build", exception);
                return null;
            }
        }

        private static void AddNames(List<string> into, List<Hero> heroes)
        {
            foreach (Hero hero in heroes)
            {
                string name = hero?.Name?.ToString();
                if (!string.IsNullOrEmpty(name))
                {
                    into.Add(name);
                }
            }
        }
    }
}
