"""Fit ground rules 3's settings on the calibration half: set values in ground-rules-v3.json, score with GroundCheck on
the Swedish wells and the world soil profiles, and summarise against the baseline (rules 2, base-<source>-<half>).

Usage: python -I tools/ground/fit_rules3.py <worktree> <reference folder> <work folder> <half> <setting=value[,...]> ...
  setting: reliefExponent (slopes), meltwater (off: the iceRetreat event without priors), maxGrowBlocks,
           built (yes: score the columns as built in blocks; the baseline is then built-<source>-<half>)
Each argument after <half> is one trial (comma-separated settings); the rules file is restored at the end.
(The venv's python: compare_points needs numpy.)
"""
import json, os, re, subprocess, sys, pathlib
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import compare_points as C

root, ref, work, half = sys.argv[1:5]
trials = sys.argv[5:]
rules = pathlib.Path(root, "assets/earth/config/ground-rules-v3.json")
original = rules.read_bytes()
exe = str(next(pathlib.Path(root, "tools/GroundCheck/bin/Release").glob("net*/GroundCheck.exe")))
EXTRA = os.environ.get("GROUND_EXTRA")   # GroundCheck --ground-extra: a folder of new ground sets to try


def apply(trial):
    """The trial's rules file and whether it is scored as built."""
    r = json.loads(original.decode("utf-8"))
    built = False
    for kv in trial.split(","):
        k, v = kv.split("=")
        if k == "reliefExponent":
            r["slopes"]["reliefExponent"] = float(v)
        elif k == "meltwater":
            if v == "off":
                r["iceRetreat"]["priors"] = {}
        elif k == "maxGrowBlocks":
            r["rounding"]["maxGrowBlocks"] = int(v)
        elif k == "built":
            built = v == "yes"
        else:
            raise SystemExit("unknown setting " + k)
    rules.write_bytes(json.dumps(r, ensure_ascii=False, indent=1).encode("utf-8"))
    return built


def score(tag, built):
    out = {}
    for src in ("sgu", "wosis"):
        d = os.path.join(work, f"{tag}-{src}-{half}")
        subprocess.run([exe, root, "reference", os.path.join(ref, f"reference-{src}.csv"), d, "40000", "--half", half, "--rules", "3"]
                       + (["--built"] if built else []) + (["--ground-extra", EXTRA] if EXTRA else []), check=True, capture_output=True)
        base = C.load(os.path.join(work, f"{'built2' if built else 'base'}-{src}-{half}", "points.csv"))
        new = C.load(os.path.join(d, "points.csv"))
        ids = sorted(set(base) & set(new))
        out[src] = (C.measures(sum(C.np.array(C.counts(base[i]), dtype=float) for i in ids)),
                    C.measures(sum(C.np.array(C.counts(new[i]), dtype=float) for i in ids)))
    return out


try:
    for trial in trials:
        built = apply(trial)
        tag = "trial-" + re.sub(r"[^a-z0-9.]+", "_", trial.lower())
        res = score(tag, built)
        print(f"\n== {trial}")
        for src, (b, a) in res.items():
            keys = [k for k in sorted(b) if b[k][1][0] >= C.MIN_MEASURE]
            diffs = [100 * (a[k][0][0] - b[k][0][0]) for k in keys]
            print(f"  {src:6s} " + "  ".join(f"{k.replace(' within 5 m', '<5m')} {100 * a[k][0][0]:.1f}({100 * (a[k][0][0] - b[k][0][0]):+.1f})" for k in keys)
                  + (f"   mean change {sum(diffs) / len(diffs):+.2f}" if diffs else ""))
finally:
    rules.write_bytes(original)
