# Allowlist for PRINZIPIEN checks

Entries that the grep checks of `PRINZIPIEN.md` (principle 1: no `Color="#` / `BlankWhiteSquare_9` panel
backgrounds) would flag, each with its reason. New entries need a reason here.

| File | Match | Reason |
| --- | --- | --- |
| `src/CoherentWarAI/GUI/Prefabs/CoherentWarAI_DefensePanel.xml` (scrim, first child of the root) | `Sprite="BlankWhiteSquare_9" Color="#000000FF" AlphaFactor="0.6"` | Vanilla popup dimmer: the full-screen black scrim behind a modal popup, copied from the in-house `AdvisorPopup.xml` pattern. It is not a window or panel background (the window uses `StdAssets\Popup\canvas` and the `Popup.Frame` brush), and there is no vanilla brush for a plain dimmer. |
| `src/CoherentWarAI/GUI/Prefabs/CoherentWarAI_WarSituation.xml` (scrim, first child of the root) | `Sprite="BlankWhiteSquare_9" Color="#000000FF" AlphaFactor="0.6"` | Vanilla popup dimmer: the full-screen black scrim behind the modal war situation window, copied from the in-house `AdvisorPopup.xml` pattern (same as the defense panel entry). It is not a window or panel background (the window uses `StdAssets\Popup\canvas` and the `Popup.Frame` brush), and there is no vanilla brush for a plain dimmer. |
