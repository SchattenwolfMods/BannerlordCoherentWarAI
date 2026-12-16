# Design

This mod hooks the campaign AI through Bannerlord's standard extension points:
game-model overrides registered on the `CampaignGameStarter`, plus (for the
coordination layer) a `CampaignBehaviorBase`. It avoids Harmony on the AI hot
path; the coordinator publishes state that the target-score override reads.

## Slices

### Slice A - Target selection (`TargetScoreCalculatingModel`)
We subclass the vanilla target-score model and multiply the base score by two
toggleable factors (each has a no-op parameter shape for when the feature is
disabled; the shipped defaults are tuned to change behavior):

- **Overkill damping** - once an attacker is already comfortably stronger than a
  target's defenders, piling on *more* relative strength stops increasing the
  score. Value and front-coherence decide the target instead of "who is weakest".
- **Front coherence** - fiefs adjacent to our own territory (our front) are
  favored over distant soft targets, generalizing the front bias vanilla already
  applies to sieges so it also covers raids and other actions.

Both are implemented as pure functions (`Logic/TargetWeights`) with no engine
dependency, so they are unit-tested directly. The model override only wires
live game state (defender strength, neighbor ownership) into them.

### Slice C - Garrisons (`SettlementGarrisonModel`)
Scales garrison target size and auto-recruitment by a threat factor derived from
whether a settlement is on a hostile border and the local threat, so border fiefs
hold and refill larger garrisons while safe interior fiefs free troops for the field.

Local threat is measured by the mod itself (`GarrisonPlanner.ActiveThreat`), not
read from vanilla's `NearbyLandThreatIntensity`/`NearbyNavalThreatIntensity`.
Every ~3 h vanilla adds three times the threat value of each hostile party nearby
(bandits included, at half weight) plus a flat +0.6 for every alarmed own caravan
or villager party, and decays the total by only 0.85 - it has no fixed scale - and
it skips every party in an army. In a 31-day run it kept the gateway
multiplier at its cap (Qasira x2.72 on 30 of 31 days) while a marching enemy army
did not register at all.

The own measure: hostile lord parties and armies (an army once, through its
leader, with the whole army's strength) within vanilla's threat check radius
(`MobilePartyAIModel.GetSettlementNearbyThreatAndAllyCheckRadius`; land around
the gate, sea around the port for coastal fiefs), each weighted linearly from 1 at
the search centre to 0 at the radius, divided by the defenders - garrison plus
militia plus `AllyWeight` (0.25) of friendly lords nearby, never less than
`MinDefenceStrength` (50, about 40 mid-tier troops). Bandits, caravans and
villagers do not count; neither do enemies resting inside another settlement,
disbanding or leaderless enemy parties, or lords of allied kingdoms (neutral, as in
vanilla). The lord asking how many troops to take, and his army, never
count as defenders of that garrison. 1.0 means the enemy at the gate matches the
defence; `GarrisonThreatCap` (4) is reached only at a fourfold overmatch (against
an emptied fief: about 200 strength at the gate, a full lord party) or under siege.

The war posture's realm threat ratio (`WarPostureBehavior.GetThreatRatio`) reuses
this measure (T-0143) instead of vanilla's intensities. Each fortification
contributes `PosturePlanner.FiefThreat`: 1 under siege, 0 when the realm is not at
war, else `clamp01(activeThreat)` (1 = enemy lord strength near the gate matches
garrison + militia + 0.25 x friendly lords). The ratio is the mean over the realm's
fortifications (`PosturePlanner.ThreatRatio`), so bandit trouble no longer keeps a
realm defensive. It also feeds `CommandBehavior` (delegation) and
`BanditHuntBehavior`.

#### Border drill (G2)
Fortifications that face a kingdom at war with their owner train their garrison
harder: `CoherentDailyTroopXpBonusModel` adds `GarrisonDrillPlanner.DrillXp` to
vanilla's daily troop XP, which vanilla applies per man and day (`BorderDrillMaxXp` x
exposure, default max 10). Exposure = 0.2 + 0.4 x clamp01(gateway / 0.40) + 0.4 x
clamp01(threat), rounded away from zero, at least 1: a quiet plain border gets 2, a quiet
gateway (score from 0.40; observed maximum is about 0.44) 6, a fully threatened plain
border 6, both 10. The threat is `PosturePlanner.FiefThreat` of
`CoherentGarrisonModel.EstimateActiveThreat` (siege = 1), measured for all fortifications
once per day and at session launch by `BorderDrillBehavior` and read from that map by
the models and the panel (the wage path must not run the measurement itself). XP is 0 in
the interior, in peace, when the owner clan cannot pay (player clan: gold above 0; AI
clan: at least 10000 gold, because vanilla `DefaultClanFinanceModel.AddPartyExpense`
stops paying AI garrisons below 8000 gold and unpaid garrisons desert). An AI
clan that is drilling keeps on down to 9000 gold, and the decision is made once a day, so XP
and wage rest on the same purse. Under a garrison wage limit the surcharge may use at most
half of the room between base wage and limit (vanilla recruits from what is left), and the
XP is reduced to fit, 0 when not even 1 XP does. The price is a surcharge on the garrison wage (`CoherentPartyWageModel`,
`BorderDrillWagePerXp` +3 % per XP, so at most +30 % at 10 XP). It is paid:
vanilla's clan finance reads only the int `TotalWage`, which includes it. It is itemized
as a "Border drill" line in `TotalWageExplained`, but vanilla displays that explanation
only for the main party's wage tooltips, so for garrisons the line (and the gold per day)
is shown in the defense panel, not in the clan finance screen. Both models read one helper
(`CoherentBorderDrill`), so cost and benefit share their conditions. The XP bonus
is added, not multiplied, because vanilla's garrison XP routine returns early when
the bonus is not positive. The detailed log writes a `[Drill]` line when a fief's drill starts or moves between the
light, firm and hard band (the days it holds are counted in the day summary); the
compact log counts the grants and summarises them weekly (see "Decision log" below).

#### Defense panel (G3)
Player fiefs get a "Defense" option in the `town_keep` and `castle` menus, inserted right
behind vanilla's `manage_garrison` (`DefensePanelBehavior`, registered on
`OnAfterSessionLaunched` so vanilla's options already exist). `DefensePanelSnapshotBuilder`
reads the engine facts (active threat, enemies known through the sighting network only,
garrison and militia strength, target = vanilla ideal x our multiplier, wage limit, drill)
into an engine-free `DefensePanelSnapshot`; `DefensePanelPlanner` turns it into threat band,
two bar fractions, target fill and one recommendation. Patrol on/off per fief is stored as
two `List<string>` of settlement ids in `SyncData` (vanilla registers that container, not
`Dictionary<string,bool>`); unset fiefs follow `PlayerFiefPatrolDefault`.

The window (`DefensePanelLauncher`, `DefensePanelVM`, prefab `GUI/Prefabs/CoherentWarAI_DefensePanel.xml` plus
two row prefabs) is an own `GauntletLayer` (order 4000) added to the top screen (the map) so the
town or castle menu stays underneath. Vanilla model: `GauntletClanScreen`. Input is restricted and
the layer is the focus layer; Esc is polled per frame from `SubModule.OnApplicationTick`; time is
stopped and locked while open and restored on close. Teardown mirrors vanilla: remove layer, drop
focus, release movie, finalize the VM, unload sprite category `ui_clan` only if the panel loaded
it. Open, tick, close and refresh are wrapped in `WarAiLog.ErrorOnce`; a failure shows nothing
and logs once. Sections: threat (level, percent of the defence, known enemy groups from the
sighting network, at most four rows plus "and N more", an empty-state sentence), garrison
against enemy (two bars), target size (bar, reason line, wage limit line), one recommendation,
patrol (toggle bound to `SetPlayerPatrolEnabled`, status line "Patrol out: N men, H h" or "No detachment out",
from `GuardPatrolBehavior.TryGetDetachment`/`TroopsOut`), drill (XP/day and gold/day). Distances are shown as days of travel:
map distance / (`Campaign.EstimatedAverageLordPartySpeed` x 24 h), `DefensePanelPlanner.TravelDays`
(speed unit per hour is an assumption until seen on screen). All strings are `{=CWAI_...}`
with an English fallback; the German texts are in `ModuleData/Languages/DE/cwai_strings_de.xml`
(`LocalizationKeysTests` fails when a key has no German text). UI rules:
`docs/design/PRINZIPIEN.md`.
#### Guard patrols (G1)
`GuardPatrolBehavior` sends part of a threatened border garrison out as a leaderless
`CustomPartyComponent` party ("<fortress> Guard"). All rules live in the engine-free
`GuardPatrolPlanner`: dispatch only in the threat band (default 0.15 to 0.8, never at
parity or under siege), size = min(30 % of the garrison, surplus over max(vanilla
minimum 25/50, 60 % of the target size)); the target is the one the defense panel shows
(vanilla ideal strength x our multiplier, `GarrisonTargetPlanner`), converted to men with
the garrison's strength per man, none for an empty garrison), at least 20 men, one patrol per fortress,
max(2, border fortresses / 3) per realm, 30 on the map. Daily work runs only for
fortresses of realms at war; hourly work only for active patrols. Healthy regulars
move with their XP (wounded and heroes stay); the dungeon's prisoners stay. Prisoners the
patrol takes are handled like any AI party's: on entering its own fortress vanilla sells the
regular ones and hands over heroes (`PartiesSellPrisonerCampaignBehavior`); anything left at
the merge goes to the fortress dungeon (from where vanilla sells a share
of the regular prisoners every day). Vanilla AI does not make
a leaderless custom party engage, so the behavior picks the weakest hostile party in
the patrol radius that it outmatches 1.5 to 1 and issues `SetMoveEngageParty`. The
patrol ends on time, threat gone, losses, siege or loss of the home fortress, goes to
the home or nearest own fortress and merges into its garrison on `SettlementEntered`
(a garrison party is created via `Settlement.AddGarrisonParty` if missing); with no
fortress left the party is disbanded. While a patrol is out,
`CoherentGarrisonModel.FindNumberOfTroopsToTakeFromGarrison` sizes the lord's take
against garrison plus detachment (rule 7). Persistence: parallel `List<string>` and
`List<float>` of vanilla types (party id, home id, start hour, start strength), no own
saveable types; on load, stale entries are dropped and unlisted parties named like ours
are adopted and sent home (matched by home settlement and the localized name, so the game
language does not matter; the factory cannot set a StringId). Player fiefs patrol only when
the per-fief switch in the defense panel is on (default `PlayerFiefPatrolDefault`, off). Switching the feature off or the MCM recall button sends
all patrols home. Log category `[Patrol]`: the detailed log has a line per dispatch, engagement,
ending and merge; the compact log counts those weekly and keeps only the abnormal lines (aborted or
failed dispatch, adopted or disbanded party, no fortress reachable, merge postponed, incomplete or
given up, settings warning), each at most once per party or fortress until its state changes.

### Slice B - Strategic coordinator (`CampaignBehaviorBase`)
A per-kingdom strategic layer that derives fronts and per-objective "claims" from
live game state, then publishes a bias map the Slice A model reads. It caps how
much force piles onto a single objective (anti-dogpile), concentrates on a
primary enemy, and pre-positions defenders on threatened border fiefs via party
objectives. State is derived, never persisted - the mod is add/remove safe.

## Non-goals
- **Diplomacy decisions** (declare war / make peace / alliances) are out of
  scope; this mod coexists with the Diplomacy mod instead of overriding
  `DiplomacyModel`.
- **Battle/tactical AI** is untouched; this is campaign-map strategy only.

## Decision log
`WarAiLog` writes in one of two modes, chosen by the MCM switch "Detailed decision log"
(`DetailedDecisionLog`, on by default until the public release, read again hourly so it can flip mid-campaign;
`EnableLogging` off still means no file at all, errors to the game's own log).
- **Compact (the off position):** a real 31-day session wrote 431 KB in the detailed format; the compact
  log targets well under 50 KB per 30 days. It keeps `[Init]`, `[Error]`, `[Outcome]`, the weekly
  `[Map]`, `[Panel]`, `[Hysteresis]`, `[MapMarker]`, `[WarSituation]` and `[Score]` as before, the
  command launch and chain lines, delegations, non-zero contention, the abnormal patrol lines,
  one `[Focus]` line when a realm's chosen enemy changes, and one `[Gateway]` line (top five) when
  that list changes, and once at launch. Everything that repeats daily is counted instead
  (`LogDigest`: posture averages per realm, the day's effect shares, drill grants, naval orders
  and drops, patrol steps) and written under a "week in review" heading right after the weekly map
  and once more when the game ends. Lines about something that can happen at any time of day
  (`WarAiLog.WriteEvent`) carry the in-game date as a prefix, because the compact log has no daily
  headings. `ChangeGate` keeps a repeating fact out of the log until its value changes.
- **Detailed (default, the proof log, T-0625):** meant to let a reader judge each feature as
  proven, not seen or wrong. `SessionHeader` writes `[Session]` (mod version, git commit stamped
  at build time into `obj\BuildInfo.g.cs` with `-dirty` for a changed tree, game version) and one
  `[Settings] Name=value` line per MCM value (reflection, `SettingsSnapshot`); a setting changed
  mid-game is logged as `[Settings] changed: Name=new (was old)`. A decision is written when it is
  new or changed; `DecisionTracker` (bounded, reset per campaign) counts repeats, ignoring drifting
  numbers. Posture: one kingdom line a day, ending in `; marshals: <heroes|none>`, and a
  `MARSHAL|attacks|defends` line only when a lord's role changes. Gateway table: only when its
  members change. The `day summary` section is written at the end of the daily tick chain
  (`DaySummaryBehavior`, registered first so it runs last) and once more, marked partial, when the game
  ends: `[Contention]`, one `[Day]` line per switched-on feature (decisions, how many new or changed,
  results, or `0 today`; counters in `DaySummary`/`DayFeatures`), one `[Day]` line with the means of the
  score factors (`FactorMeans`) and one `[Day] baseline <realm>` line per realm (the odds it typically
  fights at, the input of the overkill damping). Counters of features the engine ticks per settlement
  or party land in the block of the pass after their tick. An order is written again when its
  recipient's role (attacker, marshal, defender) changed, and an order that ends (expired, dropped)
  writes a line and is forgotten. `[UI]` lines log open, close (button, key, Esc) and clicks of the
  defense panel and war situation window and the MCM recall button. `LogRotationPolicy` caps a file
  at 10 MB: the full file becomes `CoherentWarAI.part1.log`, a new file starts with the header and
  repeats the open decisions; at the next start the previous session becomes `.previous.log`. Target
  scoring may run on the campaign AI's background thread, so the buffer, the day counters and the
  trackers behind `WarAiLog` are guarded by one lock (`WarAiLog.Gate`, in-memory work only); the
  file is written outside it, by one flusher at a time, and a failed rotation (file held open by a
  tail tool) keeps appending to the current file and retries after another megabyte. `tools/Check-CommandLog.ps1` and `tools/Compare-Ac25a.ps1` read
  this format and the older one; the `[Init]` lines end in `, detailed log: True`. Nothing is
  collected for the weekly summary. The test rig switches it on for every campaign
  (`tests/InGame/README.md`); `Check-CommandLog.ps1` stops with one message on a log whose `[Init]`
  line says `detailed log: False`.
Call sites choose by method: `Write` (both modes), `WriteDetail` / `SectionDetail` (detailed only),
`WriteEvent` (both, dated in compact), and `WarAiLog.Digest` guarded by `WarAiLog.Summarizing`.

## Compatibility notes
- Each model override extends the previously registered model of its type
  (`BaseModel`, e.g. NavalDLC's) rather than replacing vanilla outright.
- If the mod's own logic throws inside one of the three model overrides, the
  previous model's result is returned and one `[Error]` line per cause and session
  is written to the mod log (`WarAiLog.ErrorOnce`; with logging off, to the
  game's own log). The posture threat ratio guards its per-fief measure the same
  way (an unmeasurable fief counts as unthreatened).
- Naval navigation and port targeting are left to vanilla. The only naval order
  the mod issues is a patrol (`NavalPatrolPlanner` / `NavalPatrolDispatch`), which
  still ranks ports by vanilla `NearbyNavalThreatIntensity` minus
  `NearbyNavalAllyIntensity`.
- `NavalInitiativeGuardModel` wraps the DLC's `NavalDLCMobilePartyAIModel` and is
  registered only when that model is. The DLC reads the faction of the port closest
  to a pirate target without a null check; `GetClosestEntranceToFace` returns no
  port for some sea faces, and the NullReferenceException ends the game. The guard
  catches it only when all of that holds (lord at sea, bandit target to engage, no
  closest port for its face) and returns what the DLC returns for pirates in foreign
  waters: no initiative target. The check is an exception filter, so anything else
  passes through untouched. Party AI ticks on a background thread; the guard only
  counts there, and the daily `[Guard]` log line is written on the main thread.
- The Workshop mod `Bannerlord.Diplomacy` registers no military game models (it
  Harmony-patches `DiplomacyModel`, clan politics, kingdom decisions and
  make-peace), so there is no model collision. Based on its decompiled code, not
  yet tested in game.
