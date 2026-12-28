"""Compare two GroundCheck reference runs (points.csv) point by point, overall and per kind of landscape.

Usage: python -I tools/ground/compare_points.py <before points.csv> <after points.csv> [min points per kind = 200]
       (the venv's python: numpy for the bootstrap)

Measures, each the share of points where it holds (higher is better):
  exact 0-1 / 1-5 / 5-20  Earth's class in the band equals the measured one (bands where the measured class is known)
  family 1-5             the same family (fine, coarse, mixed, crust, organic, rock) at 1-5 m
  clay / sand / gravel / till within 5 m   Earth has it where measured, or neither has it (balanced: the mean of the
                                           share found and the share not invented; n is the smaller of the two halves)
  depth x2               Earth's cover within a factor 2 of the measured depth to bedrock (uncensored holes)
  coarse 0-7.5 m         mostly sand and gravel (half or more) in the top 7.5 m of the loose ground, in Earth and in the
                         reference alike (balanced as the presence measures; the USGS logs give it, other sources' layers)

Ground rules 3's gate (plan sections 6.9 and 8): no kind of landscape worse than the baseline by more than its tolerance
on the mean of its measures. The tolerance is 1 point or twice the change's sampling noise in that kind, whichever is
larger: the noise is the standard deviation of the change over bootstrap resamples of the kind's points (the same points
resampled in both runs), so a small kind is not failed for a swing its few points cannot tell from chance (phase 1 saw
kinds of about 250 profiles move by 4 points between the two halves for any setting).
"""
import csv, sys, collections, math
import numpy as np

FAMILY = {"clay": "fine", "silt": "fine", "sand": "coarse", "gravel": "coarse", "till": "mixed", "colluvium": "mixed",
          "weathered": "mixed", "loam": "mixed", "calcrete": "crust", "gypsum": "crust", "salt": "crust", "laterite": "crust",
          "peat": "organic", "topsoil": "organic", "bedrock": "rock"}

MIN_MEASURE = 50   # a measure judged on fewer points than this is printed but never flagged
BOOTSTRAP = 200    # resamples per kind for the gate's noise
SEED = 20261122

BANDS = ("0_1", "1_5", "5_20")
PRESENCE = ("clay", "sand", "gravel", "till")
# one point's counts: hit and total per exact band, family, depth; both / Earth only / measured only / neither per presence
WIDTH = 2 * len(BANDS) + 2 + 2 + 4 * len(PRESENCE) + 4


def load(path):
    return {r["id"]: r for r in csv.DictReader(open(path, encoding="utf-8"))}


def known(c):
    return c and c not in ("unknown", "-")


def counts(r):
    v = [0] * WIDTH
    for j, b in enumerate(BANDS):
        ref, e = r["ref_" + b], r["earth_" + b]
        if known(ref):
            v[2 * j] += ref == e
            v[2 * j + 1] += 1
    o = 2 * len(BANDS)
    ref, e = r["ref_1_5"], r["earth_1_5"]
    if known(ref):
        v[o] += FAMILY.get(ref, ref) == FAMILY.get(e, e)
        v[o + 1] += 1
    o += 2
    if r["dtb_ref"] and r["dtb_censored"] == "0" and float(r["dtb_ref"]) > 0:
        c = float(r["cover_earth"] or 0)
        v[o] += c > 0 and abs(math.log(c / float(r["dtb_ref"]))) <= math.log(2)
        v[o + 1] += 1
    o += 2
    if known(r["ref_0_1"]) or known(r["ref_1_5"]):
        for j, k in enumerate(PRESENCE):
            rr = k in (r["ref_0_1"], r["ref_1_5"]); ee = k in (r["earth_0_1"], r["earth_1_5"])
            v[o + 4 * j + (0 if rr and ee else 1 if ee else 2 if rr else 3)] += 1
    o += 4 * len(PRESENCE)
    rc, ec = r.get("ref_coarse_7_5", ""), r.get("earth_coarse_7_5", "")
    if rc and ec:
        rr, ee = float(rc) >= 50, float(ec) >= 50
        v[o + (0 if rr and ee else 1 if ee else 2 if rr else 3)] += 1
    return v


def measures(s):
    """The measures from summed counts: rows of s are resamples (or one row), columns the counts. -> {name: (values, n)}"""
    s = np.atleast_2d(np.asarray(s, dtype=float))
    with np.errstate(invalid="ignore", divide="ignore"):
        out = {}
        for j, b in enumerate(BANDS):
            out["exact " + b.replace("_", "-")] = (s[:, 2 * j] / s[:, 2 * j + 1], s[:, 2 * j + 1])
        o = 2 * len(BANDS)
        out["family 1-5"] = (s[:, o] / s[:, o + 1], s[:, o + 1]); o += 2
        out["depth x2"] = (s[:, o] / s[:, o + 1], s[:, o + 1]); o += 2
        for j, k in enumerate(PRESENCE):
            both, eo, ro, nn = (s[:, o + 4 * j + i] for i in range(4))
            found, clean = both / (both + ro), nn / (nn + eo)
            # judged on its smaller half: the places where the material was measured, or those where it was not
            out[k + " within 5 m"] = ((found + clean) / 2, np.minimum(both + ro, nn + eo))
        o += 4 * len(PRESENCE)
        both, eo, ro, nn = (s[:, o + i] for i in range(4))
        out["coarse 0-7.5 m"] = (((both / (both + ro)) + (nn / (nn + eo))) / 2, np.minimum(both + ro, nn + eo))
    return out


def main():
    before, after = load(sys.argv[1]), load(sys.argv[2])
    min_n = int(sys.argv[3]) if len(sys.argv) > 3 else 200
    ids = sorted(set(before) & set(after))
    groups = collections.defaultdict(list)
    for i in ids:
        groups["ALL"].append(i)
        groups[after[i]["kind"]].append(i)
    rng = np.random.default_rng(SEED)
    worse = []
    kinds = []   # (kind, n, combined change, its noise)
    for g, members in sorted(groups.items(), key=lambda kv: (kv[0] != "ALL", -len(kv[1]))):
        if len(members) < min_n:
            continue
        cb = np.array([counts(before[i]) for i in members], dtype=float)
        ca = np.array([counts(after[i]) for i in members], dtype=float)
        mb, ma = measures(cb.sum(0)), measures(ca.sum(0))
        print(f"\n{g}  (n={len(members)})")
        judged = []
        for k in sorted(mb):
            b, a, n = mb[k][0][0], ma[k][0][0], int(mb[k][1][0])
            d = a - b
            few = n < MIN_MEASURE
            flag = "" if few else "  WORSE" if d < -0.01 else "  better" if d > 0.01 else ""
            print(f"  {k:22s} {100 * b:5.1f}% -> {100 * a:5.1f}%  ({100 * d:+5.1f})  n={n}{'  (too few to judge)' if few else flag}")
            if d < -0.01 and g != "ALL" and not few:
                worse.append((g, k, d))
            if not few and not math.isnan(d):
                judged.append(k)
        if not judged:
            continue
        d = float(np.mean([ma[k][0][0] - mb[k][0][0] for k in judged]))
        noise = float("nan")
        if g != "ALL":
            # the same resample of the kind's points in both runs: the change's own sampling noise
            w = rng.multinomial(len(members), np.full(len(members), 1 / len(members)), size=BOOTSTRAP).astype(float)
            rb, ra = measures(w @ cb), measures(w @ ca)
            changes = np.nanmean(np.stack([ra[k][0] - rb[k][0] for k in judged]), axis=0)
            noise = float(np.nanstd(changes))
        kinds.append((g, len(members), d, noise))
        print(f"  combined (mean of {len(judged)} measures) {100 * d:+.2f}" + ("" if math.isnan(noise) else f", noise {100 * noise:.2f}"))
    print("\nGate (combined score per kind of landscape; tolerance 1 point or twice the change's noise, whichever is larger):")
    for g, n, d, noise in kinds:
        tol = max(0.01, 2 * noise) if not math.isnan(noise) else 0.01
        verdict = "" if g == "ALL" else "  FAILS" if d < -tol else "  within noise" if d < -0.01 else ""
        print(f"  {g:40s} n={n:6d} {100 * d:+6.2f}" + ("" if g == "ALL" else f"  tolerance {100 * tol:.2f}") + verdict)
    print(f"\n{len(worse)} measure(s) worse by more than 1 point in a kind with at least {min_n} points")
    for g, k, d in worse:
        print(f"  {g}: {k} {100 * d:+.1f}")


if __name__ == "__main__":
    main()
