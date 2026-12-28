"""What the reference columns record near Earth's rivers (ground columns 3, phase 2: height above the river), from a
GroundCheck reference run (points.csv, calibration half): the measured class of the top metre below the soil and of 1-5 m
down, by the place's height above the nearest river's water and its distance from it, and by the river's discharge.

Usage: python -I tools/ground/priors_rivers.py <points.csv> [min points per row = 60]
"""
import csv, sys, collections

ABOVE = [("<2 m", -1e9, 2), ("2-5 m", 2, 5), ("5-10 m", 5, 10), ("10-20 m", 10, 20), ("20-50 m", 20, 50), ("50+ m", 50, 1e9)]
DIST = [("<300 m", 0, 300), ("300-1000 m", 300, 1000), ("1-3 km", 1000, 3000), ("3-10 km", 3000, 1e9)]
QS = [("Q<30", 0, 30), ("Q30-300", 30, 300), ("Q300+", 300, 1e12)]
CLASSES = ("clay", "silt", "sand", "gravel", "till", "peat", "weathered", "bedrock")


def band(v, bands):
    for name, lo, hi in bands:
        if lo <= v < hi:
            return name
    return None


def main():
    rows = list(csv.DictReader(open(sys.argv[1], encoding="utf-8")))
    min_n = int(sys.argv[2]) if len(sys.argv) > 2 else 60
    near = sum(1 for r in rows if r.get("river_m"))
    print(f"{len(rows)} points, {near} with one of Earth's rivers within 10 km")
    for depth in ("ref_0_1", "ref_1_5"):
        groups = collections.defaultdict(collections.Counter)
        for r in rows:
            c = r[depth]
            if not c or c in ("unknown", "-"):
                continue
            ice = r["kind"].split("/")[0]
            glaciated = "glaciated" if ice in ("lgm", "older") else "never iced"
            if not r.get("river_m"):
                groups[(glaciated, "no river within 10 km", "", "")][c] += 1
                continue
            a = band(float(r["above_river_m"]), ABOVE); d = band(float(r["river_m"]), DIST); q = band(float(r["river_q"]), QS)
            groups[(glaciated, a, d, "")][c] += 1
            groups[(glaciated, a, "", q)][c] += 1
        print(f"\n== {depth}: share of each class")
        print(f"{'':12s} {'above river':12s} {'distance':12s} {'river':8s} {'n':>6s} " + " ".join(f"{c:>8s}" for c in CLASSES))
        for key in sorted(groups):
            cnt = groups[key]; n = sum(cnt.values())
            if n < min_n:
                continue
            print(f"{key[0]:12s} {key[1]:12s} {key[2]:12s} {key[3]:8s} {n:6d} " + " ".join(f"{cnt[c] / n:8.2f}" for c in CLASSES))


if __name__ == "__main__":
    main()
