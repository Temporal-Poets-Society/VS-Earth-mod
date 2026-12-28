"""Peat against a reference that records it at random places (EA-0176): GroundCheck reference runs' points.csv, one per
placement, each scored on the places where the reference has peat in its top metre (found) and where it has none (none
invented), and their mean (balanced); with the peat share of both. Also the top metre's class overall (exact).

    python -I tools/ground/score_peat.py <name>=<points.csv> [<name>=<points.csv> ...]

Reads the columns id, ref_0_1, earth_0_1 (GroundCheck's main class of the top metre below the topsoil) and lat. A place
whose reference class is unknown is left out.
"""
import csv, sys, collections

csv.field_size_limit(10**8)


def score(path):
    rows = [r for r in csv.DictReader(open(path, encoding="utf-8")) if r["ref_0_1"] not in ("", "unknown")]
    peat_ref = [r for r in rows if r["ref_0_1"] == "peat"]
    dry_ref = [r for r in rows if r["ref_0_1"] != "peat"]
    found = sum(r["earth_0_1"] == "peat" for r in peat_ref) / max(1, len(peat_ref))
    clean = sum(r["earth_0_1"] != "peat" for r in dry_ref) / max(1, len(dry_ref))
    exact = sum(r["earth_0_1"] == r["ref_0_1"] for r in rows) / max(1, len(rows))
    bands = collections.defaultdict(lambda: [0, 0, 0, 0])
    for r in rows:
        b = "north of 63 N" if float(r["lat"]) >= 63 else "south of 63 N"
        x = bands[b]; x[0] += 1; x[1] += r["ref_0_1"] == "peat"; x[2] += r["earth_0_1"] == "peat"
        x[3] += r["ref_0_1"] == "peat" and r["earth_0_1"] == "peat"
    return len(rows), len(peat_ref) / max(1, len(rows)), sum(r["earth_0_1"] == "peat" for r in rows) / max(1, len(rows)), found, clean, exact, bands


print(f"{'placement':28} {'places':>7} {'map peat':>9} {'Earth peat':>11} {'found':>7} {'none invented':>14} {'balanced':>9} {'exact class':>12}")
for arg in sys.argv[1:]:
    name, path = arg.split("=", 1)
    n, mp, ep, found, clean, exact, bands = score(path)
    print(f"{name:28} {n:7d} {100 * mp:8.1f}% {100 * ep:10.1f}% {100 * found:6.1f}% {100 * clean:13.1f}% {100 * (found + clean) / 2:8.1f}% {100 * exact:11.1f}%")
    for b, (k, rp, e, both) in sorted(bands.items()):
        print(f"  {b:26} {k:7d} {100 * rp / k:8.1f}% {100 * e / k:10.1f}% {100 * both / max(1, rp):6.1f}%")
