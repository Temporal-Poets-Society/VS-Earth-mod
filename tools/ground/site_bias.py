"""Where a reference's points sit (EA-0215): SGU's soil map read at a sample of a reference's places (the Swedish wells) and
at the random places of reference-sgumap.csv, each class's share of land side by side. A reference sited by people (wells
drilled for water, cores taken on mires) shows it here: the map is the same, only the places differ. Each sampled place is
also written with the map's class and the reference's own depth to bedrock (site-bias-<reference>.csv in the folder).

    python -I tools/ground/site_bias.py <ground-reference folder> [reference = reference-sgu.csv] [sample = 40000]
"""
import csv, glob, os, random, sys, collections
sys.path.insert(0, os.path.dirname(__file__))
import build_reference as br

csv.field_size_limit(10**8)


def main(folder, ref="reference-sgu.csv", n=40000):
    import numpy as np, shapely
    rows = [(float(r["lat"]), float(r["lon"]), r["dtb"], r["dtb_censored"]) for r in csv.DictReader(open(os.path.join(folder, ref), encoding="utf-8"))]
    rnd = random.Random(1318)
    pts = rnd.sample(rows, min(n, len(rows)))
    geo = shapely.points(np.array([p[1] for p in pts]), np.array([p[0] for p in pts]))
    cls = [None] * len(pts)
    for path in sorted(glob.glob(os.path.join(folder, "sgu-map", "*_epsg4258.zip"))):
        feats = br.sgu_map_features(path)
        tree = shapely.STRtree([g for _, g in feats])
        pi, gi = tree.query(geo, predicate="within")
        for p, g in zip(pi, gi):
            if cls[p] is None:
                cls[p] = br.sgu_map_class(feats[g][0])
        print(f"  {os.path.basename(path)}: {sum(c is not None for c in cls)} of {len(pts)} placed", flush=True)
    # each sampled place with the map's class and the reference's own depth to bedrock, for the depth check (EA-0217)
    out = os.path.join(folder, "site-bias-" + os.path.splitext(ref)[0] + ".csv")
    with open(out, "w", encoding="utf-8", newline="\n") as fh:
        w = csv.writer(fh, lineterminator="\n")
        w.writerow(["lat", "lon", "map_class", "dtb", "dtb_censored"])
        for (lat, lon, dtb, cen), c in zip(pts, cls):
            if c is not None:
                w.writerow([f"{lat:.6f}", f"{lon:.6f}", c, dtb, cen])
    at_ref = collections.Counter(c for c in cls if c not in (None, "water", "unknown"))
    rand = collections.Counter(r["layers"].split(":")[1] for r in csv.DictReader(open(os.path.join(folder, "reference-sgumap.csv"), encoding="utf-8")))
    na, nr = sum(at_ref.values()), sum(rand.values())
    print(f"\nthe soil map's class at {na} places of {ref} against {nr} random places")
    print(f"  {'class':10s} {'at the reference':>17s} {'random':>8s} {'ratio':>6s}")
    for c in sorted(set(at_ref) | set(rand), key=lambda c: -rand[c]):
        a, r = at_ref[c] / na, rand[c] / nr
        print(f"  {c:10s} {100 * a:16.1f}% {100 * r:7.1f}% {a / r if r else float('nan'):6.2f}")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else "reference-sgu.csv", int(sys.argv[3]) if len(sys.argv) > 3 else 40000)
