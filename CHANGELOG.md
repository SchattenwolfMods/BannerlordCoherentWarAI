# Changelog

All notable changes to this project are documented in this file. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Changed

- Decision log: compact by default. It now holds outcomes, changes, weekly summaries and
  errors. The line-by-line log is still available with the new MCM switch "Detailed decision
  log" (`DetailedDecisionLog`, off by default, also for existing settings files).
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

- Decision log: a fief granted to another clan of the same realm is no longer reported as
  "changed hands"; the line now says it stays with the realm and names both clans.
