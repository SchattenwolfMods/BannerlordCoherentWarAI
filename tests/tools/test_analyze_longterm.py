"""Unit tests of tools/Analyze-LongTerm.py with synthetic logs.

Run from the repo root:  python -m unittest tests/tools/test_analyze_longterm.py
"""
import importlib.util
import json
import os
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
SPEC = importlib.util.spec_from_file_location("analyze_longterm", os.path.join(HERE, "..", "..", "tools", "Analyze-LongTerm.py"))
AL = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(AL)


def L(kind, **kv):
    """A harness-log line carrying one lt1 event."""
    return "12.5 scenario coherentwarai.longterm-on: lt1 " + kind + "".join(f" {k}={v}" for k, v in kv.items())


def town_map():
    return [
        L("map", day=0, fief="T1", type="town", kingdom="b", **{"class": "frontier"}, gate="0.50"),
        L("map", day=0, fief="C2", type="castle", kingdom="b", **{"class": "core"}, gate="0.00"),
    ]


class ParseTests(unittest.TestCase):
    def test_parse_line_with_harness_prefix(self):
        kind, data = AL.parse_kv(L("owner", day="1.50", fief="T1", to="-"))
        self.assertEqual(kind, "owner")
        self.assertEqual(data["fief"], "T1")
        self.assertEqual(AL.num(data, "day"), 1.5)
        self.assertIsNone(AL.num(data, "to"))

    def test_other_lines_ignored(self):
        self.assertIsNone(AL.parse_kv("3.0 Alive: day 4"))
        run = AL.Run("x", ["noise", L("total", day=21, owner_changes=0), "more noise"])
        self.assertEqual(run.count("total"), 1)
        self.assertEqual(run.span, 21.0)


class FlipTests(unittest.TestCase):
    def test_flips_and_recapture(self):
        lines = town_map() + [
            L("owner", day=5, fief="T1", **{"from": "b", "to": "a"}, detail="BySiege", class0="frontier", class_loser="frontier", owner_dist=50, owner_act="army"),
            L("owner", day=5.5, fief="T1", **{"from": "a", "to": "a"}, detail="ByKingDecision", class0="frontier", class_loser="frontier", owner_dist=0, owner_act="inside"),
            L("owner", day=6, fief="T1", **{"from": "clan_x", "to": "a"}, detail="ByLeaveFaction", class0="frontier", class_loser="frontier", owner_dist=0, owner_act="inside"),
            L("owner", day=20, fief="T1", **{"from": "a", "to": "b"}, detail="BySiege", class0="frontier", class_loser="frontier", owner_dist=10, owner_act="inside"),
            L("owner", day=100, fief="T1", **{"from": "b", "to": "a"}, detail="BySiege", class0="frontier", class_loser="core", owner_dist=500, owner_act="army"),
            L("total", day=120),
        ]
        built = AL.Run("x", lines).build()
        self.assertEqual([o["_nth"] for o in built.owner], [1, 2, 3])
        self.assertEqual([o["_recapture"] for o in built.owner], [0, 1, 0])
        self.assertIn("T1", built.flip_history)
        v = built.view()
        self.assertEqual(AL.m_h1_flipped(v), 1 * AL.YEAR / 120)
        self.assertEqual(AL.m_h1_recapture(v), 1 * AL.YEAR / 120)
        self.assertEqual(AL.m_h1_owner(v), 3 * AL.YEAR / 120)
        # losses: core share by day-0 class 0, by class at the time of the loss 1/3 of the b-losses
        self.assertEqual(AL.m_h2_core_share0(v), 0.0)
        self.assertAlmostEqual(AL.m_h2_core_share_now(v), 1 / 3)
        self.assertAlmostEqual(AL.m_h6_far(v), 1 / 3)


class PairTests(unittest.TestCase):
    def army(self, day, aid, state, target):
        return L("army", day=day, kingdom="a", id=aid, parties=3, men=500, state=state, target=target, side="enemy")

    def test_pair_pinning_and_second_strike(self):
        lines = town_map() + [
            L("siege-start", day=9, fief="T1", kingdom="b", besieger="a", men=600, parties=3, def_garrison=300, def_militia=50, def_lords=1, def_lord_men=50),
            L("siege-start", day=9.5, fief="C2", kingdom="b", besieger="a", men=500, parties=2, def_garrison=80, def_militia=20, def_lords=0, def_lord_men=0),
        ]
        for d in (10, 11, 12):
            lines.append(self.army(d, "h1@3", "besieging", "T1"))
            lines.append(self.army(d, "h2@4", "assaulting" if d == 12 else "besieging", "C2"))
        lines += [L("siege-end", day=13, fief="C2", reason="captured", duration=3.5, relieved=0), L("total", day=21)]
        built = AL.Run("x", lines).build()
        self.assertEqual(len(built.pairs), 1)
        pair = built.pairs[0]
        self.assertEqual(pair["days"], 3)
        self.assertEqual(pair["_outcome"], "second")
        v = built.view()
        self.assertEqual(AL.m_h4_pairs(v), 1 * AL.YEAR / 21)
        self.assertEqual(AL.m_h4_second(v), 1.0)

    def test_no_pair_when_second_defenders_stronger(self):
        lines = town_map() + [
            L("siege-start", day=9, fief="T1", kingdom="b", besieger="a", men=600, parties=3, def_garrison=50, def_militia=0, def_lords=0, def_lord_men=0),
            L("siege-start", day=9, fief="C2", kingdom="b", besieger="a", men=500, parties=2, def_garrison=300, def_militia=0, def_lords=0, def_lord_men=0),
            self.army(10, "h1@3", "besieging", "T1"), self.army(10, "h2@4", "besieging", "C2"), L("total", day=21),
        ]
        self.assertEqual(len(AL.Run("x", lines).build().pairs), 0)


class FilterTests(unittest.TestCase):
    def test_battles_against_bandits_are_left_out(self):
        lines = town_map() + [
            L("battle", day=3, att="a", att_men=100, att_lords=1, **{"def": "-"}, def_men=50, fief="T1", gate="0.50", ftype="town", fclass="frontier"),
            L("battle", day=4, att="a", att_men=300, att_lords=2, **{"def": "b"}, def_men=200, fief="T1", gate="0.50", ftype="town", fclass="frontier"),
            L("total", day=21),
        ]
        self.assertEqual(AL.m_h3_gate_mean(AL.Run("x", lines).build().view()), 500.0)

    def test_log_of_the_other_side_is_refused(self):
        run = AL.Run("x", [L("start", variant="off", forts=2)])
        self.assertIsNone(AL.check_variant(run, "off"))
        self.assertIn("variant off", AL.check_variant(run, "on"))

    def test_owner_inside_is_not_counted_as_a_missing_reaction(self):
        def episode(no, act, react):
            out = [L("threat-start", day=no, ep=no, fief="T1", kingdom="b", owner_act=act, lords=5)]
            if react:
                out.append(L("threat-lord", ep=no, fief="T1", hero="h", clan="c", owner=1, owner_clan=1, men=50, react_h=3, entered=1, enter_h=5, phase="before"))
            return out + [L("threat-end", day=no + 1, ep=no, fief="T1", siege=1, siege_h=20, pre_lords=1 if react else 0, pre_men=0, def_siege=100, outcome="lifted")]

        lines = town_map() + episode(1, "inside", False) + episode(3, "wandering", True) + episode(5, "army", False) + [L("total", day=21)]
        v = AL.Run("x", lines).build().view()
        self.assertEqual(AL.m_h6_owner_react(v), 0.5)
        self.assertAlmostEqual(AL.m_h6_owner_inside(v), 1 / 3)

    def test_few_events_carry_no_verdict(self):
        def log(first):
            return AL.Run("x", town_map() + [
                L("battle", day=3, att="a", att_men=first, att_lords=1, **{"def": "b"}, def_men=50, fief="T1", gate="0.50", ftype="town", fclass="frontier"),
                L("total", day=21)])

        result = AL.analyze([log(900), log(901), log(902)], [log(100), log(101), log(102)])
        row = [r for h in result["hypotheses"] for r in h["rows"] if r["id"] == "h3.gate_mean"][0]
        self.assertEqual(row["verdict"], "not distinguishable")
        self.assertIn("**not distinguishable**", AL.render(result))


class LengthTests(unittest.TestCase):
    def test_common_span_cuts_the_longer_log(self):
        def log(last):
            lines = town_map()
            for d in range(5, last + 1, 5):
                lines.append(L("owner", day=d, fief="T1", **{"from": "b", "to": "a"}, detail="x", class0="core", class_loser="core"))
            lines.append(L("total", day=last))
            return lines

        short, long_ = AL.Run("short", log(50)), AL.Run("long", log(100))
        result = AL.analyze([long_], [short])
        self.assertEqual(result["common_span_days"], 50.0)
        self.assertTrue(any("common span" in n for n in result["notes"]))
        row = [r for h in result["hypotheses"] for r in h["rows"] if r["id"] == "h1.owner_changes"][0]
        self.assertEqual(row["on"], row["off"])  # same 10 changes within 50 days
        self.assertIn("CAUTION", AL.render(result))


class VerdictTests(unittest.TestCase):
    def test_seeds_better_worse_same_indistinct(self):
        self.assertEqual(AL.verdict_seeds("lower", [1, 2, 3], [11, 12, 13])[0], "better")
        self.assertEqual(AL.verdict_seeds("higher", [1, 2, 3], [11, 12, 13])[0], "worse")
        self.assertEqual(AL.verdict_seeds("higher", [5, 5, 5], [5, 5, 5])[0], "same")
        # mixed signs
        self.assertEqual(AL.verdict_seeds("lower", [1, 20, 3], [11, 12, 13])[0], "not distinguishable")
        # separated although the spread is large; overlapping ranges although every pair points the same way
        self.assertEqual(AL.verdict_seeds("lower", [10, 1, 10.5], [11, 12, 11.0])[0], "better")
        self.assertEqual(AL.verdict_seeds("lower", [1, 11, 21], [2, 16, 30])[0], "not distinguishable")
        # overlapping ranges, medians within 10 %
        self.assertEqual(AL.verdict_seeds("lower", [8, 10, 12], [9, 10.5, 11])[0], "same")
        self.assertEqual(AL.verdict_seeds("none", [1, 2, 3], [11, 12, 13])[0], "different")
        self.assertEqual(AL.verdict_seeds("lower", [1], [2])[0], "not distinguishable")

    def test_units_interval(self):
        a = [10.0 + (i % 3) * 0.1 for i in range(30)]
        b = [1.0 + (i % 3) * 0.1 for i in range(30)]
        verdict, diff, ci, p = AL.verdict_units("higher", a, b)
        self.assertEqual(verdict, "better")
        self.assertGreater(ci[0], 0)
        self.assertLess(p, 0.05)
        self.assertEqual(AL.verdict_units("higher", b, a)[0], "worse")
        noisy_a = [float(i % 7) for i in range(30)]
        noisy_b = [float((i * 3) % 7) for i in range(30)]
        self.assertEqual(AL.verdict_units("higher", noisy_a, noisy_b)[0], "not distinguishable")
        self.assertEqual(AL.verdict_units("higher", [1.0, 2.0], [1.0, 2.0, 3.0])[0], "not distinguishable")

    def test_units_seeded_and_repeatable(self):
        a = [float(i % 5) for i in range(20)]
        b = [float(i % 4) for i in range(20)]
        self.assertEqual(AL.verdict_units("lower", a, b), AL.verdict_units("lower", a, b))


class CliTests(unittest.TestCase):
    def test_end_to_end_with_json(self):
        with tempfile.TemporaryDirectory() as tmp:
            paths = []
            for name in ("on1", "on2", "off1", "off2"):
                path = os.path.join(tmp, name + ".log")
                lines = [L("start", day=0, variant=name[:-1])] + town_map() + [L("total", day=21)]
                if name.startswith("off"):
                    lines += [L("owner", day=d, fief="T1", **{"from": "b", "to": "a"}, detail="x", class0="core", class_loser="core") for d in (3, 6, 9)]
                with open(path, "w", encoding="utf-8") as handle:
                    handle.write("\n".join(lines) + "\n")
                paths.append(path)
            out = os.path.join(tmp, "out.json")
            rc = AL.main(["--on", paths[0], paths[1], "--off", paths[2], paths[3], "--json", out])
            self.assertEqual(rc, 0)
            with open(out, encoding="utf-8") as handle:
                data = json.load(handle)
            self.assertEqual(data["mode"], "seeds")
            row = [r for h in data["hypotheses"] for r in h["rows"] if r["id"] == "h1.owner_changes"][0]
            self.assertEqual(row["on"], [0.0, 0.0])
            self.assertEqual(AL.main(["--on", "missing.log", "--off", paths[2]]), 2)
            self.assertEqual(AL.main(["--on", paths[0], paths[1], "--off", paths[2]]), 2)

    def test_log_without_start_line_is_refused(self):
        run = AL.Run("x", town_map())
        self.assertIn("no 'lt1 start' line", AL.check_variant(run, "on"))

    def test_other_variant_pairs_must_be_named(self):
        with tempfile.TemporaryDirectory() as tmp:
            paths = []
            for variant in ("noposture", "on"):
                path = os.path.join(tmp, variant + ".log")
                with open(path, "w", encoding="utf-8") as handle:
                    handle.write("\n".join([L("start", day=0, variant=variant)] + town_map() + [L("total", day=21)]) + "\n")
                paths.append(path)
            args = ["--on", paths[0], "--off", paths[1]]
            self.assertEqual(AL.main(args), 2)
            self.assertEqual(AL.main(args + ["--on-variant", "noposture", "--off-variant", "on"]), 0)


class ArmyPassTests(unittest.TestCase):
    @staticmethod
    def passes(day_total=365):
        def p(day, minimum, battle, ka="a", end="sep"):
            return L("army-pass", day=day, ka=ka, kb="b", ida="x@1", idb="y@1", min=minimum, r="100.0", r_kind="land",
                     hours=20, battle=battle, open=1 if end == "open" else 0, end=end)
        # gone, peace and run end without a battle are no passes; a battle counts whatever ended the episode
        return [L("army-pass-on", day=0), p(10, "20.0", 0), p(20, "25.0", 0), p(30, "80.0", 0), p(40, "10.0", 1),
                p(50, "1.0", 0, end="gone"), p(60, "1.0", 0, end="peace"), p(70, "1.0", 0, end="open"),
                p(400, "5.0", 0), L("total", day=day_total)]

    def test_counts_per_year_near_and_share(self):
        v = AL.Run("x", self.passes()).build(365).view()
        self.assertAlmostEqual(AL.c_pass_nobattle(v), 3 * AL.YEAR / 365)
        self.assertAlmostEqual(AL.c_pass_near_nobattle(v), 2 * AL.YEAR / 365)  # min <= R/4 = 25: 20 and 25
        self.assertAlmostEqual(AL.c_pass_battle_share(v), 0.25)  # the pass on day 400 lies beyond the span

    def test_no_passes_give_no_share(self):
        v = AL.Run("x", [L("army-pass-on", day=0), L("total", day=100)]).build().view()
        self.assertIsNone(AL.c_pass_battle_share(v))
        self.assertEqual(AL.c_pass_nobattle(v), 0)

    def test_a_log_without_the_marker_is_not_measured(self):
        v = AL.Run("x", [L("total", day=100)]).build().view()
        self.assertIsNone(AL.c_pass_nobattle(v))
        self.assertIsNone(AL.c_pass_near_nobattle(v))
        self.assertIsNone(AL.c_pass_battle_share(v))

    def test_metrics_are_declared_and_in_the_ablation(self):
        self.assertEqual(AL.direction_of("p7.pass_nobattle"), "lower")
        self.assertEqual(AL.direction_of("p7.pass_near_nobattle"), "lower")
        self.assertEqual(AL.direction_of("p7.pass_battle_share"), "higher")
        for m in ("p7.pass_nobattle", "p7.pass_near_nobattle", "p7.pass_battle_share"):
            self.assertIn(m, AL.ABLATION_METRICS)


class RecoveryTests(unittest.TestCase):
    def rec(self, day, days, strength, full, reason="-"):
        return L("recovery", day=day, hero="h", status="recovered" if full >= 0 else "censored", reason=reason,
                 strength_days=strength, full_days=full, days=days, losses=1)

    def lines(self):
        return [
            L("party-loss", day=10, hero="h"),
            self.rec(40, 30, 10, 30),           # recovered
            self.rec(200, 190, 100, -1, "run-end"),  # followed long enough, not recovered
            self.rec(50, 20, -1, -1, "dead"),   # dead before 84 days: not in the shares
            self.rec(200, 50, 5, -1, "run-end"),     # too young for the shares
            L("total", day=200, final=1),
        ]

    def test_shares_count_only_followed_episodes(self):
        s = AL.recovery_summary([AL.Run("x", self.lines())], 200.0)
        self.assertEqual((s["episodes"], s["strength_cohort"], s["full_cohort"]), (4, 2, 2))
        self.assertEqual(s["full_share"], 0.5)
        self.assertEqual(s["strength_share"], 0.5)
        # one of the two never got there within 84 days: the middle lies beyond what was observed
        self.assertEqual(s["full_median"], ">84")
        self.assertEqual(s["strength_median"], ">84")

    def summary(self, *recs):
        lines = [L("party-loss", day=10, hero="h")] + list(recs) + [L("total", day=200, final=1)]
        return AL.recovery_summary([AL.Run("x", lines)], 200.0)

    def test_median_counts_the_unreached_as_longer(self):
        fast = self.rec(30, 20, 5, 20)
        never = self.rec(200, 190, -1, -1, "run-end")
        s = self.summary(fast, never, never)
        self.assertEqual((s["strength_median"], s["full_median"]), (">84", ">84"))
        s = self.summary(fast, fast, never)
        self.assertEqual((s["strength_median"], s["full_median"]), (5, 20))
        self.assertIn(">84", "".join(AL.render_recovery({"on": self.summary(never)})))

    def test_a_hero_who_died_after_reaching_strength_counts_for_strength_only(self):
        s = self.summary(self.rec(40, 30, 10, -1, "dead"))
        self.assertEqual((s["strength_cohort"], s["strength_share"], s["strength_median"]), (1, 1.0, 10))
        self.assertEqual((s["full_cohort"], s["full_share"], s["full_median"]), (0, None, None))

    def test_a_shorter_span_cuts_later_milestones(self):
        s = AL.recovery_summary([AL.Run("x", self.lines())], 100.0)
        self.assertEqual(s["strength_share"], 0.5)  # the milestone reached on day 110 is outside too
        self.assertEqual(s["episodes"], 3)  # the episode begun on day 150 is outside

    def test_without_final_lines_or_losses_it_is_not_measured(self):
        for lines in (self.lines()[:-1], self.lines()[1:]):
            s = AL.recovery_summary([AL.Run("x", lines)], 200.0)
            self.assertEqual((s["runs_measured"], s["episodes"]), (0, None))


class AblationTests(unittest.TestCase):
    @staticmethod
    def run_of(variant, losses):
        lines = [L("start", day=0, variant=variant)] + town_map() + [L("total", day=84)]
        lines += [L("owner", day=1 + n, fief="C2", **{"from": "b", "to": "a"}, detail="BySiege", class0="core", class_loser="core")
                  for n in range(losses)]
        return AL.Run(variant, lines)

    def rows(self, runs, metric_id):
        result = AL.analyze_ablation(runs)
        metric = [m for m in result["metrics"] if m["id"] == metric_id][0]
        return {r["variant"]: r for r in metric["rows"]}, result

    def test_every_metric_of_the_table_exists(self):
        known = {m[0] for _, metrics in AL.HYPOTHESES for m in metrics}
        self.assertEqual(set(AL.ABLATION_METRICS) - known, set())

    def test_only_is_read_from_off_and_without_from_on(self):
        runs = [self.run_of(v, n) for v, counts in
                {"off": (9, 10, 11), "on": (0, 1, 2), "only-a": (4, 5, 6), "nob": (1, 3, 4)}.items() for n in counts]
        rows, result = self.rows(runs, "h1.owner_changes")
        self.assertEqual(result["runs"], {"off": 3, "only-a": 3, "nob": 3, "on": 3})
        self.assertEqual((rows["only-a"]["base"], rows["only-a"]["separated"]), ("off", -1))
        self.assertAlmostEqual(rows["only-a"]["gap_share"], 5 / 9)
        self.assertEqual((rows["nob"]["base"], rows["nob"]["separated"]), ("on", 0))
        self.assertAlmostEqual(rows["nob"]["gap_share"], 2 / 9)
        text = AL.render_ablation(result)
        self.assertIn("| only-a | 4 / 5 / 6 | off | 56 % | yes, below (better) |", text)

    def test_no_gap_gives_no_share(self):
        self.assertIsNone(AL.gap_share([1.0], [2.0], [2.0]))
        self.assertIsNone(AL.gap_share([None], [1.0], [2.0]))
        self.assertIsNone(AL.separated([1.0, 2.0], [3.0, 4.0]))

    def test_few_runs_are_not_called_an_overlap(self):
        runs = [self.run_of("off", 9), self.run_of("on", 1), self.run_of("only-a", 5)]
        text = AL.render_ablation(AL.analyze_ablation(runs))
        self.assertNotIn("overlap: no gap", text)
        self.assertIn("| only-a | 5 | off | 50 % | fewer than 3 runs |", text)

    def test_cli_refuses_missing_sides_and_mixed_modes(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = os.path.join(tmp, "a.log")
            with open(path, "w", encoding="utf-8") as handle:
                handle.write("\n".join([L("start", day=0, variant="only-a"), L("total", day=21)]) + "\n")
            self.assertEqual(AL.main(["--ablation", path]), 2)
            with open(path, "w", encoding="utf-8") as handle:
                handle.write(L("total", day=21) + "\n")
            self.assertEqual(AL.main(["--ablation", path]), 2)
            for args in (["--ablation", path, "--on", path], ["--on", path], []):
                with self.assertRaises(SystemExit):
                    AL.main(args)


if __name__ == "__main__":
    unittest.main()
