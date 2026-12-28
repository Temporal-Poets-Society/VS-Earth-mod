"""Ground rules 3's ice retreat priors from a GroundCheck reference run (points.csv, calibration half): among wells in till
country (Earth's recipe till, thin till or knob till on formerly glaciated ground) whose measured class 1-5 m down is
loose, the share of gravel, sand and clay, by climate (cold, temperate), landform and place against the highest shoreline
(above it, or how far below), and clay's share by SoilGrids' clay %.

Usage: python -I tools/ground/priors_ice_retreat.py <points.csv> [min wells per row = 80]
       python -I tools/ground/priors_ice_retreat.py --map <points.csv> [min places per row = 150]

With --map the points are SGU's soil map at random places (build_reference.py sgumap), run with the patches off (priors
emptied), calibration half: the share of each class the map gives the top metre among till country's mineral places
(peat left out: the peat event lies on whatever is below it), by climate and landform, and clay's odds by SoilGrids' clay
%. The wells are drilled for water and sit on sand and gravel more often than the land has them (EA-0215); the map's
places are where a place happens to be.
"""
import csv, sys, collections

TILLS = {"till", "thin-till", "knob-till"}
CLAY_ROWS = [0, 10, 15, 20, 25, 30, 35]   # SoilGrids clay % rows of iceRetreat.clayOdds (from %, the last at or below wins)
SHORE = [("above", -1e9, 0), ("shore", 0, 15), ("below", 15, 80), ("deep", 80, 1e9)]   # as ground-rules-v3.json iceRetreat.shoreline.bands


def shore_class(r):
    if not r.get("shoreline_m"):
        return "no shoreline"
    d = float(r["shoreline_m"]) - float(r["elev"])
    for name, lo, hi in SHORE:
        if lo <= d < hi:
            return name
    return "above"


def texture(rows):
    """In till country, each loose class's share 1-5 m down by SoilGrids' texture at 100-200 cm (sand, clay, stones) and
    clay by its 15-30 cm clay, as factors on the class's mean share (the odds the rules would use)."""
    tills = [r for r in rows if r["kind"].split("/")[0] in ("lgm", "older") and r["recipe"] in TILLS
             and r["ref_1_5"] and r["ref_1_5"] not in ("unknown", "bedrock", "-")]
    for field, cls, step in (("sand_deep_pct", "sand", 5), ("stones_deep_pct", "gravel", 5), ("clay_deep_pct", "clay", 5), ("clay_pct", "clay", 5)):
        have = [r for r in tills if r.get(field)]
        if not have:
            continue
        mean = sum(r["ref_1_5"] == cls for r in have) / len(have)
        bins = collections.defaultdict(lambda: [0, 0])
        for r in have:
            b = int(float(r[field]) // step) * step
            bins[b][0] += r["ref_1_5"] == cls; bins[b][1] += 1
        line = "  ".join(f"{b}%: {k / n:.2f} x{k / n / mean:.2f} ({n})" for b, (k, n) in sorted(bins.items()) if n >= 60)
        print(f"\n{cls} 1-5 m by {field} (mean {mean:.3f} of {len(have)} wells): {line}")


def main():
    rows = list(csv.DictReader(open(sys.argv[1], encoding="utf-8")))
    min_n = int(sys.argv[2]) if len(sys.argv) > 2 else 80
    groups = collections.defaultdict(collections.Counter)
    clay_by = collections.defaultdict(collections.Counter)
    for r in rows:
        ice, _, climate, landform = r["kind"].split("/")
        if ice not in ("lgm", "older") or r["recipe"] not in TILLS:
            continue
        c = r["ref_1_5"]
        if not c or c in ("unknown", "bedrock", "-"):
            continue
        sc = shore_class(r)
        for key in (f"{climate}/{landform}/{sc}", f"{landform}/{sc}", f"*/{sc}", f"{climate}/{landform}"):
            groups[key][c] += 1
        if r["clay_pct"]:
            cp = float(r["clay_pct"])
            clay_by[(sc, min(35, int(cp // 5) * 5))][c] += 1
    print(f"{'key':40s} {'n':>6s} {'gravel':>7s} {'sand':>6s} {'clay':>6s} {'silt':>6s} {'till':>6s}")
    for key in sorted(groups, key=lambda k: (k.count('/'), k)):
        cnt = groups[key]; n = sum(cnt.values())
        if n < min_n:
            continue
        print(f"{key:40s} {n:6d} " + " ".join(f"{cnt[c] / n:6.3f}" for c in ("gravel", "sand", "clay", "silt", "till")))
    # ready for ground-rules-v3.json: the band keys with enough wells, measured shares (scaled later by the fit)
    import json
    out = {}
    for key in sorted(groups, key=lambda k: (k.count("/"), k)):
        cnt = groups[key]; n = sum(cnt.values())
        if n >= min_n and key.split("/")[-1] in [s[0] for s in SHORE]:
            out[key] = {c: round(cnt[c] / n, 3) for c in ("gravel", "sand", "clay")}
    print("\npriors:", json.dumps(out))
    texture(rows)
    print("\nclay share by place against the shoreline and SoilGrids clay % (rows with at least 40 wells)")
    for sc, *_ in [("no shoreline",)] + SHORE:
        line = []
        for b in range(0, 40, 5):
            cnt = clay_by[(sc, b)]; n = sum(cnt.values())
            line.append(f"{b:2d}%: {cnt['clay'] / n:.2f} ({n})" if n >= 40 else f"{b:2d}%:   -     ")
        print(f"  {sc:14s} " + "  ".join(line))


def map_priors(path, min_n=150):
    """Priors and clay odds from the soil map's places (see the module's docstring), ready for ground-rules-v3.json."""
    import json
    rows = [r for r in csv.DictReader(open(path, encoding="utf-8"))
            if r["kind"].split("/")[0] in ("lgm", "older") and r["recipe"] in TILLS and r["ref_0_1"] not in ("", "unknown", "peat")]
    groups = collections.defaultdict(collections.Counter)
    for r in rows:
        _, _, climate, landform = r["kind"].split("/")
        for key in (f"{climate}/{landform}", landform, "*"):
            groups[key][r["ref_0_1"]] += 1
    print(f"{len(rows)} mineral places in till country")
    print(f"{'key':28s} {'n':>6s} " + " ".join(f"{c:>8s}" for c in ("gravel", "sand", "clay", "silt", "till", "bedrock")))
    for key in sorted(groups, key=lambda k: (k.count("/"), k)):
        cnt = groups[key]; n = sum(cnt.values())
        print(f"{key:28s} {n:6d} " + " ".join(f"{cnt[c] / n:8.3f}" for c in ("gravel", "sand", "clay", "silt", "till", "bedrock")))
    out = {}
    for key in sorted(groups, key=lambda k: (k.count("/"), k)):
        cnt = groups[key]; n = sum(cnt.values())
        if "/" in key and n >= min_n and not key.endswith("/unknown"):
            out[key] = {c: round(cnt[c] / n, 3) for c in ("gravel", "sand", "clay")}
    for key in sorted(groups):
        cnt = groups[key]; n = sum(cnt.values())
        if "/" not in key and key not in ("*", "unknown") and n >= min_n:
            out[key] = {c: round(cnt[c] / n, 3) for c in ("gravel", "sand", "clay")}
    print("\npriors:", json.dumps(out))
    # clay's odds by SoilGrids' clay % (15-30 cm): the rules take a key's clay prior times its clay row's factor, and clay %
    # runs with climate (the south's clay plains), so the priors and the factors are fitted together (iterative proportional
    # fitting): the expected clay per key and per clay row both match the map's
    def row_of(cp):
        return max([b for b in CLAY_ROWS if b <= cp] or [0])

    keyed = []
    for r in rows:
        _, _, climate, landform = r["kind"].split("/")
        climate = "cold" if climate == "polar" else climate   # the rules' climate groups are cold and temperate
        key = f"{climate}/{landform}" if f"{climate}/{landform}" in out else landform if landform in out else None
        if key and r["clay_pct"]:
            keyed.append((key, row_of(float(r["clay_pct"])), r["ref_0_1"] == "clay"))
    prior = {k: out[k]["clay"] for k in out}
    factor = {b: 1.0 for b in CLAY_ROWS}
    act_k, act_b = collections.Counter(), collections.Counter()
    for k, b, c in keyed:
        act_k[k] += c; act_b[b] += c
    for _ in range(200):
        exp_b = collections.Counter()
        for k, b, _ in keyed:
            exp_b[b] += prior[k] * factor[b]
        factor = {b: factor[b] * act_b[b] / exp_b[b] if exp_b[b] > 0 else factor[b] for b in CLAY_ROWS}
        exp_k = collections.Counter()
        for k, b, _ in keyed:
            exp_k[k] += prior[k] * factor[b]
        prior = {k: prior[k] * act_k[k] / exp_k[k] if exp_k[k] > 0 else prior[k] for k in prior}
    # factors relative to the 15 % row (about the mean clay soil), so each prior reads as clay's share there
    ref = factor[15]
    for k in out:
        out[k]["clay"] = round(prior[k] * ref, 3)
    odds = [[b, round(factor[b] / ref, 2)] for b in CLAY_ROWS]
    print("\npriors (clay fitted with the clay rows):", json.dumps(out))
    print("clayOdds:", json.dumps(odds))
    n_b = collections.Counter(b for _, b, _ in keyed)
    print("places by clay row:", dict(sorted(n_b.items())), "clay found:", dict(sorted(act_b.items())))

if __name__ == "__main__":
    if sys.argv[1] == "--map":
        map_priors(sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 150)
    else:
        main()
