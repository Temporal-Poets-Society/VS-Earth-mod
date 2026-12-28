"""Where is one material the most likely answer? (ground columns 3, phase 2: the shoreline as placement.) Among wells in till
country (calibration half), conjunctions of up to three simple conditions (depth below the highest shoreline, SoilGrids' clay
%, relief, slope, climate) and the share of wells whose loose layer 1-5 m down is the material. A rule worth placing a
deposit by must reach more than half the wells it covers, on enough of them.

Usage: python -I tools/ground/placement_search.py <points.csv> <material> [min wells = 60] [min share = 0.5]
"""
import csv, sys, itertools, math

TILLS = {"till", "thin-till", "knob-till"}


def num(r, k):
    v = r.get(k, "")
    return float(v) if v not in ("", None) else math.nan


def conditions():
    c = []
    for lo in (0, 10, 20, 40, 60, 80, 120):
        c.append((f"below shoreline >= {lo} m", lambda r, lo=lo: num(r, "below") >= lo))
    for hi in (10, 20, 40):
        c.append((f"below shoreline 0-{hi} m", lambda r, hi=hi: 0 <= num(r, "below") < hi))
    c.append(("above the shoreline", lambda r: num(r, "below") < 0))
    for lo in (15, 20, 25, 30, 35):
        c.append((f"clay >= {lo} %", lambda r, lo=lo: num(r, "clay_pct") >= lo))
    for hi in (10, 15):
        c.append((f"clay < {hi} %", lambda r, hi=hi: num(r, "clay_pct") < hi))
    for hi in (-15, -10, -5, 0, 5):
        c.append((f"relief <= {hi} m", lambda r, hi=hi: num(r, "relief") <= hi))
    for lo in (5, 10):
        c.append((f"relief >= {lo} m", lambda r, lo=lo: num(r, "relief") >= lo))
    for hi in (0.02, 0.05):
        c.append((f"slope < {hi}", lambda r, hi=hi: num(r, "slope") < hi))
    c.append(("slope >= 0.1", lambda r: num(r, "slope") >= 0.1))
    c.append(("temperate", lambda r: r["kind"].split("/")[2] == "temperate"))
    c.append(("cold", lambda r: r["kind"].split("/")[2] == "cold"))
    return c


def main():
    path, material = sys.argv[1], sys.argv[2]
    min_n = int(sys.argv[3]) if len(sys.argv) > 3 else 60
    min_share = float(sys.argv[4]) if len(sys.argv) > 4 else 0.5
    rows = []
    for r in csv.DictReader(open(path, encoding="utf-8")):
        if r["kind"].split("/")[0] not in ("lgm", "older") or r["recipe"] not in TILLS:
            continue
        c = r["ref_1_5"]
        if not c or c in ("unknown", "bedrock", "-"):
            continue
        r["below"] = str(num(r, "shoreline_m") - num(r, "elev")) if r.get("shoreline_m") else ""
        rows.append(r)
    base = sum(r["ref_1_5"] == material for r in rows) / len(rows)
    print(f"{len(rows)} wells in till country; {material} 1-5 m down at {base:.1%}")
    conds = conditions()
    hits = [[f(r) for r in rows] for _, f in conds]
    is_m = [r["ref_1_5"] == material for r in rows]
    found = []
    for k in (1, 2, 3):
        for combo in itertools.combinations(range(len(conds)), k):
            n = m = 0
            for i in range(len(rows)):
                if all(hits[c][i] for c in combo):
                    n += 1; m += is_m[i]
            if n >= min_n and m / n >= min_share:
                found.append((m / n, n, " and ".join(conds[c][0] for c in combo)))
    found.sort(key=lambda x: (-x[0] * math.sqrt(x[1])))
    for share, n, text in found[:25]:
        print(f"  {share:5.1%} of {n:5d}: {text}")
    if not found:
        best = []
        for k in (1, 2, 3):
            for combo in itertools.combinations(range(len(conds)), k):
                n = m = 0
                for i in range(len(rows)):
                    if all(hits[c][i] for c in combo):
                        n += 1; m += is_m[i]
                if n >= min_n:
                    best.append((m / n, n, " and ".join(conds[c][0] for c in combo)))
        best.sort(reverse=True)
        print("  none reaches the share; the best:")
        for share, n, text in best[:10]:
            print(f"  {share:5.1%} of {n:5d}: {text}")


if __name__ == "__main__":
    main()
