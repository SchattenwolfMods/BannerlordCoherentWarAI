using System.Collections.Generic;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;

namespace CoherentWarAI.Behaviors
{
    /// <summary>
    /// Keeps track of what each realm is already committed to, so its lords stop
    /// converging on the same fief.
    ///
    /// Vanilla scores targets for each lord in isolation - there is no term anywhere
    /// in the offensive scoring for "how much of our army is already going there".
    /// So whichever fief looks best to one lord looks best to all of them. This
    /// records committed strength per target and per realm, and the target-score
    /// model reads it to push surplus attackers elsewhere.
    ///
    /// Realms are tracked separately: two kingdoms racing for the same castle are
    /// competing, not piling on, and must not damp each other.
    ///
    /// Derived from live party state each hour; nothing is persisted.
    /// </summary>
    public class WarCoordinatorBehavior : CampaignBehaviorBase
    {
        private static Dictionary<Settlement, Dictionary<IFaction, float>> _committed
            = new Dictionary<Settlement, Dictionary<IFaction, float>>();

        private static Dictionary<IFaction, IFaction> _primaryEnemies = new Dictionary<IFaction, IFaction>();

        /// <summary>
        /// Realms whose focus could not be chosen for want of anything to judge by
        /// (every enemy still reads strength 0). Decided per realm: one realm's enemy
        /// becoming measurable never settles another realm's focus.
        /// </summary>
        private readonly FocusDeferral<Kingdom> _focusDeferral = new FocusDeferral<Kingdom>();

        /// <summary>
        /// Whether this party is committed to something it cannot simply walk away
        /// from. Vanilla counts any nearby force as an available defender; a party
        /// holding a siege line or locked in a battle is not one.
        /// </summary>
        public static bool IsTiedDown(MobileParty party)
        {
            if (party == null)
            {
                return false;
            }
            return party.MapEvent != null
                || party.BesiegedSettlement != null
                || (party.SiegeEvent != null && party.CurrentSettlement == null);
        }



        /// <summary>Drops the static per-campaign state at game end (T-0183).</summary>
        internal static void ResetCampaignState()
        {
            _committed = new Dictionary<Settlement, Dictionary<IFaction, float>>();
            _primaryEnemies = new Dictionary<IFaction, IFaction>();
        }

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, ChoosePrimaryEnemies);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        /// <summary>
        /// Whether this is the enemy the realm has decided to finish first. A
        /// kingdom at war on three fronts otherwise dribbles a party at each and
        /// concludes none of them.
        /// </summary>
        public static bool IsPrimaryEnemy(IFaction ourFaction, IFaction targetFaction)
        {
            if (ourFaction == null || targetFaction == null)
            {
                return false;
            }
            return _primaryEnemies.TryGetValue(ourFaction, out IFaction primary) && primary == targetFaction;
        }

        /// <summary>The enemy this faction has decided to finish first, or null when it has none.</summary>
        public static IFaction GetPrimaryEnemy(IFaction faction)
        {
            if (faction == null)
            {
                return null;
            }
            return _primaryEnemies.TryGetValue(faction, out IFaction primary) ? primary : null;
        }

        /// <summary>
        /// Picks one war per realm to press. The choice is where our territory
        /// actually meets theirs: the front with the most contact is the one that
        /// can be pushed, and the one that hurts most if left alone.
        /// </summary>
        private void ChoosePrimaryEnemies()
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings == null || !settings.EnableEnemyFocus)
            {
                _focusDeferral.Clear();
                if (_primaryEnemies.Count > 0)
                {
                    _primaryEnemies = new Dictionary<IFaction, IFaction>();
                }
                return;
            }

            Dictionary<IFaction, IFaction> fresh = new Dictionary<IFaction, IFaction>();
            foreach (Kingdom kingdom in Kingdom.All)
            {
                if (kingdom != null)
                {
                    ChoosePrimaryEnemy(kingdom, settings, fresh);
                }
            }
            _primaryEnemies = fresh;
        }

        /// <summary>
        /// Settles the focus of realms deferred earlier, as soon as one of their
        /// enemies has measurable strength. Realms still without one are skipped
        /// (and not logged again); realms that already have a focus are untouched.
        /// </summary>
        private void ResolveDeferredFocus()
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings == null || !settings.EnableEnemyFocus)
            {
                return;
            }

            foreach (Kingdom kingdom in _focusDeferral.DeferredRealms())
            {
                ChoosePrimaryEnemy(kingdom, settings, _primaryEnemies);
            }
        }

        /// <summary>
        /// Chooses one realm's primary enemy into <paramref name="primaryEnemies"/>.
        /// A realm none of whose enemies has measurable strength yet - lords not on
        /// the map at launch, or a faction that never gains any - is deferred and
        /// gets no focus: the fallback below would simply take whichever war happens
        /// to be listed first. Only the start of a deferral is logged.
        /// Bandit factions are never a focus (T-0150): realms are permanently at war
        /// with them, so a realm without a war against another realm would otherwise
        /// "concentrate" on looters. Bandits are handled by the bandit hunt.
        /// </summary>
        private void ChoosePrimaryEnemy(Kingdom kingdom, CoherentWarAISettings settings, Dictionary<IFaction, IFaction> primaryEnemies)
        {
            List<IFaction> enemies = new List<IFaction>(kingdom.FactionsAtWarWith.Count);
            if (!kingdom.IsEliminated)
            {
                for (int i = 0; i < kingdom.FactionsAtWarWith.Count; i++)
                {
                    IFaction enemy = kingdom.FactionsAtWarWith[i];
                    if (enemy != null && !enemy.IsBanditFaction)
                    {
                        enemies.Add(enemy);
                    }
                }
            }

            if (enemies.Count == 0)
            {
                primaryEnemies.Remove(kingdom);
                _focusDeferral.Update(kingdom, deferred: false);
                WarAiLog.Forget(FocusKey(kingdom));
                return;
            }

            List<float> strengths = new List<float>(enemies.Count);
            for (int i = 0; i < enemies.Count; i++)
            {
                strengths.Add(enemies[i].CurrentTotalStrength);
            }

            if (!FocusDeferral.HasMeasurableEnemy(strengths))
            {
                primaryEnemies.Remove(kingdom);
                WarAiLog.Forget(FocusKey(kingdom));
                if (_focusDeferral.Update(kingdom, deferred: true))
                {
                    WarAiLog.Decided(DayFeatures.Focus, true);
                    WarAiLog.WriteDetail("Focus", string.Format(
                        "{0} defers its focus: none of its {1} enemies has measurable strength (rechecked hourly)",
                        kingdom.Name, strengths.Count));
                }
                return;
            }
            _focusDeferral.Update(kingdom, deferred: false);

            // Shared borders are only counted once the realm has a measurable enemy:
            // a deferred realm is rechecked hourly and needs none.
            List<int> contacts = new List<int>(enemies.Count);
            for (int i = 0; i < enemies.Count; i++)
            {
                contacts.Add(CountSharedBorders(kingdom, enemies[i]));
            }

            // Strengths, enemies and contacts share one order: the filtered war list.
            // The fallback (no war shares a land
            // border) logs the chosen enemy's real strength and borders too (T-0150).
            int chosen = StrategicPriority.SelectPrimaryEnemy(strengths, contacts, settings.BorderWeight);
            IFaction best = chosen >= 0 ? enemies[chosen] : null;
            float bestStrength = chosen >= 0 ? strengths[chosen] : 0f;
            int bestContact = chosen >= 0 ? contacts[chosen] : 0;

            if (best != null)
            {
                primaryEnemies[kingdom] = best;
                // Said only when the chosen enemy changes (the detailed log counts the
                // days it stayed the same).
                if (WarAiLog.IsNews(FocusKey(kingdom), best.StringId))
                {
                    WarAiLog.WriteEvent("Focus", string.Format(
                        "{0} concentrates on {1} (strength {2:F0}, {3} shared borders) out of {4} wars",
                        kingdom.Name, best.Name, bestStrength, bestContact, enemies.Count));
                }
            }
        }

        private static string FocusKey(Kingdom kingdom)
        {
            return "Focus:" + kingdom.StringId;
        }

        /// <summary>Fortifications of ours that directly adjoin theirs.</summary>
        private static int CountSharedBorders(IFaction ours, IFaction theirs)
        {
            int contact = 0;
            foreach (Town fief in ours.Fiefs)
            {
                Settlement settlement = fief?.Settlement;
                if (settlement?.Town == null)
                {
                    continue;
                }

                foreach (Settlement neighbor in Models.SettlementNeighbors.Of(settlement))
                {
                    if (neighbor.MapFaction == theirs)
                    {
                        contact++;
                    }
                }
            }
            return contact;
        }

        /// <summary>Derived from live state; nothing to save.</summary>
        public override void SyncData(IDataStore dataStore)
        {
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            Recompute();
            ChoosePrimaryEnemies();
        }

        private void OnHourlyTick()
        {
            Recompute();
            // Clan strength is refreshed hourly by vanilla (KingdomManager.HourlyTickClan),
            // so a deferred focus (at launch or later) is settled within the hour its enemy becomes measurable.
            ResolveDeferredFocus();
        }

        /// <summary>
        /// Strength of the same realm already heading for a target, not counting the
        /// asking party - a lord must not be pushed off a target by his own presence.
        /// </summary>
        public static float GetCommittedStrengthExcluding(Settlement target, MobileParty party)
        {
            if (target == null || party == null)
            {
                return 0f;
            }
            if (!_committed.TryGetValue(target, out Dictionary<IFaction, float> byFaction))
            {
                return 0f;
            }

            IFaction faction = party.MapFaction;
            if (faction == null || !byFaction.TryGetValue(faction, out float total))
            {
                return 0f;
            }

            if (GetCommittedTarget(party) == target)
            {
                total -= GetPartyStrength(party);
            }
            return total < 0f ? 0f : total;
        }

        private void Recompute()
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings == null || !settings.EnableCoordination)
            {
                if (_committed.Count > 0)
                {
                    _committed = new Dictionary<Settlement, Dictionary<IFaction, float>>();
                }
                return;
            }

            Dictionary<Settlement, Dictionary<IFaction, float>> fresh
                = new Dictionary<Settlement, Dictionary<IFaction, float>>();

            foreach (MobileParty party in MobileParty.AllLordParties)
            {
                if (party == null || !party.IsActive || party.MapFaction == null)
                {
                    continue;
                }

                // Army members ride with their leader; counting them separately
                // would double-count the same men.
                if (party.Army != null && party.Army.LeaderParty != party)
                {
                    continue;
                }

                Settlement target = GetCommittedTarget(party);
                if (target == null)
                {
                    continue;
                }

                if (!fresh.TryGetValue(target, out Dictionary<IFaction, float> byFaction))
                {
                    byFaction = new Dictionary<IFaction, float>();
                    fresh[target] = byFaction;
                }

                IFaction faction = party.MapFaction;
                byFaction.TryGetValue(faction, out float running);
                byFaction[faction] = running + GetPartyStrength(party);
            }

            _committed = fresh;
        }

        /// <summary>
        /// The settlement a party is actually committed to attacking, or null. Only
        /// offensive intent counts - a lord passing by is not a claim.
        /// </summary>
        public static Settlement GetCommittedTarget(MobileParty party)
        {
            if (party.BesiegedSettlement != null)
            {
                return party.BesiegedSettlement;
            }
            if (party.DefaultBehavior == AiBehavior.BesiegeSettlement || party.DefaultBehavior == AiBehavior.RaidSettlement)
            {
                return party.TargetSettlement;
            }
            return null;
        }

        /// <summary>
        /// Strength a party represents. Members of an army report the whole army's
        /// strength, not their own share: that is what was recorded under the army
        /// leader, so subtracting anything else would leave a party seeing its own
        /// army as somebody else's commitment.
        /// </summary>
        private static float GetPartyStrength(MobileParty party)
        {
            if (party.Army != null)
            {
                return party.Army.EstimatedStrength;
            }
            return party.Party?.EstimatedStrength ?? 0f;
        }
    }
}

