# Changelog

All notable changes to this project are documented in this file. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added

- Army encounter log (T-0632, log only): when two armies of realms at war come within vanilla's
  search radius for a fight (land encounter distance x 45), the detailed log names both (realm,
  men, army type, role, what each is doing, distance) and says when neither is a defender army,
  because vanilla then lets neither look for a fight. When they part, the log says whether they
  fought or passed without battle (closest distance, hours), and the daily summary counts
  encounters, passes and battles. Armies inside a fortification or at sea start no encounter,
  since vanilla's land search does not reach them; an army that vanishes or a peace ends an
  encounter without counting it as a pass. Nothing in the game changes.

### Changed

- "Lords defend by default" (`EnableDefensivePosture`) is now off by default (T-0632). In
  test campaigns realms defended more without the fixed roles: army time spent defending
  0.3 % -> 6.7 %, other lords reacting to a siege 34 % -> 62 % (medians of three 84-day
  runs). Switch it back on under Mod Options -> Coherent War AI -> "1. Defence first".
  The MCM value was renamed to `EnableFixedRoles`, so saved settings files also take the
  new default once; the first campaign start then logs "Lords defend by default: on -> off
  (T-0632 default change)". All other saved values stay, and saves are not touched.
- War situation window: with the fixed roles off, "Lords who may attack" counts every lord
  instead of none. The decision log likewise counts every lord as "may attack" and names only
  the marshals as a role.
- Bandit hunt: with the fixed roles off, every lord without another job counts as free for it,
  not only the defenders.
- Decision log (T-0625): the detailed log is the default again until the public release (MCM
  "Detailed decision log"; the compact log is the off position). It now opens with a session
  header (mod version, git commit, game version, every setting as `[Settings] name=value`, later
  changes logged), writes a decision once when it is new or changed and only counts repeats, has
  one posture line per realm and day (with the marshals) plus lines only for role changes, a
  daily summary with one `[Day]` line per switched-on feature (`0 today` when idle), `[UI]` lines
  for opening, closing and clicks in the defense panel, the war situation window and the recall
  button, and is capped at 10 MB per file (older half kept as `CoherentWarAI.part1.log`).
  `tools/Check-CommandLog.ps1` and `tools/Compare-Ac25a.ps1` read the new and the old format.
  The `[Effect]` block is replaced by the summary lines.
- Decision log: new compact form with outcomes, changes, weekly summaries and errors, used when
  the new MCM switch "Detailed decision log" (`DetailedDecisionLog`) is off.
- Border drill: the daily XP per man now scales with the gateway value and with the threat
  of the fief (siege counts fully) instead of being a flat 2. Defaults: up to 10 XP, wage
  surcharge 3 % per XP (at most +30 %). A quiet plain border gets 2 XP, a quiet gateway 6,
  a fully threatened plain border 6, both 10.
- Border drill: AI clans only drill their garrisons while they own at least 10000 gold
  (vanilla stops paying AI garrisons below 8000 gold, and unpaid garrisons desert). The
  player clan still needs any gold above 0.
- Border drill: under a garrison wage limit the drill is reduced to fit instead of being
  dropped, and uses at most half of the room left under the limit, so recruitment goes on.
- Defense panel: the drill row also shows the wage surcharge in percent, for example
  "+6 XP/day, 41 gold/day (+18 % wage)".
- The two MCM values were renamed and reset to the new defaults: "Border drill XP"
  (`BorderDrillXp`) is now "Border drill max XP" (`BorderDrillMaxXp`, 0 to 20, default 10),
  and "Wage surcharge per drill XP" (`BorderDrillWageSharePerXp`) is now "Border drill wage
  per XP" (`BorderDrillWagePerXp`, default 0.03). Own tuning of these two values must be
  entered again.

### Added

- `BorderDrillBehavior`: measures the threat of all fortifications once per day and at
  session launch for the drill. Nothing is saved.
- "Prevent the War Sails pirate crash" (`EnableNavalCrashGuard`, on by default): War Sails
  1.3.7 ends the game when a lord at sea goes after pirates in a spot for which the game
  knows no closest port. The mod catches exactly that error and writes one `[Guard]` line
  per day with the count. Does nothing without War Sails.

### Fixed

- Build paths: the DLL, the PDB and the stack traces in the log no longer hold the folder the mod was
  built in (and with it a Windows user name); `PathMap` maps it to `CoherentWarAI`, checked by
  `tests/Check-NoUserPaths.ps1` (T-0654).
- Decision log: a fief granted to another clan of the same realm is no longer reported as
  "changed hands"; the line now says it stays with the realm and names both clans.
