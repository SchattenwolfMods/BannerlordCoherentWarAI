# UI principles for our Bannerlord mods

Rubric for every in-game UI in AutoTraderSpeed, CoherentWarAI, SmithingSuite and CompanionManagementSuite, and for
the `design-reviewer` agent. Every principle has a checkable criterion; a review decides PASS or FAIL on it. What
is not written here is not a review criterion.

Source of truth: `Modding/docs/design/PRINZIPIEN.md` (workspace, not versioned). Each mod repo carries a committed
copy at `docs/design/PRINZIPIEN.md`; edit the source, then copy. Game baseline: Bannerlord v1.5.7 + War Sails,
UIExtenderEx 3.0.x, MCM v5.

## The bar

The maintainer's standard is the in-game UI of good Workshop mods. The local reference (never commit it, it is third-party
material) is six promotional images of "Companion Autonomy" in `Modding/_ref/ui-vorbild-companion-autonomy/`.
They are marketing renders, so the backgrounds and title art are not the bar. The panels inside them are. What
they show, as qualities and not as a layout to copy:

- **Dark, warm frame in the game's own look**: dark brown panel, thin gold border, gold serif title.
- **Quiet hierarchy**: title, a small gold section header per group, then label/value rows. Values are right-aligned
  and set apart from the labels.
- **Rows read like a table**: each list row has the same columns, an optional portrait or icon, aligned numbers,
  and compact `-10 - value + +10` steppers.
- **State at a glance**: target vs. current as two bars with a colour legend; fill bars that show `20 / 30`.
- **Settings in context**: per-companion choices sit in the Clan screen next to the vanilla value they belong to.
  Global numbers stay in the mod settings menu.
- **Presets**: a small bar with `< name >`, Load, Save as new, Delete.
- **Readable reports**: one line per actor and event, with the gold amount and the reason.

Vanilla building blocks live in `E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\*\GUI`
(`Prefabs\`, `Brushes\`). The names below were checked there for v1.5.7. A brush in the brush files is not yet
proven on screen; the first screenshot proves it.

## 1. Vanilla look, no own art

The UI looks as if TaleWorlds built it: same frames, fonts, colours, sprites.

- Do: use vanilla brushes, sprites and fonts. Use `Galahad` for titles and headers and `FiraSansExtraCondensed` for
  body text. Building blocks:

  | Need | Vanilla name (file) |
  |---|---|
  | Mid-size window | sprite `StdAssets\Popup\canvas` + `canvas_gradient`, border brush `Popup.Frame` (`Native\GUI\Brushes\Popup.xml`); good example: SmithingSuite `src/UI/Prefabs/AdvisorPopup.xml` |
  | Full-screen panel | `Standard.TopPanel` + `Standard.DialogCloseButtons` (as `SandBox\GUI\Prefabs\Clan\ClanScreen.xml`) |
  | Title | `Popup.Title.Text` or `Clan.NameTitle.Text` |
  | Section header | `Clan.Subtitle.Text`, `InventoryHeaderFontBrush` |
  | Body / label / value | `Popup.Description.Text`, `Clan.Stat.Name.Text`, `Clan.Stat.Value.Text` |
  | Gold amount | `InventoryGoldFontBrush` or `Inventory.Tuple.Extension.PriceValue` + sprite `General\Icons\Coin@2x` |
  | Weight / capacity | `InventoryWeightFont` + sprite `Inventory\WeightIcon`; over capacity `Inventory.Encumbered.Font` |
  | Item icon | `ImageIdentifierWidget` as in `SandBox\GUI\Prefabs\Inventory\InventoryItemTuple.xml` |
  | Scroll list | `Standard.ScrollablePanel` |
  | Slider | `SPClan.Slider.*` (in Clan context) or `Standard.Slider` |
  | Fill bar | `FillBarWidget` with sprites `Clan\progress_bar*` (as `ClanScreen.xml`) |
  | Checkbox | `SPOptions.Checkbox.Full.Button` / `.Empty.Button` |
  | Tabs | `Header.Tab.Left` / `.Center` / `.Right` |
  | Buttons | `Popup.Done.Button`, `Popup.Cancel.Button`, `ButtonBrush1`; corner close `Popup.CloseButton` |
  | Tooltip | `HintWidget` + `HintViewModel` (as `Inventory\InventoryItemTuple.xml`) |

- Don't: plain colour boxes (`BlankWhiteSquare_9` with `Color="#..."`) as window or panel backgrounds, `Brush.GlobalColor`
  or `Brush.FontSize` overrides to restyle a vanilla brush, own fonts, own textures.
  Reference (fixed in CompanionManagementSuite `4c5d82e`): `CompanionManagementSuite/GUI/Prefabs/CompanionSuiteRoster.xml`
  uses only native popup frame, canvas and button assets.
- Checkable: prefab XML of the mod has no `Color="#`, `Brush.GlobalColor` or `Brush.FontSize` outside the status
  colours of principle 6 (grep, allowlist with a reason in the repo). On the screenshot, frame, title font and
  buttons are indistinguishable in style from a vanilla screen.

## 2. One clear window structure

Every window has the same skeleton, so a player who knows one window knows them all.

- Do, top to bottom:
  1. Title (what is this), optional one-line context below (for whom, where, when: "Last trade: Ortysia, day 412").
  2. Content in sections, each with a section header; a summary row above details.
  3. Footer with exactly one primary button (`Done`/`Close`), secondary buttons left of it.
- Do: the window closes with Esc, with the corner close button and with the footer button. It restricts input
  while open (`InputRestrictions`, focus layer), and afterwards the map has focus again.
- Do: open the window from where the player already is: the relevant game menu, the vanilla screen it extends, or
  an MCM-configurable hotkey. Panels that extend a vanilla screen go in through UIExtenderEx prefab extensions
  (insert, never replace a vanilla prefab).
- Don't: more than one primary action, windows without a title, a full-screen window for content that fits in a
  popup, layouts that hide vanilla controls.
- Checkable: screenshot shows title, at least one section header and the footer button. The UI scenario checks
  open by the player entry point and close by Esc and the button (layer gone, map focus back).

## 3. Numbers and tables read at a glance

- Do: label left, value right-aligned, units always shown (`1,250` + coin, `412 / 600` weight, `%`). Use the game's
  number formatting. Tables have column headers, the same columns in every row, numbers right-aligned. Long lists
  scroll inside the window; the window does not grow off screen.
- Do: an empty state is a sentence, not a blank area ("No trade yet. Use 'Automatically trade wares' in a town.").
- Don't: raw floats (`0.3333`), internal ids or enum names, text cut off at the edge, more than three text sizes
  in one window.
- Checkable: on the screenshots every number has a unit or icon and no text is cut or overlapping; an
  empty-state screenshot exists and shows the sentence.

## 4. Controls behave like vanilla controls

- Do: a slider shows its current value and unit next to it and its range in the hint. A fill bar shows
  `current / target` as text, and target vs. current uses two bars with a legend. Steppers use `-10 - + +10`.
  Presets use one bar: `< name >`, Load, Save as new, Delete.
- Do: irreversible actions (spending, dismissing, smelting) ask through a vanilla inquiry before they run.
  Reversible ones act at once.
- Don't: controls without a visible value, sliders for on/off, own control shapes.
- Checkable: on the screenshot every slider and bar has a visible value text. The UI scenario or a unit test
  proves the confirm step for each irreversible action.

## 5. Every non-obvious element explains itself

- Do: a `HintWidget` on every control, every computed number and every status icon. The hint says what it is,
  how it is computed or what changing it does, in one to three short lines.
- Don't: hints that repeat the label, hints longer than five lines, information that exists only in a hint
  (the visible screen must make sense without hovering).
- Checkable: the prefab has a `HintWidget` (or `Hint` binding) for every slider, checkbox, button without a text
  label and computed value; the widget-tree check in the UI scenario counts them.

## 6. Status colours are fixed and never the only signal

- Do: only these colours, taken from vanilla brushes:

  | Meaning | Colour | Vanilla source |
  |---|---|---|
  | Positive (profit, gain) | `#61BF55` | `RundownTooltip.ExpectedChange.Text`, state PositiveChange |
  | Negative (loss, shortfall) | `#F44242` | Clan stat value, state Negative (`SandBox\GUI\Brushes\Clan.xml`) |
  | Neutral value | `#F4E1C4` | `RundownTooltip.ExpectedChange.Text`, state DefaultChange |
  | Gold amount | `#FFD987` | `InventoryGoldFontBrush` |
  | Over limit / warning | brush `Inventory.Encumbered.Font` | `Inventory.xml` |

  Prefer switching a vanilla brush state over setting a colour. Where a colour must be set, use exactly these values.
- Do: every colour carries a second signal: sign (`+120`, `-45`), word ("loss"), or icon.
- Don't: red/green as the only difference, new colours, vanilla states that are known to be inverted
  (`Inventory.Tuple.Slider.ChangeFill`).
- Checkable: grep finds no colour outside this table. On the screenshot, positive and negative values also differ
  by sign or word.

## 7. English and German, both complete

- Do: every visible string is a `TextObject` with a key, `{=<Mod>_<Area>_<Key>}English text`, with the German text
  in the mod's `ModuleData/Languages/DE/*.xml`. The repo's localisation key test covers the new keys
  (AutoTraderSpeed: `LocalizationKeysTests`). Layouts leave about 30 % extra room for German.
- Don't: text in images, strings concatenated from fragments in code, English-only hints.
- Checkable: the key test is green, and a German-language screenshot shows no cut or overflowing text (one run per
  window when it is first built and when its layout changes).

## 8. MCM for global switches, panels for what you look at and per-entity choices

- MCM: global toggles, thresholds and defaults that apply to the whole campaign. No custom settings screens for those.
- Own panel or extension of a vanilla screen: anything per entity (per companion, party, settlement, ship), and
  anything the player looks at (reports, state, history, plans).
- Chat lines (`InformationManager`): short event notices only, at most one summary line per action, each pointing
  to the window that has the details. Inquiry popups: confirmations and decisions only.
- Don't: reports spread over many chat lines, per-entity settings as long MCM lists, a new window for one number
  that belongs into an existing vanilla screen.
- Checkable: the spec of each UI slice names which of the three surfaces each element uses and why; the review
  compares the screenshot with that table.

## 9. Coexist with vanilla and other mods

- Do: prefab, movie and brush names start with the mod prefix (e.g. `AutoTraderSpeed.TradeReport`). Extend vanilla
  screens by insert patches and ViewModel mixins. Load sprite categories that a custom layer needs explicitly
  and unload them on close.
- Don't: replace vanilla prefabs or ViewModels, extend screens known to be patched by popular mods without a check
  (Diplomacy footprint: `prio3-war-ai/UI-VERIFIED.md`, "Recheck v1.5.7").
- Checkable: grep for `PrefabExtensionReplacePatch` and vanilla movie names in `LoadMovie` finds nothing; the rig
  suite with Diplomacy loaded (where the mod has one) stays green.

## 10. Proven on screen, not in the code

A window is done only when someone has seen it in the running game.

- Do: each window has one rig UI scenario that opens it through the player entry point, checks the widget tree and
  takes screenshots of the filled and the empty state (concept: `Modding/docs/design/RIG-SCREENSHOTS.md`). The
  screenshots are looked at against this rubric (`design-reviewer`) before the maintainer's acceptance. Until the rig can
  take screenshots, the maintainer provides one screenshot per state, and the spec says so.
- Don't: report a window as working because it compiles or because a widget exists in the tree; commit
  screenshots of third-party mods.
- Checkable: the rig job (or the maintainer's screenshot) for the reviewed commit exists, with filled and empty state per
  window, and the `design-reviewer` report references it.
