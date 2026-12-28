"""The meltwater clay patches' share by height above the highest shoreline, from SGU's soil map at random places (EA-0167,
ground rules 3's ice retreat).

    python -I tools/ground/fit_shoreline_clay.py <points.csv>

Reads a GroundCheck reference run over reference-sgumap.csv (the calibration half: --half calibration), with the shoreline
tile loaded (column shoreline_m: the highest shoreline after the ice age, sgu-shoreline-1.egt) and the columns elev, recipe
(the top deposit) and ref_0_1 / earth_0_1 (the top metre's class). Among the places where the ice retreat's meltwater patches
may lie (the top deposit is till, thin till, knob till or one of the patches), each band of height above the shoreline gets
the factor that brings Earth's clay there to the map's: the map's clay share over Earth's. Prints the table and the rows for
ground-rules-v3.json's iceRetreat.shorelineOdds ([from metres above the shoreline, factor], the last at or below wins).
"""
import csv, sys

csv.field_size_limit(10**8)
PATCHABLE = {"till", "thin-till", "knob-till", "esker-gravel", "outwash-sand", "ice-lake-clay"}
BANDS = [(-1e9, -50), (-50, -20), (-20, 0), (0, 1e9)]   # metres above the shoreline: well below, below, just below, above


def main(path):
    by = [[0, 0, 0] for _ in BANDS]   # places, map clay, Earth clay
    for r in csv.DictReader(open(path, encoding="utf-8")):
        if r["ref_0_1"] in ("", "unknown") or r["earth_0_1"] == "" or not r["shoreline_m"] or not r["elev"]:
            continue
        if r["recipe"] not in PATCHABLE:
            continue
        d = float(r["elev"]) - float(r["shoreline_m"])
        for i, (a, b) in enumerate(BANDS):
            if a <= d < b:
                x = by[i]; x[0] += 1; x[1] += r["ref_0_1"] == "clay"; x[2] += r["earth_0_1"] == "clay"
    rows = []
    print(f"{'above shoreline':>16} {'places':>7} {'map clay':>9} {'Earth clay':>10} {'factor':>7}")
    for (a, b), (n, rc, ec) in zip(BANDS, by):
        f = (rc / ec) if ec else 0.0
        label = f"{'below' if a < -1e8 else a}..{'up' if b > 1e8 else b} m"
        print(f"{label:>16} {n:7d} {100 * rc / max(1, n):8.1f}% {100 * ec / max(1, n):9.1f}% {f:7.2f}")
        rows.append([-1000 if a < -1e8 else a, round(f, 2)])
    print("shorelineOdds:", rows)


if __name__ == "__main__":
    main(sys.argv[1])
