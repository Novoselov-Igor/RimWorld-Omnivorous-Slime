"""Summarize local Omnivorous Slime diagnostics without sending data anywhere."""
import collections
import math
import pathlib
import sys


def analyze(paths):
    totals = collections.defaultdict(collections.Counter)
    warnings = []
    stacks = set()
    for path in paths:
        hearts = {}
        hosts = set()
        with path.open(encoding="utf-8-sig", errors="replace") as stream:
            for number, line in enumerate(stream, start=1):
                row = dict(t.split("=", 1) for t in line.split() if "=" in t)
                if "event" not in row:
                    continue
                tag = f"{path.name}#{number} tick={row.get('t')} pawn={row.get('pawn')}"
                key = (line.split()[0], row.get("pawn", "?"))
                kind = row["event"]
                stats = totals[key]
                stats[kind] += 1
                if (kind in {"error", "recovery_blocked", "missing_batch", "held_for_return"}
                        or (kind == "unload" and row.get("returned") == "False")
                        or (kind == "gene_release" and row.get("ok") == "False")):
                    warnings.append(f"{tag} {line.strip()}")
                if kind == "store" and row.get("originalStack") != row.get("runtimeStack"):
                    stacks.add((row.get("item", "").split("#")[0], row.get("originalStack", "?"),
                                row.get("runtimeStack", "?")))
                if kind in {"heart_store", "heart_release"}:
                    try:
                        hatch = float(row["hatch"])
                        heart = (key, row["item"])
                        if not 0 <= hatch <= 1 or int(row["count"]) < 1:
                            warnings.append(f"{tag} invalid heart state")
                        elif kind == "heart_store":
                            hearts[heart] = hatch
                        elif not math.isclose(hearts.pop(heart, hatch), hatch, abs_tol=.00001):
                            warnings.append(f"{tag} incubation changed inside digester")
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} incomplete heart event")
                if "precious" in row:
                    try:
                        a, b, social, negotiation = (float(row[k]) for k in
                            ("precious", "universal", "social", "negotiation"))
                        first = min(500, a)
                        strength = (first + .75 * min(500 - first, b)) / 500
                        if (not all(math.isfinite(x) and x >= 0 for x in (a, b, social, negotiation))
                                or abs(social - .15 * strength) > .000001
                                or abs(negotiation - .10 * strength) > .000001):
                            warnings.append(f"{tag} incorrect precious material bonus")
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} incomplete precious material state")
                if "charge" in row:
                    try:
                        if not 0 <= float(row["charge"]) <= 75:
                            warnings.append(f"{tag} device outside charge limits")
                    except ValueError:
                        warnings.append(f"{tag} invalid device charge")
                if kind == "adaptation_decay":
                    try:
                        before = int(row["before"])
                        after = 3 if before >= 6 else 1 if before >= 3 else 0
                        if int(row["after"]) != after:
                            warnings.append(f"{tag} invalid adaptation decay")
                    except (ValueError, KeyError):
                        warnings.append(f"{tag} incomplete adaptation decay")
                if kind == "remains":
                    try:
                        size, tissue, remaining, value = (float(row[k]) for k in ("size", "tissue", "remaining", "bm"))
                        rate = {"Rotting": .075, "Dry": .01}[row["state"]]
                        expected = min(60 * size, tissue) * remaining * rate
                        if (not all(math.isfinite(x) and x >= 0 for x in (size, tissue, remaining, value))
                                or remaining > 1 or not math.isclose(value, expected, abs_tol=.00001, rel_tol=.000001)):
                            warnings.append(f"{tag} incorrect remains yield")
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} incomplete remains event")
                if kind == "release" and row.get("reason") in {"princess_body", "princess_host"}:
                    if row.get("live") != ("True" if row["reason"] == "princess_host" else "False"):
                        warnings.append(f"{tag} inconsistent princess release")
                if kind in {"symbiont_free", "symbiont_absorbed"}:
                    host = (key, row.get("t"), row.get("host"))
                    if host in hosts or not row.get("host"):
                        warnings.append(f"{tag} duplicate or missing symbiont host")
                    hosts.add(host)
                    if kind == "symbiont_free" and (row.get("inside") != "True" or row.get("spawned") != "False"):
                        warnings.append(f"{tag} symbiont outside digester")
                if kind in {"struggle", "escape", "struggle_bite"}:
                    try:
                        ticks = int(row.get("ticks", 0))
                        hp, hit = float(row.get("hp", 0)), float(row.get("hit", 0))
                        if (not 0 <= ticks <= 180 or (row.get("forced") == "True" and ticks != 180)
                                or not math.isfinite(hp) or not 0 <= hit <= max(0, hp - 1) + .0002):
                            warnings.append(f"{tag} invalid symbiont struggle")
                    except ValueError:
                        warnings.append(f"{tag} malformed symbiont struggle")
                if kind == "nanogel":
                    try:
                        before, after = float(row["before"]), float(row["after"])
                        if (not math.isfinite(before) or not math.isfinite(after)
                                or row["gene"] not in {"True", "False"}
                                or (row["gene"] == "False" and before != after)):
                            warnings.append(f"{tag} invalid nanogel change")
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} incomplete nanogel event")
                if kind == "sheltered" and "until" in row:
                    try:
                        if int(row["until"]) - int(row["t"]) > 12500:
                            warnings.append(f"{tag} shelter exceeds five hours")
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} invalid shelter deadline")
                # Up to 0.2.9 the item ejection snapshot also used "spit".
                if kind == "spit" and "queue" not in row:
                    try:
                        cost, paid = float(row["cost"]), float(row["paid"])
                        if (not math.isfinite(cost) or cost < 0 or int(row["until"]) < int(row["t"])
                                or not math.isclose(cost, paid, abs_tol=.00001)):
                            warnings.append(f"{tag} invalid spit cost or cooldown")
                        else:
                            stats["spit_spent"] += paid
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} incomplete spit event")
                if kind in {"wick_start", "wick_end", "neutronium_end"}:
                    try:
                        left = int(row["until"]) - int(row["t"])
                        if (kind == "wick_start") != (left > 0):
                            warnings.append(f"{tag} inconsistent fuse deadline")
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} missing fuse deadline")
                if kind == "caravan_discard":
                    try:
                        units = int(row["count"])
                        if units < 1 or int(row["t"]) >= int(row["until"]):
                            warnings.append(f"{tag} invalid or overdue caravan discard")
                        else:
                            stats["discarded_units"] += units
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} incomplete caravan discard")
                if kind == "caravan_meal":
                    try:
                        units = int(row["count"])
                        nutrition = float(row["nutrition"])
                        if units < 1 or not math.isfinite(nutrition) or nutrition < 0:
                            warnings.append(f"{tag} invalid caravan portion")
                        else:
                            stats["caravan_units"] += units
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} missing caravan portion")
                if kind == "shelter_clock":
                    try:
                        if int(row["left"]) != max(0, int(row["until"]) - int(row["t"])):
                            warnings.append(f"{tag} incorrect shelter clock")
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} incomplete shelter clock")
                if kind == "attach" and (row.get("free") == "True" or row.get("mud") == "True"
                                         or row.get("source") == "None"):
                    if row.get("materials") != "0" or row.get("free") != "True" or row.get("kgPerHP") != "0":
                        warnings.append(f"{tag} free building has material yield")
                    else:
                        stats["free_buildings"] += 1
                if kind == "hemogen":
                    try:
                        meat, nutrition, blood, remaining, base, before, after, cap = values = tuple(
                            float(row[k]) for k in ("meat", "nutrition", "blood", "remaining", "base", "before", "after", "max"))
                        ceiling = meat * nutrition * .0375 * blood * remaining * (1 if row["live"] == "True" else .5)
                        if (not all(map(math.isfinite, values)) or min(values) < 0 or max(blood, remaining) > 1
                                or row["live"] not in {"True", "False"} or base > ceiling + .00001
                                or (row["result"] != "ok" and base != 0)
                                or (base == 0 and before != after) or not before <= after <= cap + .00001):
                            warnings.append(f"{tag} invalid hemogen payout")
                        else:
                            stats["hemogen_points"] += 100 * (after - before)
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} incomplete hemogen event")
                if kind == "body_split":
                    try:
                        fraction, total, offer, before, after, accepted, slime = (float(row[k]) for k in
                            ("fraction", "total", "offered", "before", "after", "accepted", "slime"))
                        if (not all(map(math.isfinite, (fraction, total, offer, before, after, accepted, slime)))
                                or not 0 <= fraction <= 1 or min(slime, before, after) < 0
                                or not 0 <= accepted <= offer <= total * 100 + .001
                                or not math.isclose(after - before, accepted, abs_tol=.0001, rel_tol=1e-6)
                                or not math.isclose(total, slime + accepted / 100, abs_tol=.00005, rel_tol=1e-6)):
                            warnings.append(f"{tag} invalid body split")
                        else:
                            stats["symbiont_units"] += accepted
                            stats["slime_share"] += slime
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} incomplete body split")
                if kind == "tank_draw":
                    try:
                        before, cost, after = (float(row[k]) for k in ("before", "cost", "after"))
                        count = int(row["count"])
                        if (row["ok"] != "True" or count < 1 or cost <= 0 or after < 0 or before <= after
                                or not math.isclose(before, cost + after, abs_tol=.00001, rel_tol=1e-7)):
                            warnings.append(f"{tag} invalid tank transfer")
                        else:
                            stats["tank_items"] += count
                    except (KeyError, ValueError):
                        warnings.append(f"{tag} incomplete tank transfer")
                if kind == "tenebrite":
                    try:
                        days, hours, ambient, total, cap = (float(row[k]) for k in
                            ("days", "activeHours", "ambient", "combined", "cap"))
                        fraction = hours / (24 * days)
                        expected = ambient + min(3, max(0, cap - ambient)) * fraction
                        if not 0 <= fraction <= 1.00001 or not math.isclose(total, expected, abs_tol=.00001):
                            warnings.append(f"{tag} invalid tenebrite exposure")
                        else:
                            stats["exposure_hours"] += hours
                    except (KeyError, ValueError, ZeroDivisionError):
                        warnings.append(f"{tag} incomplete tenebrite exposure")
                if kind != "exchange":
                    continue
                try:
                    start, received, end, sent, lost = (float(row[k]) for k in ("before", "in", "after", "sent", "lost"))
                    drift = start + received - end - sent - lost
                    if not math.isfinite(drift) or abs(drift) > .00005 or end < 0 or end > 24.00001:
                        warnings.append(f"{tag} balance drift={drift:.8f} reserve={end}")
                    stats.update({"received": received, "food": sent, "lost": lost,
                                  "credits": int(row["events"]), "emergency": int(row["emergency"] == "True")})
                except (KeyError, ValueError):
                    warnings.append(f"{tag} incomplete exchange")
    for key, stats in totals.items():
        print(*key, " ".join(f"{k}={v:.7g}" for k, v in sorted(stats.items())))
    for item, original, runtime in sorted(stacks):
        print(f"stack {item}: source={original} runtime={runtime}")
    for warning in warnings[:40]:
        print(warning)
    print(f"warnings={len(warnings)}")
    return 1 if warnings or not totals else 0


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit("Usage: python3 Tests/check_trace.py [OmnivorousSlime.log.1] OmnivorousSlime.log")
    sys.exit(analyze(map(pathlib.Path, sys.argv[1:])))
