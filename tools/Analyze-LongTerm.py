#!/usr/bin/env python3
"""Analyze the long-term runs of T-0632: does CoherentWarAI make the campaign AI wage war more coherently?

Reads harness.log files (lines with ``lt1 <kind> key=value ...``, format: tests/InGame/README.md) of the
variant ``on`` (mod defaults) and ``off`` (all switches off = vanilla side) and prints one Markdown table
per hypothesis; ``--json FILE`` also writes the numbers.

    python tools/Analyze-LongTerm.py --on on1.log on2.log on3.log --off off1.log off2.log off3.log --json out.json

To compare another pair, e.g. posture off against the mod defaults, name what each side must carry:
``--on-variant noposture --off-variant on``; the tables then still call the two sides on and off.

Many variants at once (the ablation per feature group): ``--ablation`` with the logs of on, off and every other
variant, in any order; the variant is read from the log. Rows: ``ABLATION_METRICS``.

Standard library only. Logs of unequal length (a crash): the common span (shortest log) is compared and
said so. Verdicts per metric (direction table ``DIRECTION``):

* several logs per side (seeds), at least 3: better/worse only when the ranges do not overlap (every run
  of one side above every run of the other; by chance alone that happens in 2 of 20 cases with 3 + 3
  runs); overlapping ranges with medians within 10 % = same; else not distinguishable. Runs are not
  compared seed by seed: a campaign diverges within days, so a shared seed does not make a pair.
* one log per side: the run is cut into samples (kingdom x season of 21 days) and the metric is computed
  per sample; seeded bootstrap interval of the mean difference; interval includes zero = not
  distinguishable. One campaign per side is ONE sample of history, whatever the interval says.
"""
import argparse
import json
import math
import random
import statistics
import sys
from collections import defaultdict

SEASON = 21.0
YEAR = 84.0
TRAVEL_DAY = 108.0  # map units a lord party covers in one day (4.5 per hour, as the recorder)
UNDER_GOLD = 8000

CONFIG = {"gate": 0.20, "seed": 12345, "boot": 2000, "perm": 4000}

# The metric that carries the verdict of its hypothesis, fixed before the runs (ticket T-0632). The other rows
# are context: with ~40 rows and 10 % chance hits each, some would look like a result by accident.
PRIMARY = ("h1.flipped2", "h2.core_losses", "h3.gate_mean", "h4.second_taken_share", "h5.defend_share",
           "h6.owner_react_share", "h7.pre_share")
MIN_EVENTS = 10  # a share or mean over fewer events in any run carries no verdict

# Fiefs handed over without a conquest: no back-and-forth, no loss of a siege.
PEACEFUL = ("ByKingDecision", "ByLeaveFaction", "ByGift", "ByBarter", "ByClanDestruction")

# Which direction counts as "better" for the on side against the off side, one place for all metrics:
# "higher" / "lower" / "none" (context row, not rated).
DIRECTION = {
    "h1.owner_changes": "lower",
    "h1.flipped2": "lower",
    "h1.recapture30": "lower",
    "h2.core_losses": "lower",
    "h2.frontier_losses": "none",
    "h2.core_share_day0": "lower",
    "h2.core_share_now": "lower",
    "h2.relief_median_days": "lower",
    "h2.relieved_share": "higher",
    "h2.lifted_share": "higher",
    "h3.gate_median": "higher",
    "h3.gate_mean": "higher",
    "h3.other_median": "none",
    "h3.other_mean": "none",
    "h3.gate_ratio": "higher",
    "h3.frontier_castle_median": "higher",
    "h3.frontier_castle_mean": "higher",
    "h3.rest_mean": "none",
    "h4.pairs": "higher",
    "h4.pair_days": "higher",
    "h4.second_taken_share": "higher",
    "h4.any_taken_share": "higher",
    "h5.defend_share": "higher",
    "h5.attack_share": "none",
    "h5.rest_share": "none",
    "h6.owner_react_share": "higher",
    "h6.owner_inside_share": "higher",
    "h6.owner_react_median_h": "lower",
    "h6.others_react_share": "none",
    "h6.others_react_median_h": "none",
    "h6.owner_far_loss_share": "lower",
    "h6.owner_loss_dist_median": "lower",
    "h7.pre_share": "higher",
    "h7.pre_men_median": "higher",
    "h7.owner_entered_share": "higher",
    "h7.others_entered_mean": "higher",
    "h7.def_siege_median": "higher",
    "p7.pass_nobattle": "lower",
    "p7.pass_near_nobattle": "lower",
    "p7.pass_battle_share": "higher",
}

def parse_kv(line):
    """('kind', {key: value}) for a line holding ' lt1 ' (or starting with 'lt1 '), else None."""
    idx = line.find(" lt1 ")
    if idx >= 0:
        rest = line[idx + 5:]
    elif line.startswith("lt1 "):
        rest = line[4:]
    else:
        return None
    tokens = rest.strip().split(" ")
    if not tokens or not tokens[0]:
        return None
    data = {}
    for token in tokens[1:]:
        if "=" in token:
            key, value = token.split("=", 1)
            data[key] = value
    return tokens[0], data


def num(data, key, default=None):
    value = data.get(key)
    if value is None or value == "-":
        return default
    try:
        return float(value)
    except ValueError:
        return default


def median(values):
    values = [v for v in values if v is not None]
    return statistics.median(values) if values else None


def mean(values):
    values = [v for v in values if v is not None]
    return sum(values) / len(values) if values else None


def share(count, total):
    return count / total if total else None


def season_of(day):
    return int(day // SEASON)


# ------------------------------------------------------------------------------------------------ one log

class Run:
    """Parsed events of one harness.log."""

    def __init__(self, path, lines=None):
        self.path = path
        self.events = defaultdict(list)
        if lines is None:
            with open(path, encoding="utf-8", errors="replace") as handle:
                lines = handle.read().splitlines()
        for line in lines:
            parsed = parse_kv(line)
            if parsed:
                self.events[parsed[0]].append(parsed[1])
        self.span = 0.0
        for items in self.events.values():
            for item in items:
                day = num(item, "day")
                if day is not None and day > self.span:
                    self.span = day
        self.fiefs = {}
        for item in self.events.get("map", []):
            self.fiefs[item.get("fief")] = item

    def count(self, kind):
        return len(self.events.get(kind, []))

    def build(self, upto=None):
        return Built(self, upto if upto is not None else self.span)


class Built:
    """Derived records of a run, cut at day `upto`."""

    def __init__(self, run, upto):
        self.run = run
        self.upto = upto
        ev = run.events

        def keep(items):
            return [i for i in items if num(i, "day", 0.0) <= upto]

        # changes of kingdom, annotated with the n-th change of the fief and recapture within 30 days.
        # An award inside the kingdom or a clan that changes sides with its fiefs is no conquest: transfers only.
        self.owner = []
        self.transfers = []
        last_by_fief = defaultdict(list)
        for item in sorted(keep(ev.get("owner", [])), key=lambda i: num(i, "day", 0.0)):
            fief = item.get("fief")
            day = num(item, "day", 0.0)
            self.transfers.append(dict(item, _day=day))
            if item.get("from") == item.get("to") or item.get("detail") in PEACEFUL:
                continue
            history = last_by_fief[fief]
            rec = dict(item)
            rec["_day"] = day
            rec["_k"] = item.get("from", "-")
            rec["_nth"] = len(history) + 1
            rec["_recapture"] = 0
            for past_day, past_from, _ in reversed(history):
                if past_from == item.get("to") and day - past_day <= 30.0:
                    rec["_recapture"] = 1
                    break
            history.append((day, item.get("from"), item.get("to")))
            self.owner.append(rec)
        self.flip_history = {f: h for f, h in last_by_fief.items() if len(h) >= 2}

        # sieges: start joined with relief and end by fief
        self.sieges = []
        open_by_fief = {}
        for kind, item in sorted(
                [(k, i) for k in ("siege-start", "siege-relief", "siege-end") for i in keep(ev.get(k, []))],
                key=lambda p: (num(p[1], "day", 0.0), ("siege-start", "siege-relief", "siege-end").index(p[0]))):
            fief = item.get("fief")
            if kind == "siege-start":
                rec = dict(item)
                rec["_day"] = num(item, "day", 0.0)
                rec["_k"] = item.get("kingdom", "-")
                rec["_relief"] = None
                rec["_end"] = None
                rec["_captured"] = False
                rec["_enddays"] = None
                rec["_def_total"] = (num(item, "def_garrison", 0.0) + num(item, "def_militia", 0.0)
                                     + num(item, "def_lord_men", 0.0))
                self.sieges.append(rec)
                open_by_fief[fief] = rec
            elif fief in open_by_fief:
                rec = open_by_fief[fief]
                if kind == "siege-relief":
                    if rec["_relief"] is None:
                        rec["_relief"] = num(item, "after", 0.0)
                else:
                    rec["_end"] = item.get("reason")
                    rec["_captured"] = item.get("reason") == "captured"
                    rec["_enddays"] = num(item, "duration", 0.0)
                    del open_by_fief[fief]

        self.battles = []
        for item in keep(ev.get("battle", [])):
            if item.get("att", "-") == "-" or item.get("def", "-") == "-":
                continue  # against bandits: says nothing about the war
            rec = dict(item)
            rec["_day"] = num(item, "day", 0.0)
            kingdoms = (item.get("att") or "-").split(",")
            rec["_k"] = kingdoms[0]
            rec["_men"] = num(item, "att_men", 0.0) + num(item, "def_men", 0.0)
            self.battles.append(rec)

        self.armies = []
        for item in keep(ev.get("army", [])):
            rec = dict(item)
            rec["_day"] = num(item, "day", 0.0)
            rec["_k"] = item.get("kingdom", "-")
            self.armies.append(rec)

        self.created = []
        for item in keep(ev.get("army-created", [])):
            rec = dict(item)
            rec["_day"] = num(item, "day", 0.0)
            rec["_k"] = item.get("kingdom", "-")
            self.created.append(rec)
        # army-pass: two armies of kingdoms at war came within the vanilla scan radius (episode, written at its end)
        self.passes = [dict(i, _day=num(i, "day", 0.0), _k=i.get("ka", "-")) for i in keep(ev.get("army-pass", []))]
        # Logs from before the pass telemetry have no marker: their pass metrics are "not measured", not 0.
        self.pass_measured = bool(ev.get("army-pass-on"))
        self.depart = [dict(i, _day=num(i, "day", 0.0), _k=i.get("kingdom", "-")) for i in keep(ev.get("army-depart", []))]

        # threat episodes: start joined with its lords and end
        starts = {i.get("ep"): i for i in keep(ev.get("threat-start", []))}
        lords = defaultdict(list)
        for item in ev.get("threat-lord", []):
            lords[item.get("ep")].append(item)
        self.episodes = []
        for item in keep(ev.get("threat-end", [])):
            start = starts.get(item.get("ep"))
            if start is None:
                continue
            rec = dict(item)
            rec["_day"] = num(start, "day", 0.0)
            rec["_k"] = start.get("kingdom", "-")
            rec["_start"] = start
            rec["_lords"] = lords.get(item.get("ep"), [])
            self.episodes.append(rec)

        def monthly(kind):
            return [dict(i, _day=num(i, "day", 0.0) - 1e-6, _k=i.get("kingdom", "-")) for i in keep(ev.get(kind, []))]

        self.month = monthly("month")
        self.lords_m = monthly("lords")
        self.troops_m = monthly("troops")
        self.drill_m = monthly("drill")
        self.pairs = self._pairs()

    # Owner of a fief at a day: day-0 map kingdom, then the owner changes.
    def _owner_at(self, fief, day):
        owner = (self.run.fiefs.get(fief) or {}).get("kingdom")
        for rec in self.transfers:
            if rec.get("fief") == fief and rec["_day"] <= day:
                owner = rec.get("to")
        return owner

    def _siege_at(self, fief, day):
        for rec in self.sieges:
            end = rec["_day"] + rec["_enddays"] if rec["_enddays"] is not None else self.upto + 1
            if rec.get("fief") == fief and rec["_day"] <= day <= end + 1.0:
                return rec
        return None

    def _pairs(self):
        """H4 pinning plus second strike: one army besieges a town while another army of the same kingdom
        besieges or assaults another fief of the same enemy whose defenders are weaker."""
        by_day = defaultdict(list)
        for rec in self.armies:
            if rec.get("state") in ("besieging", "assaulting") and rec.get("target") not in (None, "-"):
                by_day[(int(rec["_day"]), rec["_k"])].append(rec)
        found = {}
        for (day, kingdom), armies in by_day.items():
            for a in armies:
                if a.get("state") != "besieging":
                    continue
                fa = a.get("target")
                if (self.run.fiefs.get(fa) or {}).get("type") != "town":
                    continue
                for b in armies:
                    fb = b.get("target")
                    if b is a or fb == fa or b.get("id") == a.get("id"):
                        continue
                    enemy = self._owner_at(fa, day)
                    if enemy is None or self._owner_at(fb, day) != enemy:
                        continue
                    sa, sb = self._siege_at(fa, day), self._siege_at(fb, day)
                    if sa is None or sb is None or not sb["_def_total"] < sa["_def_total"]:
                        continue
                    key = (a.get("id"), b.get("id"), fa, fb)
                    pair = found.get(key)
                    if pair is None:
                        found[key] = {"_day": float(day), "_k": kingdom, "days": 1, "first": sa, "second": sb}
                    else:
                        pair["days"] += 1
        pairs = []
        for pair in found.values():
            first, second = pair["first"]["_captured"], pair["second"]["_captured"]
            pair["_outcome"] = "both" if first and second else "second" if second else "first" if first else "none"
            pairs.append(pair)
        return pairs

    def view(self, kingdom=None, season=None):
        return View(self, kingdom, season)


class View:
    """A slice of a Built run: one kingdom and/or one season (None = all)."""

    def __init__(self, built, kingdom, season):
        self.built = built
        self.kingdom = kingdom
        self.season = season
        if season is None:
            self.days = max(built.upto, 1.0)
        else:
            self.days = SEASON

        def pick(items):
            out = []
            for item in items:
                if kingdom is not None and item["_k"] != kingdom:
                    continue
                if season is not None and season_of(item["_day"]) != season:
                    continue
                out.append(item)
            return out

        for name in ("owner", "sieges", "battles", "armies", "created", "depart", "passes", "episodes", "month", "lords_m",
                     "troops_m", "drill_m", "pairs"):
            setattr(self, name, pick(getattr(built, name)))
        self.fiefs = built.run.fiefs
        self.pass_measured = built.pass_measured

    def per_year(self, count):
        return count * YEAR / self.days


# ---------------------------------------------------------------------------------------------- metrics

def involved_events(v):
    """(men, gate, ftype, fclass) of battles; an assault on a besieged fief is one of them."""
    out = []
    for b in v.battles:
        out.append((b["_men"], num(b, "gate", 0.0), b.get("ftype"), b.get("fclass")))
    return out


def _owner_react(ep):
    """Hours from the episode start until the owner headed for the fief, None if he did not."""
    for lord in ep["_lords"]:
        if lord.get("owner") == "1":
            return num(lord, "react_h")
    return None


def _owner_available(ep):
    """The owner could come: free, with a party, and not inside from the start (that is m_h6_owner_inside)."""
    return ep["_start"].get("owner_act") not in ("prisoner", "noparty", "dead", "none", "-", "inside")


def m_h6_owner_inside(v):
    eps = sieged_episodes(v)
    return share(sum(1 for e in eps if e["_start"].get("owner_act") == "inside"), len(eps))


def sieged_episodes(v):
    return [e for e in v.episodes if e.get("siege") == "1"]


def m_h1_owner(v):
    return v.per_year(len(v.owner))


def m_h1_flipped(v):
    return v.per_year(sum(1 for o in v.owner if o["_nth"] == 2))


def m_h1_recapture(v):
    return v.per_year(sum(o["_recapture"] for o in v.owner))


def _losses(v):
    return [o for o in v.owner if o.get("from") not in (None, "-") and o.get("from") != o.get("to")]


def m_h2_core_losses(v):
    return v.per_year(sum(1 for o in _losses(v) if o.get("class0") == "core"))


def m_h2_frontier_losses(v):
    return v.per_year(sum(1 for o in _losses(v) if o.get("class0") == "frontier"))


def m_h2_core_share0(v):
    losses = _losses(v)
    return share(sum(1 for o in losses if o.get("class0") == "core"), len(losses))


def m_h2_core_share_now(v):
    losses = _losses(v)
    return share(sum(1 for o in losses if o.get("class_loser") == "core"), len(losses))


def m_h2_relief_median(v):
    return median([s["_relief"] for s in v.sieges if s["_relief"] is not None])


def m_h2_relieved(v):
    return share(sum(1 for s in v.sieges if s["_relief"] is not None), len(v.sieges))


def m_h2_lifted(v):
    ended = [s for s in v.sieges if s["_end"] is not None]
    return share(sum(1 for s in ended if s["_end"] == "lifted"), len(ended))


def _h3(v, pick, fn):
    men = [m for m, gate, ftype, fclass in involved_events(v) if pick(gate, ftype, fclass)]
    return fn(men) if men else None


def m_h3_gate_median(v):
    return _h3(v, lambda g, t, c: g >= CONFIG["gate"], median)


def m_h3_gate_mean(v):
    return _h3(v, lambda g, t, c: g >= CONFIG["gate"], mean)


def m_h3_other_median(v):
    return _h3(v, lambda g, t, c: g < CONFIG["gate"], median)


def m_h3_other_mean(v):
    return _h3(v, lambda g, t, c: g < CONFIG["gate"], mean)


def m_h3_ratio(v):
    gate, other = m_h3_gate_mean(v), m_h3_other_mean(v)
    return gate / other if gate is not None and other else None


def _is_frontier_castle(g, t, c):
    return t == "castle" and c == "frontier"


def m_h3_fc_median(v):
    return _h3(v, _is_frontier_castle, median)


def m_h3_fc_mean(v):
    return _h3(v, _is_frontier_castle, mean)


def m_h3_rest_mean(v):
    return _h3(v, lambda g, t, c: not _is_frontier_castle(g, t, c), mean)


def m_h4_pairs(v):
    return v.per_year(len(v.pairs))


def m_h4_pair_days(v):
    return v.per_year(sum(p["days"] for p in v.pairs))


def m_h4_second(v):
    return share(sum(1 for p in v.pairs if p["_outcome"] in ("second", "both")), len(v.pairs))


def m_h4_any(v):
    return share(sum(1 for p in v.pairs if p["_outcome"] != "none"), len(v.pairs))


def _h5(v, states):
    total = len(v.armies)
    return share(sum(1 for a in v.armies if a.get("state") in states), total)


def m_h5_defend(v):
    return _h5(v, ("defending", "relieving"))


def m_h5_attack(v):
    return _h5(v, ("besieging", "assaulting", "raiding"))


def m_h5_rest(v):
    return _h5(v, ("gathering", "patrolling", "travelling", "other"))


def m_h6_owner_react(v):
    eps = [e for e in sieged_episodes(v) if _owner_available(e)]
    return share(sum(1 for e in eps if _owner_react(e) is not None), len(eps))


def m_h6_owner_react_h(v):
    return median([_owner_react(e) for e in sieged_episodes(v)])


def _other_lords(v):
    reacted, total, hours = 0, 0, []
    for e in sieged_episodes(v):
        total += int(num(e["_start"], "lords", 0.0))
        for lord in e["_lords"]:
            if lord.get("owner") != "1":
                reacted += 1
                hours.append(num(lord, "react_h"))
    return reacted, total, hours


def m_h6_others_react(v):
    reacted, total, _ = _other_lords(v)
    return share(reacted, total)


def m_h6_others_react_h(v):
    return median(_other_lords(v)[2])


def m_h6_far(v):
    losses = [o for o in _losses(v) if num(o, "owner_dist") is not None and num(o, "owner_dist") >= 0]
    return share(sum(1 for o in losses if num(o, "owner_dist") > TRAVEL_DAY), len(losses))


def m_h6_loss_dist(v):
    return median([num(o, "owner_dist") for o in _losses(v) if num(o, "owner_dist", -1.0) >= 0])


def m_h7_pre_share(v):
    eps = sieged_episodes(v)
    return share(sum(1 for e in eps if num(e, "pre_lords", 0.0) >= 1), len(eps))


def m_h7_pre_men(v):
    return median([num(e, "pre_men", 0.0) for e in sieged_episodes(v)])


def m_h7_owner_entered(v):
    eps = [e for e in sieged_episodes(v) if _owner_available(e)]
    hit = sum(1 for e in eps if any(l.get("owner") == "1" and l.get("entered") == "1" and l.get("phase") == "before"
                                    for l in e["_lords"]))
    return share(hit, len(eps))


def m_h7_others_entered(v):
    eps = sieged_episodes(v)
    if not eps:
        return None
    n = sum(1 for e in eps for l in e["_lords"]
            if l.get("owner") != "1" and l.get("entered") == "1" and l.get("phase") == "before")
    return n / len(eps)


def m_h7_def_siege(v):
    return median([num(e, "def_siege", 0.0) for e in sieged_episodes(v)])


# context: sieges, monthly data (a month line is one sample of the unit table)

def c_sieges_started(v):
    return v.per_year(len(v.sieges))


def c_sieges_won(v):
    return v.per_year(sum(1 for s in v.sieges if s["_captured"]))


def c_garrison(v):
    return mean([num(m, "garrison_sum") for m in v.month])


def c_garrison_trend(v):
    months = sorted(v.month, key=lambda m: m["_day"])
    if v.kingdom is None:
        by_day = defaultdict(float)
        for m in months:
            by_day[m["_day"]] += num(m, "garrison_sum", 0.0)
        days = sorted(by_day)
        return by_day[days[-1]] - by_day[days[0]] if len(days) >= 2 else None
    return num(months[-1], "garrison_sum") - num(months[0], "garrison_sum") if len(months) >= 2 else None


def c_gold(v):
    return mean([num(m, "gold_median") for m in v.month])


def c_under(v):
    return mean([num(m, "clans_under_8000") for m in v.month])


def c_drill_share(v):
    wage = sum(num(d, "wage", 0.0) for d in v.drill_m)
    return sum(num(d, "surcharge", 0.0) for d in v.drill_m) / wage if wage > 0 else None


def _lord_share(key):
    def fn(v):
        total = sum(num(m, "n", 0.0) for m in v.lords_m)
        return sum(num(m, key, 0.0) for m in v.lords_m) / total if total > 0 else None
    return fn


def _troop_share(key):
    def fn(v):
        total = sum(num(m, "field_own", 0.0) + num(m, "field_enemy", 0.0) + num(m, "field_other", 0.0) for m in v.troops_m)
        return sum(num(m, key, 0.0) for m in v.troops_m) / total if total > 0 else None
    return fn


def c_garrison_men(v):
    return mean([num(m, "garrison") for m in v.troops_m])


def c_militia_men(v):
    return mean([num(m, "militia") for m in v.troops_m])


def c_called(v):
    counts = []
    for c in v.created:
        called = c.get("called", "-")
        counts.append(0 if called in ("-", "") else len(called.split(",")))
    return mean(counts)


def _called_dist(index):
    def fn(v):
        values = []
        for c in v.created:
            called = c.get("called", "-")
            if called in ("-", ""):
                continue
            for entry in called.split(","):
                parts = entry.split(":")
                if len(parts) == 3 and float(parts[index]) >= 0:
                    values.append(float(parts[index]))
        return median(values)
    return fn


def c_gather_days(v):
    return median([num(d, "gather_days") for d in v.depart])


def c_depart_men(v):
    return median([num(d, "men") for d in v.depart])


def c_depart_parties(v):
    return median([num(d, "parties") for d in v.depart])


def c_created(v):
    return v.per_year(len(v.created))


def _fought(p):
    return num(p, "battle", 0.0) >= 1


def _pass_nobattle(v):
    """Episodes that ended because the armies drew apart again without a battle (not gone, peace or run end)."""
    return [p for p in v.passes if not _fought(p) and p.get("end") == "sep"]


def _pass_decided(v):
    """Episodes that ended in a battle or in a pass without one."""
    return [p for p in v.passes if _fought(p) or p.get("end") == "sep"]


def _pass_near(p):
    """The leaders came within a quarter of the scan radius."""
    r = num(p, "r")
    m = num(p, "min")
    return r is not None and m is not None and m <= r / 4.0


def c_pass_nobattle(v):
    if not v.pass_measured:
        return None
    return v.per_year(len(_pass_nobattle(v)))


def c_pass_near_nobattle(v):
    if not v.pass_measured:
        return None
    return v.per_year(sum(1 for p in _pass_nobattle(v) if _pass_near(p)))


def c_pass_battle_share(v):
    decided = _pass_decided(v)
    if not v.pass_measured or not decided:
        return None
    return sum(1 for p in decided if _fought(p)) / len(decided)


HYPOTHESES = [
    ("H1 back-and-forth", [
        ("h1.owner_changes", "changes of kingdom per year", m_h1_owner),
        ("h1.flipped2", "fiefs flipped 2+ times (per year)", m_h1_flipped),
        ("h1.recapture30", "recaptures within 30 days (per year)", m_h1_recapture),
    ]),
    ("H2 core defended", [
        ("h2.core_losses", "losses of core fiefs per year (day-0 class)", m_h2_core_losses),
        ("h2.frontier_losses", "losses of frontier fiefs per year (day-0 class)", m_h2_frontier_losses),
        ("h2.core_share_day0", "share core among losses (day-0 class)", m_h2_core_share0),
        ("h2.core_share_now", "share core among losses (class at the time of loss)", m_h2_core_share_now),
        ("h2.relief_median_days", "median days until relief (sieges against us)", m_h2_relief_median),
        ("h2.relieved_share", "share of own sieges relieved", m_h2_relieved),
        ("h2.lifted_share", "share of own sieges lifted", m_h2_lifted),
    ]),
    ("H3 bigger battles at chokepoints", [
        ("h3.gate_median", "median involved men, gateway fiefs", m_h3_gate_median),
        ("h3.gate_mean", "mean involved men, gateway fiefs", m_h3_gate_mean),
        ("h3.other_median", "median involved men, elsewhere", m_h3_other_median),
        ("h3.other_mean", "mean involved men, elsewhere", m_h3_other_mean),
        ("h3.gate_ratio", "gateway mean / elsewhere mean", m_h3_ratio),
        ("h3.frontier_castle_median", "median involved men, frontier castles", m_h3_fc_median),
        ("h3.frontier_castle_mean", "mean involved men, frontier castles", m_h3_fc_mean),
        ("h3.rest_mean", "mean involved men, the rest", m_h3_rest_mean),
    ]),
    ("H4 pinning plus second strike", [
        ("h4.pairs", "concurrent pairs per year", m_h4_pairs),
        ("h4.pair_days", "pair-days per year", m_h4_pair_days),
        ("h4.second_taken_share", "share of pairs with the second fief taken", m_h4_second),
        ("h4.any_taken_share", "share of pairs with any fief taken", m_h4_any),
    ]),
    ("H5 posture (share of army-days)", [
        ("h5.defend_share", "defending / relieving", m_h5_defend),
        ("h5.attack_share", "attacking (besieging, assaulting, raiding)", m_h5_attack),
        ("h5.rest_share", "rest (gathering, patrolling, travelling, other)", m_h5_rest),
    ]),
    ("H6 owner attachment", [
        ("h6.owner_react_share", "share of sieges where the owner headed for the fief", m_h6_owner_react),
        ("h6.owner_inside_share", "share of sieges where the owner was inside from the start", m_h6_owner_inside),
        ("h6.owner_react_median_h", "median hours until the owner reacts", m_h6_owner_react_h),
        ("h6.others_react_share", "share of the other lords reacting", m_h6_others_react),
        ("h6.others_react_median_h", "median hours until other lords react", m_h6_others_react_h),
        ("h6.owner_far_loss_share", "share of losses with the owner more than 1 travel day away", m_h6_far),
        ("h6.owner_loss_dist_median", "median owner distance at a loss (units)", m_h6_loss_dist),
    ]),
    ("H7 pre-siege reinforcement", [
        ("h7.pre_share", "share of sieged episodes with a lord entering before the siege", m_h7_pre_share),
        ("h7.pre_men_median", "median men added before the siege", m_h7_pre_men),
        ("h7.owner_entered_share", "share where the owner entered before the siege", m_h7_owner_entered),
        ("h7.others_entered_mean", "other lords entering before the siege, per episode", m_h7_others_entered),
        ("h7.def_siege_median", "median defenders at siege start", m_h7_def_siege),
    ]),
    ("Context", [
        ("c.sieges_started", "sieges started per year", c_sieges_started),
        ("c.sieges_won", "sieges won (captured) per year", c_sieges_won),
        ("c.garrison_total", "garrison men, kingdom sum (monthly mean)", c_garrison),
        ("c.garrison_trend", "garrison men, last minus first month", c_garrison_trend),
        ("c.gold_median", "median clan gold (monthly mean)", c_gold),
        ("c.clans_under_8000", f"clans under {UNDER_GOLD} gold (monthly mean)", c_under),
        ("c.drill_share", "drill surcharge / garrison wage", c_drill_share),
    ]),
    ("P4 lord whereabouts (share of lord party leaders)", [
        ("p4.clan_lt05", "nearest own-clan fief < 0.5 travel days", _lord_share("clan_lt05")),
        ("p4.clan_05_1", "own-clan fief 0.5-1", _lord_share("clan_05_1")),
        ("p4.clan_1_2", "own-clan fief 1-2", _lord_share("clan_1_2")),
        ("p4.clan_2_4", "own-clan fief 2-4", _lord_share("clan_2_4")),
        ("p4.clan_gt4", "own-clan fief > 4", _lord_share("clan_gt4")),
        ("p4.clan_nofief", "clan without a fief", _lord_share("clan_nofief")),
        ("p4.kin_gt4", "kingdom fortification > 4 travel days", _lord_share("kin_gt4")),
        ("p4.wandering", "wandering", _lord_share("wandering")),
        ("p4.prisoners", "prisoners (per lord party leader)", _lord_share("prisoners")),
        ("p4.noparty", "heroes without a party (per lord party leader)", _lord_share("noparty")),
    ]),
    ("P5 troop distribution", [
        ("p5.field_own", "field men near own territory (share of field men)", _troop_share("field_own")),
        ("p5.field_enemy", "field men deep in enemy territory (share)", _troop_share("field_enemy")),
        ("p5.garrison", "garrison men (mean per kingdom and month)", c_garrison_men),
        ("p5.militia", "militia (mean per kingdom and month)", c_militia_men),
    ]),
    ("P6 army gathering", [
        ("p6.created", "armies created per year", c_created),
        ("p6.called", "called lords per army (mean)", c_called),
        ("p6.called_dist_leader", "median distance of a called lord to the leader (units)", _called_dist(1)),
        ("p6.called_dist_target", "median distance of a called lord to the target (units)", _called_dist(2)),
        ("p6.gather_days", "median gathering days", c_gather_days),
        ("p6.depart_men", "median men at departure", c_depart_men),
        ("p6.depart_parties", "median parties at departure", c_depart_parties),
    ]),
    ("P7 army passes (hostile armies within the vanilla scan radius)", [
        ("p7.pass_nobattle", "passes without a battle per year", c_pass_nobattle),
        ("p7.pass_near_nobattle", "passes without a battle, closest approach <= R/4, per year", c_pass_near_nobattle),
        ("p7.pass_battle_share", "share of passes with a battle", c_pass_battle_share),
    ]),
]


# ------------------------------------------------------------------------------------------------ verdicts

def direction_of(metric_id):
    return DIRECTION.get(metric_id, "none")


def _orient(direction, sign):
    """Word for a consistent difference with the given sign (on - off)."""
    if direction == "none":
        return "different"
    good = (sign > 0) == (direction == "higher")
    return "better" if good else "worse"


# Events behind a primary metric that is a share or a mean (counts per year need no minimum).
EVENTS = {
    "h3.gate_mean": lambda v: sum(1 for _, gate, _, _ in involved_events(v) if gate >= CONFIG["gate"]),
    "h4.second_taken_share": lambda v: len(v.pairs),
    "h5.defend_share": lambda v: len(v.armies),
    "h6.owner_react_share": lambda v: sum(1 for e in sieged_episodes(v) if _owner_available(e)),
    "h7.pre_share": lambda v: len(sieged_episodes(v)),
    "p7.pass_battle_share": lambda v: len(_pass_decided(v)),
}


def check_variant(run, side):
    """Error text when the log belongs to the other side, or says nothing about its side, else None
    (swapped lists would invert every verdict)."""
    starts = run.events.get("start", [])
    if not starts:
        return f"{run.path}: no 'lt1 start' line, the variant is unknown"
    for item in starts:
        if item.get("variant") != side:
            return f"{run.path}: variant {item.get('variant')}, expected {side}"
    return None


def verdict_seeds(direction, ons, offs):
    """Returns (verdict, mean difference, spread, note)."""
    pairs = [(a, b) for a, b in zip(ons, offs) if a is not None and b is not None]
    if len(pairs) < 2:
        return "not distinguishable", None, None, "fewer than 2 complete seed pairs"
    diffs = [a - b for a, b in pairs]
    md = sum(diffs) / len(diffs)
    spread = statistics.stdev(diffs)
    if all(d == 0 for d in diffs):
        return "same", md, spread, ""
    on = [a for a, _ in pairs]
    off = [b for _, b in pairs]
    if len(pairs) >= 3 and (min(on) > max(off) or max(on) < min(off)):
        return _orient(direction, md), md, spread, ""
    mon, moff = statistics.median(on), statistics.median(off)
    if abs(mon - moff) <= 0.10 * max(abs(mon), abs(moff)):
        return "same", md, spread, ""
    return "not distinguishable", md, spread, ""


def verdict_units(direction, a, b):
    """Seeded bootstrap interval of mean(a) - mean(b) over samples. Returns (verdict, diff, (lo, hi), p)."""
    a = [x for x in a if x is not None]
    b = [x for x in b if x is not None]
    if len(a) < 3 or len(b) < 3:
        return "not distinguishable", None, None, None
    rng = random.Random(CONFIG["seed"])
    diff = sum(a) / len(a) - sum(b) / len(b)
    boots = []
    for _ in range(CONFIG["boot"]):
        ra = [a[rng.randrange(len(a))] for _ in a]
        rb = [b[rng.randrange(len(b))] for _ in b]
        boots.append(sum(ra) / len(ra) - sum(rb) / len(rb))
    boots.sort()
    lo, hi = boots[int(0.025 * len(boots))], boots[min(len(boots) - 1, int(0.975 * len(boots)))]
    pool = a + b
    extreme = 0
    for _ in range(CONFIG["perm"]):
        rng.shuffle(pool)
        pa, pb = pool[:len(a)], pool[len(a):]
        if abs(sum(pa) / len(pa) - sum(pb) / len(pb)) >= abs(diff) - 1e-12:
            extreme += 1
    p = (extreme + 1) / (CONFIG["perm"] + 1)
    if diff == 0 and lo == 0 and hi == 0:
        return "same", diff, (lo, hi), p
    if lo <= 0 <= hi:
        return "not distinguishable", diff, (lo, hi), p
    return _orient(direction, diff), diff, (lo, hi), p


def fmt(value):
    if value is None:
        return "-"
    if abs(value) >= 100:
        return f"{value:.0f}"
    if abs(value) >= 10:
        return f"{value:.1f}"
    return f"{value:.3f}".rstrip("0").rstrip(".") if value != int(value) else f"{int(value)}"


def spread_text(values):
    values = [v for v in values if v is not None]
    if not values:
        return "-"
    if len(values) == 1:
        return fmt(values[0])
    return f"{fmt(min(values))} / {fmt(statistics.median(values))} / {fmt(max(values))}"


# -------------------------------------------------------------------------------------------------- driver

# ------------------------------------------------------------------------------------- recovery after a lost battle

RECOVERY_DAYS = 84.0


def recovery_episodes(run, upto):
    """Episodes begun up to day `upto`, cut there. None = not measured: no 'party-loss' lines (older recorder), or
    no final total, so the still open episodes were never written and only the recovered ones would count."""
    if not run.events.get("party-loss") or not any(t.get("final") == "1" for t in run.events.get("total", [])):
        return None
    out = []
    for item in run.events.get("recovery", []):
        day, days = num(item, "day", 0.0), num(item, "days", 0.0)
        start = day - days
        if start > upto:
            continue
        rec = {"start": start, "dead": item.get("reason") == "dead" and day <= upto}
        for key in ("strength_days", "full_days"):
            value = num(item, key, -1.0)
            rec[key] = value if value >= 0 and start + value <= upto else None
        rec["days"] = min(days, upto - start)
        out.append(rec)
    return out


def recovery_summary(runs, upto):
    """The runs of one variant, pooled. One cohort per milestone: the episodes that could be followed for
    RECOVERY_DAYS. Share and median are taken over that cohort; a milestone not reached within RECOVERY_DAYS
    counts as longer, and a median that falls there is the text '>84'."""
    measured = [e for e in (recovery_episodes(r, upto) for r in runs) if e is not None]
    episodes = [e for run in measured for e in run]
    out = {"runs_measured": len(measured), "episodes": len(episodes) if measured else None}
    for name, key in (("strength", "strength_days"), ("full", "full_days")):
        # A hero who died young without the milestone says nothing about it; one who reached it first does.
        cohort = [e for e in episodes if e["start"] <= upto - RECOVERY_DAYS
                  and not (e["dead"] and e[key] is None and e["days"] < RECOVERY_DAYS)]
        days = [e[key] if e[key] is not None and e[key] <= RECOVERY_DAYS else math.inf for e in cohort]
        middle = median(days)
        out[name + "_cohort"] = len(cohort)
        out[name + "_share"] = share(sum(1 for d in days if d <= RECOVERY_DAYS), len(days))
        out[name + "_median"] = f">{RECOVERY_DAYS:.0f}" if middle == math.inf else middle
    return out


def render_recovery(summaries):
    def cell(value):
        return value if isinstance(value, str) else fmt(value)

    out = ["", "## Recovery after a lost battle (lord parties)", "",
           "Shares and medians: only the counted episodes (begun at least 84 days before the end; heroes who died "
           "before both 84 days and the milestone left out). '>84' = the median episode did not get there within 84 days.",
           "",
           "| variant | runs measured | episodes | counted for 80 % strength | 80 % strength within 84 days | "
           "median days to 80 % strength | counted for recovery | recovered within 84 days | median days to recovery |",
           "|---|---|---|---|---|---|---|---|---|"]
    for name, s in summaries.items():
        out.append(f"| {name} | {s['runs_measured']} | {cell(s['episodes'])} | {s['strength_cohort']} | "
                   f"{cell(s['strength_share'])} | {cell(s['strength_median'])} | {s['full_cohort']} | "
                   f"{cell(s['full_share'])} | {cell(s['full_median'])} |")
    return out


def analyze(on_runs, off_runs, gate=0.20, seed=12345):
    CONFIG["gate"] = gate
    CONFIG["seed"] = seed
    spans = [r.span for r in on_runs + off_runs]
    common = min(spans) if spans else 0.0
    notes = []
    if spans and max(spans) - common > 1.0:
        notes.append("Logs differ in length (days: " + ", ".join(f"{r.path}={r.span:.1f}" for r in on_runs + off_runs)
                     + f"); comparing the common span of {common:.1f} days.")
    on_built = [r.build(common) for r in on_runs]
    off_built = [r.build(common) for r in off_runs]
    seeds_mode = len(on_runs) >= 2 and len(off_runs) >= 2
    caution = None
    if not seeds_mode:
        caution = ("CAUTION: one campaign per side is ONE sample of history. The intervals below only describe "
                   "kingdom/season samples inside that campaign; they say nothing about other seeds.")
    seasons = list(range(0, season_of(max(common - 1e-6, 0.0)) + 1))
    kingdoms = sorted({m["_k"] for b in on_built + off_built for m in b.month} | {a["_k"] for b in on_built + off_built for a in b.armies})

    result = {"on": [r.path for r in on_runs], "off": [r.path for r in off_runs], "common_span_days": common,
              "mode": "seeds" if seeds_mode else "units", "gate_threshold": gate, "notes": notes, "caution": caution,
              "hypotheses": []}
    for title, metrics in HYPOTHESES:
        rows = []
        for metric_id, label, fn in metrics:
            direction = direction_of(metric_id)
            ons = [fn(b.view()) for b in on_built]
            offs = [fn(b.view()) for b in off_built]
            row = {"id": metric_id, "label": label, "direction": direction, "on": ons, "off": offs}
            if seeds_mode:
                verdict, md, spread, note = verdict_seeds(direction, ons, offs)
                row.update(verdict=verdict, diff=md, spread=spread, note=note, primary=metric_id in PRIMARY)
                if metric_id in EVENTS:
                    row["events"] = [EVENTS[metric_id](b.view()) for b in on_built + off_built]
                    if min(row["events"]) < MIN_EVENTS:
                        row.update(verdict="not distinguishable", note=f"fewer than {MIN_EVENTS} events in a run")
            else:
                def units(builts):
                    out = []
                    for b in builts:
                        for k in kingdoms:
                            for s in seasons:
                                out.append(fn(b.view(k, s)))
                    return out

                u_on, u_off = units(on_built), units(off_built)
                verdict, diff, ci, p = verdict_units(direction, u_on, u_off)
                row.update(verdict=verdict, diff=diff, ci=ci, p=p, samples_on=len([x for x in u_on if x is not None]),
                           samples_off=len([x for x in u_off if x is not None]))
            rows.append(row)
        result["hypotheses"].append({"title": title, "rows": rows})
    result["flips"] = {"on": flip_lists(on_built), "off": flip_lists(off_built)}
    result["recovery"] = {"on": recovery_summary(on_runs, common), "off": recovery_summary(off_runs, common)}
    return result


def flip_lists(builts):
    out = []
    for b in builts:
        fiefs = {}
        for fief, history in sorted(b.flip_history.items(), key=lambda kv: -len(kv[1])):
            fiefs[fief] = [f"d{h[0]:.0f} {h[1]}>{h[2]}" for h in history]
        out.append(fiefs)
    return out


def render(result):
    out = []
    out.append("# Long-term comparison: on (mod) vs off (vanilla side)")
    out.append("")
    out.append(f"- on: {', '.join(result['on'])}")
    out.append(f"- off: {', '.join(result['off'])}")
    out.append(f"- common span: {result['common_span_days']:.1f} days; mode: "
               + ("per-seed comparison (min / median / max per side)" if result["mode"] == "seeds"
                  else "one log per side, kingdom x season samples with bootstrap interval"))
    out.append(f"- gateway threshold: {result['gate_threshold']}")
    for note in result["notes"]:
        out.append(f"- {note}")
    if result["mode"] == "seeds":
        out.append("- **bold** = primary metric, carries the verdict of its hypothesis. With 3 + 3 runs about 1 in 10 "
                   "rows separates by chance, so expect 0 to 1 false hits among the primaries and several in the context rows.")
    if result["caution"]:
        out.append("")
        out.append("> " + result["caution"])
    for hyp in result["hypotheses"]:
        out.append("")
        out.append(f"## {hyp['title']}")
        out.append("")
        if result["mode"] == "seeds":
            out.append("| metric | better when | on (min/med/max) | off (min/med/max) | mean diff | spread | verdict |")
            out.append("|---|---|---|---|---|---|---|")
            for r in hyp["rows"]:
                note = r["note"]
                if "events" in r:
                    note = (note + ", " if note else "") + "events per run " + "/".join(str(n) for n in r["events"])
                verdict = f"**{r['verdict']}**" if r["primary"] else f"context: {r['verdict']}"
                out.append(f"| {r['label']} | {r['direction']} | {spread_text(r['on'])} | {spread_text(r['off'])} | "
                           f"{fmt(r['diff'])} | {fmt(r['spread'])} | {verdict}{' (' + note + ')' if note else ''} |")
        else:
            out.append("| metric | better when | on | off | diff | 95% interval | samples on/off | verdict |")
            out.append("|---|---|---|---|---|---|---|---|")
            for r in hyp["rows"]:
                ci = r.get("ci")
                out.append(f"| {r['label']} | {r['direction']} | {spread_text(r['on'])} | {spread_text(r['off'])} | "
                           f"{fmt(r['diff'])} | {('[' + fmt(ci[0]) + ', ' + fmt(ci[1]) + ']') if ci else '-'} | "
                           f"{r['samples_on']}/{r['samples_off']} | {r['verdict']} |")
    out += render_recovery(result["recovery"])
    for side in ("on", "off"):
        out.append("")
        out.append(f"## Flip history ({side}): fiefs with 2+ owner changes")
        for index, fiefs in enumerate(result["flips"][side]):
            out.append("")
            out.append(f"log {index + 1}: {len(fiefs)} fiefs")
            for fief, history in list(fiefs.items())[:40]:
                out.append(f"- {fief}: " + ", ".join(history))
    return "\n".join(out) + "\n"


# The rows of the ablation table, fixed before the runs (ticket T-0632): the first two carry the answer.
ABLATION_METRICS = ("h5.defend_share", "h6.others_react_share", "h6.owner_react_share", "p6.created", "h2.relieved_share",
                    "h2.core_losses", "h1.owner_changes", "h3.gate_mean", "p5.field_own",
                    "p7.pass_nobattle", "p7.pass_near_nobattle", "p7.pass_battle_share")


def variant_of(run):
    """Variant named by the 'lt1 start' lines; None when there is none or they disagree."""
    names = {item.get("variant") for item in run.events.get("start", [])}
    return names.pop() if len(names) == 1 else None


def separated(a, b):
    """-1 / 1 when every value of a lies below / above every value of b, else 0. None with fewer than 3 values on a side."""
    a = [x for x in a if x is not None]
    b = [x for x in b if x is not None]
    if len(a) < 3 or len(b) < 3:
        return None
    return -1 if max(a) < min(b) else 1 if min(a) > max(b) else 0


def gap_share(values, start, end):
    """How far the median of values has moved from the median of start to that of end (1 = all the way); None without a gap."""
    sides = [[x for x in side if x is not None] for side in (values, start, end)]
    if not all(sides):
        return None
    mid, first, last = (statistics.median(side) for side in sides)
    return (mid - first) / (last - first) if last != first else None


def analyze_ablation(runs, gate=0.20):
    """One row per variant and metric. A variant 'only-*' is read from off (what does this group alone do?), every
    other one from on (what comes back when this group is missing?)."""
    CONFIG["gate"] = gate
    common = min(r.span for r in runs)
    groups = defaultdict(list)
    for run in runs:
        groups[variant_of(run)].append(run.build(common))
    labels = {m[0]: (m[1], m[2]) for _, metrics in HYPOTHESES for m in metrics}
    order = ["off"] + sorted(v for v in groups if v.startswith("only-")) \
        + sorted(v for v in groups if v not in ("on", "off") and not v.startswith("only-")) + ["on"]
    result = {"common_span_days": common, "gate_threshold": gate, "runs": {v: len(groups[v]) for v in order}, "metrics": []}
    result["recovery"] = {v: recovery_summary([b.run for b in groups[v]], common) for v in order}
    for metric_id in ABLATION_METRICS:
        label, fn = labels[metric_id]
        values = {v: [fn(b.view()) for b in groups[v]] for v in order}
        rows = []
        for v in order:
            base, goal = ("off", "on") if v.startswith("only-") else ("on", "off")
            row = {"variant": v, "values": values[v]}
            if metric_id in EVENTS:
                row["events"] = [EVENTS[metric_id](b.view()) for b in groups[v]]
            if v not in ("on", "off"):
                row.update(base=base, gap_share=gap_share(values[v], values[base], values[goal]),
                           separated=separated(values[v], values[base]))
            rows.append(row)
        result["metrics"].append({"id": metric_id, "label": label, "on_off_separated": separated(values["on"], values["off"]),
                                  "rows": rows})
    return result


def render_ablation(result):
    out = ["# Long-term ablation: which feature group moves the result", "",
           f"- common span: {result['common_span_days']:.1f} days; runs per variant: "
           + ", ".join(f"{v} {n}" for v, n in result["runs"].items()),
           "- 'only-*' is compared with off (what does the group alone do), every other variant with on (what comes back "
           "when the group is missing). Share of the gap: 100 % = the variant has moved all the way to the other side.",
           "- 'yes' = no overlap between the runs of the variant and its base; with 3 + 3 runs that happens by chance in "
           "about 1 of 10 rows. This report has many rows, so a single 'yes' is a hint, not a proof. Better and worse follow "
           "the DIRECTION table and are seen from the variant."]
    for metric in result["metrics"]:
        gap = metric["on_off_separated"]
        note = " (on or off has fewer than 3 runs: shares are a rough guide)" if gap is None \
            else " (on and off overlap: no gap to explain)" if gap == 0 else ""
        out += ["", f"## {metric['label']} [{metric['id']}]{note}", "",
                "| variant | min / med / max | compared with | share of the gap | clear of the base |", "|---|---|---|---|---|"]
        for r in metric["rows"]:
            text = spread_text(r["values"])
            if "events" in r and r["events"] and min(r["events"]) < MIN_EVENTS:
                text += f" (fewer than {MIN_EVENTS} events in a run)"
            if "base" in r:
                part = "-" if r["gap_share"] is None or gap == 0 else f"{100 * r['gap_share']:.0f} %"
                clear = "fewer than 3 runs" if r["separated"] is None else "no" if r["separated"] == 0 \
                    else f"yes, {'above' if r['separated'] > 0 else 'below'} ({_orient(direction_of(metric['id']), r['separated'])})"
                out.append(f"| {r['variant']} | {text} | {r['base']} | {part} | {clear} |")
            else:
                out.append(f"| **{r['variant']}** | {text} | | | |")
    out += render_recovery(result["recovery"])
    return "\n".join(out) + "\n"


def main_ablation(args):
    try:
        runs = [Run(p) for p in args.ablation]
    except OSError as exc:
        print(f"cannot read log: {exc}", file=sys.stderr)
        return 2
    unknown = [r.path for r in runs if variant_of(r) is None]
    if unknown:
        print("no single variant in: " + "; ".join(unknown), file=sys.stderr)
        return 2
    missing = {"on", "off"} - {variant_of(r) for r in runs}
    if missing:
        print("the ablation needs logs of " + " and ".join(sorted(missing)), file=sys.stderr)
        return 2
    result = analyze_ablation(runs, args.gate)
    sys.stdout.write(render_ablation(result))
    write_json(args.json, result)
    return 0


def write_json(path, result):
    if path:
        with open(path, "w", encoding="utf-8") as handle:
            json.dump(result, handle, indent=1, default=lambda o: None)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("--on", nargs="+", help="harness.log files of the on variant")
    parser.add_argument("--off", nargs="+", help="harness.log files of the off variant")
    parser.add_argument("--ablation", nargs="+", help="harness.log files of any variants, on and off included; replaces --on/--off")
    parser.add_argument("--on-variant", default="on", help="variant the --on logs must carry, e.g. noposture")
    parser.add_argument("--off-variant", default="off", help="variant the --off logs must carry, e.g. on")
    parser.add_argument("--json", help="write the numbers to this file")
    parser.add_argument("--gate", type=float, default=0.20, help="gateway score threshold (default 0.20)")
    parser.add_argument("--seed", type=int, default=12345, help="seed of the bootstrap/permutation tests")
    args = parser.parse_args(argv)
    if args.ablation:
        if args.on or args.off:
            parser.error("--ablation replaces --on and --off")
        return main_ablation(args)
    if not args.on or not args.off:
        parser.error("give --on and --off, or --ablation")
    try:
        on_runs = [Run(p) for p in args.on]
        off_runs = [Run(p) for p in args.off]
    except OSError as exc:
        print(f"cannot read log: {exc}", file=sys.stderr)
        return 2
    if len(on_runs) != len(off_runs):
        print(f"{len(on_runs)} on logs but {len(off_runs)} off logs: give the same number per side", file=sys.stderr)
        return 2
    wrong = [w for w in [check_variant(r, args.on_variant) for r in on_runs]
             + [check_variant(r, args.off_variant) for r in off_runs] if w]
    if wrong:
        print("wrong side: " + "; ".join(wrong), file=sys.stderr)
        return 2
    result = analyze(on_runs, off_runs, args.gate, args.seed)
    sys.stdout.write(render(result))
    write_json(args.json, result)
    return 0


if __name__ == "__main__":
    sys.exit(main())
