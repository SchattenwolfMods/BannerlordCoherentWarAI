# In-game test scenarios

`CoherentWarAI.Scenarios` is a plugin module for the Bannerlord test rig (the sibling
`BannerlordTestRig` repo). It holds `IScenario` implementations that the rig's harness
(`TestRig.Harness`) discovers and runs inside a real campaign.

It exists for the test rig only. It is not part of the shipped mod, not in the normal mod build
and not in any solution; never install it for normal play.

## Build

The rig runner builds it, not you. It builds `src/CoherentWarAI/CoherentWarAI.csproj`, then the
harness, then `CoherentWarAI.Scenarios/CoherentWarAI.Scenarios.csproj`, all with the same
`/p:BannerlordModulesPath=<stage folder>`. This project references the staged `CoherentWarAI.dll`
and `TestRig.Harness.dll` from that folder and copies its own DLL, PDB and `SubModule.xml` to
`<stage folder>\CoherentWarAI.Scenarios\`.

## Detailed log is forced on

The rig's suites (`tools/Check-CommandLog.ps1`, `tools/Compare-Ac25a.ps1`) parse the detailed decision log (daily tables, every
order), which the mod writes with the MCM switch "Detailed decision log" on (the default until the public release; since T-0625 with a session header, a day summary block, marshals on the posture line and role lines only on change; the tools read it and the older format).
`ScenariosSubModule` therefore sets `CoherentWarAIMcmSettings.Instance.DetailedDecisionLog = true` in memory (never saved to the
MCM file) in `OnBeforeInitialModuleScreenSetAsRoot`, with a retry on the application tick until the MCM page exists. That is before the harness starts the
campaign (it does so from its own application tick, after arming itself in the initial state), so it is also before
CoherentWarAI's `InitializeGameStarter` copies the page into the settings the log reads. The `[Init]` lines then end in
`detailed log: True`. The long-term variants `coherentwarai.longterm-on`, `-off`, `-noposture*` and `-nodoctrine` (T-0632, below) keep the compact
log (check their `[Init]` line: with the new default they only stay compact if they switch it off), `-nodrill` writes the detailed one; use `-on` to see what players get. Do not feed such a log to the check scripts: `Check-CommandLog.ps1` stops with
exit 1 on a log whose `[Init]` line says `detailed log: False`.

## Scenarios

| Id | Class | Checks |
|----|-------|--------|
| `coherentwarai.health` | `HealthScenario` | all 9 campaign behaviors are registered; the 5 GameModels (target score, garrison, army management, daily troop XP, party wage) are the active ones; the War Sails crash guard model is active exactly when the DLC is. Runs with time stopped. As a health scenario it runs before and after a soak; the second run also checks that the mod log has no `[Error]` line since the first. That is a tripwire only: the five model overrides and the posture threat ratio catch their own exceptions, fall back (previous model's result, or an unthreatened fief) and write one `[Error]` line per cause and session (`WarAiLog.ErrorOnce`), so the tripwire has real catch sites behind it; with the MCM `EnableLogging` setting off the line goes to the game's log instead, which this check does not read; uncaught exceptions are covered by the rig's exception classification (`exceptions.own`). |
| `coherentwarai.defense-panel` | `DefensePanelScenario` | G3 defense panel. Grants the player clan a castle if it has none (owner restored afterwards), enters it, runs the consequence of the `cwai_defense` menu option, waits for the layer `CoherentWarAI_DefensePanel`, then checks title, context line, all six section headers, the rows, the enemy list or its empty-state sentence, at least 14 `HintWidget`s, the patrol toggle and status line; flips the toggle through the view model and checks the stored value; closes through the close action and checks that layer and view model are gone. Screenshots of the filled and the empty state are marked in the code and not taken yet (the harness has no screenshot call). |
| `coherentwarai.war-situation` | `WarSituationScenario` | Slice 2 war situation window. Joins a kingdom when the player has none (checks first that the window stays mute without a realm, leaves again at the end), opens the window through the launcher, waits for the layer `CoherentWarAI_WarSituation`, checks title, context, the six section headers, the rows and each list (rows or its empty-state sentence), time lock and focus; closes through the window-key toggle, the footer button and the Esc path and checks time mode and focus after each; checks that `WarSituationMapView` is registered. No screenshot call yet. The harness cannot press keys, so the key poller (`WarSituationMapView`, modifier and map-state guards, configured key) is not exercised in the rig; only the launcher entry points and the view registration are. Joining a realm only happens for a clan with no fiefs and no wars, otherwise `setup.realm` fails with the reason. |
| `coherentwarai.guard-patrol` | `GuardPatrolScenario` | G1 guard patrols. Picks the fortress of a realm at war with at least 80 regulars that lies closest to an enemy fortress, triggers one dispatch through `GuardPatrolBehavior.DispatchForTest` (skips only the threat trigger; caps, sizes and minimum crew still apply) and checks that a detachment exists, its size is within 20 men and 30 % of the regulars, the garrison shrank by exactly that many men and `TroopsOut` equals it. Then `RecallAll()`, up to 4 days until the party is gone, and checks `TroopsOut` is 0 and the garrison got back the men alive at last sight (plus normal recruits/healing). `RecallAll()` again in `finally`. Fails at `setup.fortress` when the save has no such fortress. |
| `coherentwarai.garrison-telemetry` | `GarrisonTelemetryScenario` | T-0618 garrison sizes of AI-owned fortresses in the CW-DIP soak (suite CW-DIP, `health=` bracket, so it runs at day 0 and again after the 30 days; never yields a wait). Day 0: snapshots men and strength per fief and registers listeners (daily tick, siege started, owner changed). After the soak: one harness-log line per fief (`garrison-telemetry: <id> ... men d0/d15/dN, min/max, str d0/d15/dN, flags`) plus a summary line; the log table is the artifact. Checks `telemetry.fiefs-found`, `telemetry.bracket`, `telemetry.no-exception`, `telemetry.sampled` (daily samples >= days requested - 5) and `telemetry.floor` (no fief that started at or above the vanilla minimum, 25 castle / 50 town, fell below it unless besieged, captured or starving). |
| `coherentwarai.naval-crash-guard` | `NavalCrashGuardScenario` | The War Sails pirate crash, forced (needs War Sails). Finds open sea whose map face has no closest port, puts a lord with ships and a pirate party there and asks the party AI model: guard off must throw the DLC's NullReferenceException (`off.crashes`), guard on must give no target and count one (`on.*`), and against a stand-in model that always throws the guard must let the exception through as soon as one condition of its case is missing (`only.*`). Then the game's own AI tick runs for that lord, the count has moved (`live.caught`), two days pass, the campaign survives and the log has at most one `[Guard]` line per day (`live.log-lines`). Moves two parties, so do not run it before a scenario that compares campaigns. |
| `coherentwarai.ac25a-digest` | `Ac25aDigestScenario` | Observer for AC25a, vanilla data only. Subscribes to `CampaignEvents.ArmyCreated`, then advances `days` (`IScenarioContext.DaysRequested`) days one at a time and writes a digest to the harness log. Checks `setup.days-requested` (`days` > 0), `digest.days-aligned` (every one-day step lands exactly one day after the previous: days start+1 .. start+`days`), `digest.kingdoms` (at least one kingdom line) and `digest.created-errors` (no exception in the `ArmyCreated` listener; it is caught and counted, never thrown into the campaign). The `digest done` line also counts created events skipped for lack of a kingdom or leader hero. Judged offline by `tools/Compare-Ac25a.ps1`. Needs a run with `days` >= 1; the per-scenario time limit (300 s) caps it at roughly 80 days. |
| `coherentwarai.longterm-on`, `-off`, `-nodrill`, `-noposture`, `-nodoctrine`, `-noposture-nodoctrine` | `LongTermOnScenario`, `LongTermOffScenario`, `LongTermNoDrillScenario`, ... (base `LongTermScenario`) | T-0632 long-term telemetry, health scenarios (`health=<id>`, run 252 days). See "Long-term runs" below. Checks `lt.variant` (the bool settings of `CoherentWarAISettings.Current` match the variant), `lt.map`, `lt.no-exception`, `lt.sampled`. |

### AC25a digest format (v1)

One harness-log line per living kingdom and day, plus one per army created, plus one date line for the start day and for every digested day. The date line maps the harness day to the calendar date in `WarAiLog.GameDate()` format, which heads every mod-log section. The start day is the harness day the scenario started on (not necessarily 0). Names are the plain `Name.ToString()` of the kingdom and hero, as in the mod log, because the comparer joins on (kingdom, name). `ruler01` is `1` for the kingdom leader.

A created line ends with its own `calendar=` date, taken when the event fires. The harness day (`day=`) only advances when the scenario runner ticks, so an army created after the daily tick but before that tick still carries the previous day. The field was appended to v1; the comparer dates an army by tick order (see below) and uses the field as a cross-check, or, when the harness log has no tick lines, as the army's date (else the date line of `day=` for older digests).

```
ac25a v1 date day=<d> calendar=Year <y>, <Season> <n>
ac25a v1 day=<d> kingdom=<id>|<name> armies=<n> leaders=<heroId>|<name>|<ruler01>|<playerClan01>;...
ac25a v1 created day=<d> kingdom=<id>|<name> leader=<heroId>|<name>|<ruler01>|<playerClan01> calendar=Year <y>, <Season> <n>
```

### How the comparer judges an army (AC25a invariant)

The full rules are in the help of `tools/Compare-Ac25a.ps1` (`Get-Help tools\Compare-Ac25a.ps1 -Full`). In short: the army model asks `CommandBehavior.HoldsDomain(Offense)` when the army is raised, and `WarPostureBehavior` replaces each kingdom's Offense holder set with the MARSHAL lines of its posture block once per posture tick (session launch, then every daily tick). A kingdom without a block in a tick holds no Offense after it in builds that write the clear marker `[Command] Offense holders cleared each posture tick` (T-0118); for older builds the comparer keeps its previous set, as those builds did. Vanilla raises AI armies only in the hourly party AI, which runs after the whole daily-tick dispatch, so an army is governed by the posture of the most recent daily tick before it. The comparer reads that from the order of `harness.log`: the last rig line `DailyTick <n> done` before the created line names the tick, and the date line of day n gives its calendar date D (it may come after the created line, whose `day=` still lags). The governing block is the kingdom's last daily block of D, or its last earlier block when D has none; before the first `DailyTick` line it is the session-launch block (the kingdom's block in the first war posture section of the mod log). The session-launch block clears nobody unless the mod log has the launch marker `[Command] Offense holders from session launch: <n> kingdom(s)` after that section: older builds wipe the launch holder set right after publishing it, so a MARSHAL line there is ambiguous ("session-launch holders reset by CommandBehavior (build without launch marker)"). The army is cleared when the leader is MARSHAL in that block, ambiguous (WARN) when he holds Offense only as delegate on D or his army was not seen being created, and a violation when none of that applies. The invariant is Passed only with at least one cleared episode and none ambiguous; any ambiguous episode makes it Inconclusive, any violation Failed. A created `calendar=` earlier than D is impossible and only gives a WARN. The run is unusable (Inconclusive) when its tick order is broken (DailyTick numbers not 1, 2, 3, ..., a date line of day n not after `DailyTick n done`, or a created `calendar=` later than the date of the next daily tick; the tick fires in the morning, so `calendar=` may legitimately be D or the next day), or when `CoherentWarAI.log` lacks a complete war posture section (one that another section header follows) for a governing date or for the date of the last daily tick: the mod log stops writing after one failed flush. Without any `DailyTick` line (WARN "tick order unavailable") the comparer falls back to the calendar date C of the created line and both blocks that can have governed it: G, the kingdom's last block of C (or its last earlier block), and P, the block before G; cleared needs MARSHAL in both, MARSHAL in only one is ambiguous. Rulers are exempt.


## Long-term runs (T-0632)

Question: does the mod make the campaign AI wage war more coherently than vanilla? One run is one variant, same seed on all variants; run.cfg `health=<id>`, `days=252` (3 years of 84 days), unattended.

| Variant id | Settings in force |
|------------|-------------------|
| `coherentwarai.longterm-on` | every `Enable*`/`Show*` switch at the default of the code (so leftovers in the saved MCM file cannot matter) |
| `coherentwarai.longterm-off` | every `Enable*`/`Show*` switch off except `EnableLogging` and `EnableNavalCrashGuard`, plus `CoherentWarAISettings.Current.CountNearbyDefenders = false` (not on the MCM page; with it on the target score still gets the Visibility weight) |
| `coherentwarai.longterm-nodrill` | like on, `EnableBorderDrill = false` |
| `coherentwarai.longterm-noposture` | like on, `EnableDefensivePosture = false`. Same as on since the posture is off by default; runs up to commit `9beb7bc` had it on in `on`, so never mix older and newer `on` runs |
| `coherentwarai.longterm-nodoctrine` | like on, `EnableMarshalDoctrine = false`: every lord may raise an army |
| `coherentwarai.longterm-noposture-nodoctrine` | both off |
| `coherentwarai.longterm-only-<group>` | like off, but this feature group on: what does the group do alone? Groups: `posture`, `doctrine`, `orders` (chain of command, naval orders), `scoring` (target scores, hysteresis, coordination, enemy focus, sightings and knowledge), `fiefs` (garrisons, drill, guard patrols, route analysis, gateway defence), `bandits` |
| `coherentwarai.longterm-noorders`, `-noscoring`, `-nofiefs`, `-nobandits` | like on, this group off: what comes back without it? (`-noposture` and `-nodoctrine` above belong to the same set) |

`ScenariosSubModule` reads the `health=` line of run.cfg at load and sets the properties of `CoherentWarAIMcmSettings.Instance` in memory (never saved) in `OnBeforeInitialModuleScreenSetAsRoot` (MCM registers its settings in its own hook of the same name and this module loads after it), with a retry per application tick; the harness starts the campaign later, from its tick, and CoherentWarAI applies the page in `InitializeGameStarter`. Without a longterm id in run.cfg nothing is changed. Proof at day 0: line `lt1 settings variant=... <Name>=0|1 ...` (every bool of `CoherentWarAISettings.Current`) and check `lt.variant`. Variant choice and run.cfg parsing: `LongTermVariants.cs` (engine-free).

### Log format `lt1`

Raw events go through the day-0 `ctx.Log`, which stays usable from listeners (it forwards to the harness log without a state test; verified in the harness source). In harness.log every line reads `<seconds> scenario <id>: lt1 <kind> key=value ...`; the analyzer searches for ` lt1 `. Values never contain spaces, floats use the invariant culture, ids are `StringId`s (`-` = none). `day` is in-game days since the day-0 call (decimals). Every listener catches its own exceptions and counts them; check `lt.no-exception` reports them. The recorder never changes game state. Units: distances are map units; `UnitsPerHour` = 4.5 (a "travel day" = 108 units) is a fixed constant used for buckets, `eta_h` uses the party's own `Speed`.

| Kind | Fields |
|------|--------|
| `start` | `variant forts days unit_per_hour` |
| `settings` | `variant` then every bool setting `Name=0|1` (day 0 and at the end) |
| `values` | every numeric setting `Name=value` (day 0 and at the end); the long-term variants start from the page defaults, not from what is saved on the PC |
| `map` | day 0, one per fortification: `fief type(town/castle) kingdom class(core/frontier) gate` (gate = score of the mod's `ChokepointAnalyzer`, recomputed here with the same algorithm; refreshed monthly for `battle`, not re-logged) |
| `owner` | `day fief from from_clan to to_clan detail class0 class_loser gate owner_dist owner_act` (`class_loser` = core/frontier for the losing kingdom just before the change; `owner_*` = old owner's party distance and activity at that moment) |
| `siege-start` | `day fief owner_clan kingdom besieger men parties def_garrison def_militia def_lords def_lord_men owner_dist owner_act` |
| `siege-relief` | `day fief how(field-force/siege-outside) by after` (first own-side field force targeting the fief within 6 h travel, or a siege-outside map event; `after` = days since siege start) |
| `siege-end` | `day fief reason(captured/lifted) duration relieved`; written up to 2 h late, `day` is the real end |
| `battle` | map event ended, both sides > 0 men, at least one side a kingdom's lord party, >= 100 men: `day type att def att_men def_men winner fief dist gate ftype fclass` (fief = nearest fortification; sides: att/def kingdoms at start) |
| `army` | daily, per living kingdom army: `day kingdom id parties men state target side beh waiting` (beh = the leader's behavior, waiting = the army still waits for members; id = leader id @ creation day; state rules in the code comment of `ArmyState`; side = own/enemy/other/none) |
| `army-created` | `day kingdom id leader parties men target side type gathering called=hero:distLeader:distTarget,...` |
| `army-depart` | the army left the gathering state: `day kingdom id gather_days men parties` |
| `army-gone` | `day kingdom id reason lifetime took_part` |
| `war`, `peace` | `day a b detail` |
| `month` | every 21 days, per kingdom: `day kingdom fiefs strength lords armies wars garrison_sum garrison_median clans gold_median clans_under_8000` |
| `lords` | monthly average of daily samples per kingdom: lord party leaders by distance to the nearest fortification of their own clan (`clan_*`, `clan_nofief` = clan without a fief) and of their kingdom (`kin_*`), buckets in travel days `lt05`, `05_1`, `1_2`, `2_4`, `gt4`; `wandering` (no army, siege, battle, settlement or defend/besiege/raid behaviour and more than 1 travel day from kingdom ground), `prisoners`, `noparty` (heroes of the kingdom without a party), `n` |
| `troops` | monthly average per kingdom: `field_own field_enemy field_other` (men of lord parties by owner of the nearest fortification), `enemy_dist` (men-weighted), `garrison militia` |
| `drill` | monthly per kingdom: `surcharge wage share clan_days_under_8000 clans_under_8000`. `CoherentPartyWageModel.BaseTotalWage` is internal, so the surcharge is the "Border drill" line of `garrisonParty.TotalWageExplained` (public; the number is already gold), wage = its result; only AI-owned fortifications |
| `ai-crash` | `day count`: crashes of the War Sails party AI the mod's `NavalInitiativeGuardModel` prevented since the last line (at most one line per hour; all counted in `total ai_crashes`). The guard stays on in every variant, `-off` included; without it NavalDLC 1.3.7 ends the game. Logs from before T-0642 name the party and its target instead |
| `player` | monthly: `day alive prisoner in_event party_men party_active` |
| `total` | monthly and at the end (`final=1`): counts so far, changes inside a kingdom not counted as owner changes (`owner_changes flipped2 sieges_started sieges_captured sieges_lifted battles armies_created armies_gone episodes exceptions`) |
| `threat-start` | pre-siege reinforcement (the player never fights here, so only AI against AI is measured). A hostile army or lord party group of >= 100 men, at least half of the men inside the fief, whose army target / besiege behaviour is a fortification of a kingdom it is at war with, starts an episode: `day ep fief kingdom owner_clan owner besieger hostile men dist eta_h def_garrison def_militia def_lords def_lord_men lords owner_dist owner_act gate class0` (`lords` = lord parties of the defending kingdom) |
| `threat-lord` | at the end of the episode, one line per friendly lord that headed for the fief (target, defend/goto behaviour, or army target) or entered it: `ep fief hero clan owner owner_clan men dist0 react_h entered enter_h phase(before/during/none)` (`owner` = leader of the owning clan; hours counted from episode start; lords inside at the start are defenders and not listed) |
| `threat-end` | `day ep fief reason(hostile-left/timeout/siege-captured/siege-lifted) dur_h siege siege_h pre_lords pre_men siege_lords siege_men def_start def_siege outcome`. The episode ends 12 h after the last hostile sighting (not while besieged), after 10 days without siege, or when the siege ends; a siege without earlier episode opens one at its start |

Not recorded: the "within 1.5 travel days and closing in" trigger without a target (only targeted groups open an episode, the detection stays cheap), and per-lord lines for lords that did not react.

### Log volume

Estimate for 252 days: about 25 armies x 252 days x 130 bytes (army lines) = 0.8 MB, battles and sieges a few hundred KB, month/lords/troops/drill lines 12 months x 8 kingdoms x 4 lines x 250 bytes = 0.1 MB, threat lines under 0.3 MB: 1.5 to 3 MB, well below 10 MB. Cost per game day: one pass over all lord parties x all fortifications (about 250 x 100 distance computations) plus one wage explanation per garrison; hourly: one pass over the lord parties for threat detection plus the friendly lords of fiefs with an open episode.

### Analyzer

`tools/Analyze-LongTerm.py --on <logs> --off <logs> [--json out.json] [--gate 0.20]` (Python 3, standard library) turns the `lt1` lines of one or more harness logs per side into one Markdown table per hypothesis (H1 back-and-forth, H2 core defended, H3 bigger battles at chokepoints, H4 pinning plus second strike, H5 posture, H6 owner attachment, H7 pre-siege reinforcement, context, P4 to P6). The direction that counts as "better" is the `DIRECTION` table in the script. `--ablation <logs of on, off and any other variant>` prints one table per metric with all variants side by side and the share of the on/off gap each one covers. Tests: `python -m unittest tests/tools/test_analyze_longterm.py`.
