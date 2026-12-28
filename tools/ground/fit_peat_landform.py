"""Where in a GLWD cell the peat lies, by landform, from SGU's soil map at random places (EA-0176, ground rules 3's peat).

    python -I tools/ground/fit_peat_landform.py <points.csv>

Reads a GroundCheck reference run over reference-sgumap.csv (the calibration half: --half calibration), with its columns
kind (ice/frozen/climate/landform), ref_0_1 (the map's class of the top metre) and peatland (GLWD's share of bog and
wooded peatland in the place's 0.1 degree cell, GroundPlace.PeatShare). Among the places whose cell has peatland, each
landform's factor is the map's peat share there over GLWD's mean share there; the factors are then scaled together so that
GLWD's amount over all these places is kept (GLWD decides how much peat, the landform only where). Prints the table and the
factors for ground-rules-v3.json's peat.peatland.landform.
"""
import csv, sys

csv.field_size_limit(10**8)

# Landforms too rare in Sweden to stand alone (fewer than the gate's 200 places), pooled with their sloping neighbour: the
# map has 64 places on slopes, so slopes share the crests' factor (both sloping ground).
POOLED = {"slope": "crest"}
MIN_PLACES = 200


def main(path):
    by = {}
    rows = [r for r in csv.DictReader(open(path, encoding="utf-8"))
            if r["ref_0_1"] not in ("", "unknown") and r.get("peatland") and float(r["peatland"]) > 0]
    counts = {}
    for r in rows:
        lf = r["kind"].split("/")[-1]
        counts[lf] = counts.get(lf, 0) + 1
    for r in rows:
        g = float(r["peatland"])
        lf = r["kind"].split("/")[-1]
        if counts[lf] < MIN_PLACES and lf in POOLED:
            lf = POOLED[lf]
        x = by.setdefault(lf, [0, 0.0, 0])   # places, GLWD share sum, map peat
        x[0] += 1; x[1] += g; x[2] += r["ref_0_1"] == "peat"
    raw = {lf: (x[2] / x[0]) / (x[1] / x[0]) for lf, x in by.items() if x[1] > 0}
    glwd = sum(x[1] for x in by.values())
    laid = sum(by[lf][1] * raw[lf] for lf in raw)
    scale = glwd / laid if laid > 0 else 0
    print(f"{'landform':14} {'places':>7} {'GLWD mean':>10} {'map peat':>9} {'factor':>7}")
    for lf in sorted(by, key=lambda k: -by[k][0]):
        n, gs, pk = by[lf]
        print(f"{lf:14} {n:7d} {gs / n:10.3f} {pk / n:9.3f} {raw.get(lf, 0) * scale:7.2f}")
    print("landform factors:", {lf: round(raw[lf] * scale, 2) for lf in sorted(raw)})


if __name__ == "__main__":
    main(sys.argv[1])
