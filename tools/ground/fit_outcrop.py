"""Ground rules 3's outcrop share (EA-0217) from SGU's soil map at random places: a GroundCheck reference run of
reference-sgumap.csv, calibration half, with the outcrop off. Among places whose cover's top deposit is one the rule may
leave bare (till and weathering deposits), the share the map marks bedrock (outcrop and soil under half a metre) by the
cover's planned thickness, made non-increasing (pool adjacent violators), as rows for ground-rules-v3.json
thickness.outcrop.byMetres: [from metres, share], the last row at or below the thickness wins (as iceRetreat.clayOdds).

    python -I tools/ground/fit_outcrop.py <points.csv> <deposits, comma-separated>
"""
import csv, math, sys, json

csv.field_size_limit(10**8)
EDGES = [0, 1, 1.5, 2, 2.5, 3, 4, 5, 7, 10, 15, 1e9]


def main(path, deposits):
    rows = [r for r in csv.DictReader(open(path, encoding="utf-8"))
            if r["ref_0_1"] not in ("", "unknown") and r["cover_earth"] and r["recipe"] in deposits]
    bins = []
    for a, b in zip(EDGES[:-1], EDGES[1:]):
        sel = [r for r in rows if a <= float(r["cover_earth"]) < b]
        if not sel:
            continue
        rock = sum(r["ref_0_1"] == "bedrock" for r in sel)
        mid = math.exp(sum(math.log(max(0.05, float(r["cover_earth"]))) for r in sel) / len(sel))   # geometric mean thickness
        bins.append([mid, rock, len(sel), a, b])
    # pool adjacent violators: the share may only fall as the cover thickens
    blocks = [[b[0] * b[2], b[1], b[2], [b]] for b in bins]
    i = 0
    while i < len(blocks) - 1:
        if blocks[i][1] / blocks[i][2] < blocks[i + 1][1] / blocks[i + 1][2]:
            x, y = blocks[i], blocks.pop(i + 1)
            blocks[i] = [x[0] + y[0], x[1] + y[1], x[2] + y[2], x[3] + y[3]]
            i = max(0, i - 1)
        else:
            i += 1
    print(f"{len(rows)} places whose top deposit is one of {sorted(deposits)}; map bedrock "
          f"{100 * sum(r['ref_0_1'] == 'bedrock' for r in rows) / max(1, len(rows)):.1f} %")
    for b in bins:
        print(f"  {b[3]:>4}-{'' if b[4] > 1e8 else b[4]:<4} m: {b[2]:5d} places, map bedrock {100 * b[1] / b[2]:5.1f} % (thickness {b[0]:.2f} m)")
    out = [[bl[3][0][3], round(bl[1] / bl[2], 3)] for bl in blocks]
    print("byMetres:", json.dumps(out))
    expected = 0.0
    for r in rows:
        d = float(r["cover_earth"])
        expected += share(out, d)
    print(f"expected bedrock with these rows {100 * expected / max(1, len(rows)):.1f} % of the places")


def share(rows, d):
    """The share at thickness d: the last row at or below it."""
    s = rows[0][1]
    for m, v in rows:
        if d >= m:
            s = v
    return s


if __name__ == "__main__":
    main(sys.argv[1], set(sys.argv[2].split(",")))
