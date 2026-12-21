# Bannerlord Coherent War AI

A gameplay mod for **Mount & Blade II: Bannerlord** that makes the campaign AI
wage war more coherently. Focus: AI/logic, not graphics.

> **Status: work in progress.** Targets game **v1.5.7** (with the War Sails /
> Naval DLC). Built as a standalone module on vanilla anchors - not a fork.

## What it does

Vanilla campaign AI tends to pile every lord onto whichever fief is momentarily
weakest, fights incoherent multi-front wars, and leaves realms undefended until
they are already under attack. This mod addresses that through clean, additive
overrides of the vanilla decision models:

- **Fixed roles (optional, off by default):** gives every lord a daily posture:
  most lords defend, and only a limited number - scaled down as more of the realm
  comes under threat, and picked by strength and the lord's Valor - are released
  to attack. Defending lords never pick sieges or raids, attacking lords never
  ride to a relief, and a matching mission scores higher (x1.44) - the rules game
  v1.4.8 applied through its party objective, which v1.5.7 removed. Two smaller
  v1.4.8 effects of a defensive posture are not restored in this port: the lowered
  attack initiative (which made a defending lord less eager to chase minor,
  non-lord parties) could be set through the public `SetInitiative`, but whether
  that would survive vanilla's own hourly initiative update is not yet verified in
  game; and the x1.2 bonus for intercepting enemy parties has no hook of its own
  and could only be approximated.
  The posture lives only in memory, never in your save. How threatened a realm is
  (which decides how many lords may attack) is measured with the same per-fief
  measure the garrisons use: only hostile lord parties and armies near a fortification
  count, so bandits, caravans and villagers no longer keep a realm defensive.
  Why it is off: in 84-day test campaigns (three seeds each, the player idle) armies spent
  0.3 % of their time defending with the roles on and 6.7 % with them off, and 34 %
  instead of 62 % of the other lords reacted to a siege of their realm (medians). Lords
  released to attack never ride to a relief, and army leaders come from that group. To
  switch it back on: Options -> Mod Options -> Coherent War AI -> "1. Defence first" ->
  "Lords defend by default"; it works in a running campaign, without a restart.
- **Marshal doctrine:** only a few designated marshals per realm raise armies, so
  the realm no longer fields many small, uncoordinated ones.
- **Target selection:** de-greeds the target score so overwhelming a soft target
  no longer beats attacking a coherent, reachable objective on your own front.
- **No more dithering at the gates:** vanilla re-decides every target from scratch
  each tick against a single hard threshold, so a lord in front of a castle flips
  between attacking and aborting whenever the defenders change - which is also
  exploitable by stepping in and out of a settlement. Committing to a target and
  sticking with one now use different thresholds, and a fresh commitment is not
  reconsidered over momentary noise (though an outright collapse still ends it).
- **Garrisons that reflect the map:** vanilla sizes garrisons from economics
  alone, so the fief the enemy marches through is defended no better than one
  deep inside the realm, and one-troop-a-day recruitment cannot refill it between
  raids. Garrison size and recruitment now scale with how exposed a settlement
  is - and **chokepoints**, the fiefs that both face foreign ground and shield
  friendly ground behind them, are held hardest. Quiet interior holdings shrink
  instead, giving those troops back to the field army.
- **Border drill:** garrisons of fortresses facing an enemy at war train harder: up to
  10 extra XP per man and day (a quiet plain border 2, a gateway or a threatened fief more;
  vanilla castle training fields give 3 to 5). The owner pays for it through a
  "Border drill" surcharge on the garrison wage (at most +30 % with the defaults), and only
  while the clan can afford it (the player: any gold; AI clans: at least 10000 gold, since
  vanilla stops paying AI garrisons below 8000). Under a garrison wage limit the drill is
  reduced to what the limit allows. The surcharge is part of the paid
  wage; it is itemized in the defense panel (vanilla's clan finance shows no line for it).
- **Defense panel:** a "Defense" entry in the keep and castle menus of your own fiefs
  (threat, garrison against known enemies, target size, one recommendation, patrol and drill
  status) that opens a popup window in the game's own look, in English and German. Esc closes
  it. Can be switched off in MCM.
- **Guard patrols:** a threatened border fortress at war sends part of its
  garrison out as a patrol against clearly weaker enemies nearby and takes the
  men back afterwards (wounded and XP kept). Player fiefs follow the per-fief switch
  in the defense panel (default `PlayerFiefPatrolDefault`, off).
- **Strategic coordination:** a faction-level layer that stops lords dogpiling one
  fief (claims on targets) and concentrates force on a primary enemy.
- **Chain of command:** orders flow down and recommendations up between ruler,
  marshals and lords, in the domains offense, defense and naval; a busy marshal
  can delegate.
- **Local, delayed knowledge:** a sighting network carries word of enemy forces
  between a realm's lords like a rider would, so a realm learns of an invasion late
  and nearest-first. Enemy settlements your realm has no recent word of are marked
  with a question mark on the map.
- **Bandit hunt:** idle defending lords are sent after bandits, which vanilla lords
  never seek out - only while the realm is not in an even war.
- **Naval patrols:** with War Sails, ports under naval threat get patrols. Patrols
  are the only naval order the mod issues.
- **Tuning and diagnostics:** all weights and toggles are in the in-game settings
  menu (MCM v5); an outcome log and a mod log record what the AI did. If the mod's
  own logic throws, the vanilla result is used instead and one error line per cause
  is written to the log. Until the public release the log is the detailed proof log: a
  session header (version, git commit, game version, every setting), one line per new or
  changed decision (repeats are only counted), a daily summary with one line per feature
  ("0 today" when it did nothing) and a `[UI]` line per open, close and click in the mod's
  windows. An `[Encounter]` line names two armies of realms at war that come within vanilla's
  search radius for a fight (names, realm, men, army type, role, what each is doing, distance)
  and later says whether they fought or passed each other; the daily summary counts both. This
  only observes, it changes nothing in the game. At most 10 MB per file, two files per session. Switch off "Detailed decision log"
  under Diagnostics for the compact log (outcomes, changes, weekly summaries and errors);
  "Write a decision log" off writes no file at all.

Each slice can be toggled off, and every weight has a no-op parameter shape, so a
disabled or partially built feature is a no-op rather than a regression (the
*shipped* defaults are, of course, tuned to actually change behavior). Diplomacy
(declare-war /
make-peace decisions) is intentionally out of scope - this mod coexists with the
**Diplomacy** mod rather than duplicating it.

## Compatibility

- Requires **MCM** (Mod Configuration Menu v5); the War Sails DLC is optional.
- Coexists with the **Diplomacy** mod (no `DiplomacyModel` override; the Workshop
  mod `Bannerlord.Diplomacy` registers no military game models, so nothing
  collides - read from its code, not yet tested in game).
- Naval / War Sails target selection and navigation are left to vanilla and
  preserved; the mod only adds patrol orders.
- War Sails 1.3.7 can end the game when a lord at sea goes after pirates in a spot
  for which the game knows no closest port. The mod prevents that one crash (the
  lord leaves those pirates alone) and writes how often to the mod log once per day;
  switch it off under "Diagnostics" in the settings. Other errors are not hidden.
- Add/remove safe, with one exception: while a guard patrol is out, its party
  lives in your save. Before removing the mod, switch guard patrols off (or press
  "Recall all guard patrols") and wait one in-game day. Everything else the mod
  stores in your save is nothing.

## Building

The project references the game assemblies via MSBuild properties. Copy
`src/CoherentWarAI/paths.props.user.template` to
`src/CoherentWarAI/paths.props.user` and set your Bannerlord install path (the
template auto-detects common Steam locations). Then build with MSBuild
(Visual Studio 2022+/2026). The post-build step deploys the module into your
Bannerlord `Modules/` directory.

Engine-free logic lives under `Logic/` and is unit-tested in
`tests/CoherentWarAI.Tests` (`dotnet test`, no game install required).
Before a release, `tests/Check-NoUserPaths.ps1 -Path <module folder>\bin\Win64_Shipping_Client` must exit 0 (no user folder path in the shipped DLL and PDB).

## License

[MIT](LICENSE).
