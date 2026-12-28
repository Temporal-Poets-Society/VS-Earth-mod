"""EA-0406, decision 0126: grid-lake-depths-1.bin, the depth of the 2' grid's lakes that have an invented bed.

terrain.bin (tools/bake_earth.py) holds the bed of every grid lake. Where ETOPO 2022 has the lake's floor (the Caspian,
Baikal, the Great Lakes) it is that floor; elsewhere it is a formula of the distance to the shore (6 + 14 km^0.7 m), the
same for Lake Victoria (41 m deep on average) as for Tanganyika (577 m). This bake leaves the first kind out, and gives each
cell of the others a depth:

- a lake's mean depth is HydroLAKES' (Depth_avg of the lakes whose outlet lies on it, over their area), else HydroLAKES'
  median for its area (data/lake-area-depths-1.tsv), laid out as the game lays out the outlined lakes (decision 0100):
  Dmax (1 - e^(-d / L)), d the distance to the shore, L half the lake's area over its shore's length, Dmax the floor that
  gives the lake its mean. So the mean is the published one and the deepest point is modelled (Tanganyika about 880 m, really
  1,470);
- a terminal lake (lakes-2.bin) fills a dry basin ETOPO has the floor of: its depth is the level less ETOPO's surface, plus
  the depth of the HydroLAKES lakes still standing in it (the Dead Sea), spread over the cells at that lake's level.

    .venv/Scripts/python -I tools/bake_grid_lake_depths.py <earthdata> <HydroLAKES_points_v10.shp>
        <ETOPO_2022_v1_60s_N90W180_surface.tif> <out> [<report.tsv>]

A lake also gets its outflow, the largest HydroLAKES Dis_avg on it, so the game can hold it deeper than its river (decision
0111); so do the lakes with ETOPO's floor, whose depth is then 0. A salt lake has no outflow and stays as shallow as it is (Lake
Eyre, Urmia, the Caspian's north).

The file: "EMGD", i32 version, i32 grid width, i32 cell count, then brotli of the cells' index deltas (varints, ascending,
row * width + column), one u8 a cell, round(DEPTH_CODE ln(1 + depth in m)), and one u8 a cell, round(FLOW_CODE ln(1 +
outflow in m3/s)).
"""
import math, os, struct, sys

import brotli
import numpy as np
import shapefile
import tifffile
from scipy import ndimage as ndi
from scipy.spatial import cKDTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from water_overlays import Reader, decode_tile, read_patches, terrain_tiles, varint

VERSION = 1
DEPTH_CODE = 32.0     # (1,500 m is code 234; a step is 3 % of the depth)
FLOW_CODE = 20.0      # (the Amazon's 200,000 m3/s is code 244; a step is 5 % of the flow)
RES = 30
KM = 111.32
FLAG_LAKE, FLAG_SALT, NO_LEVEL = 2, 4, -32768
BATHYMETRY_SHARE = 0.6    # a lake with ETOPO's floor below its level on this much of its area keeps it (the next one down has 0.52)
HL_KM2 = 5.0              # the grid's smallest lakes are a few 2' cells
MATCH_KM = 6.0            # an outlet lies this near its lake's cells, or 0.25 root(area) km for a large lake
MATCH_ROOT, MATCH_MAX_KM = 0.25, 40.0
FAR_KM2, FAR_KM, FAR_RATIO = 1000.0, 150.0, 1.25   # a large lake's may lie further off (Onega, Albert) on a lake of its size
MATCH_RATIO = 10.0        # ... and the grid lake is at most this much smaller than HydroLAKES' lake
MIN_COVER = 0.1           # HydroLAKES' lakes must cover this much of a grid lake to speak for it
STANDING_M = 1.5          # a terminal lake's cells this near a HydroLAKES lake's surface in ETOPO are still that lake


def grid(earthdata):
    """The grid's levels and flags with the terminal lakes filled and the outlets' tongues as land, and the terminal cells."""
    f = open(os.path.join(earthdata, "terrain.bin"), "rb").read()
    (w, h, t, count), idx = terrain_tiles(f)
    elev, level, flags = (np.zeros((h, w), np.int32) for _ in range(3))
    for k in range(count):
        r, c = divmod(k, w // t)
        s = (slice(r * t, (r + 1) * t), slice(c * t, (c + 1) * t))
        elev[s], level[s], flags[s], _ = decode_tile(f[idx[k, 0]:idx[k, 0] + idx[k, 1]], t)
    terminal = np.zeros((h, w), bool)
    for name, head in (("lakes-2.bin", 20), ("outlets.bin", 16)):
        b = open(os.path.join(earthdata, name), "rb").read()
        cells, e, lv, fl = read_patches(Reader(brotli.decompress(b[head:])), struct.unpack_from("<i", b, 12)[0])
        elev.ravel()[cells], level.ravel()[cells], flags.ravel()[cells] = e, lv, fl
        if name == "lakes-2.bin":
            terminal.ravel()[cells] = (fl & FLAG_LAKE) > 0
    return np.where(elev >= 0, 50 * np.expm1(elev / 700.0), -50 * np.expm1(-elev / 150.0)), level, flags, terminal


def lakes_of(lake, level):
    """Lake numbers from 1: the cells touching at one level."""
    out, n = np.zeros(lake.shape, np.int32), 0
    for lv in np.unique(level[lake]):
        m = lake & (level == lv)
        rr, cc = np.flatnonzero(m.any(1)), np.flatnonzero(m.any(0))
        s = (slice(rr[0], rr[-1] + 1), slice(cc[0], cc[-1] + 1))
        lab, k = ndi.label(m[s], np.ones((3, 3)))
        out[s][lab > 0] = lab[lab > 0] + n
        n += k
    return out, n


def xyz(lat, lon):
    la, lo = np.radians(lat), np.radians(lon)
    return np.column_stack([np.cos(la) * np.cos(lo), np.cos(la) * np.sin(lo), np.sin(la)]) * 6371.0


def curve(mask, mean, dy, dx):
    """The cells' depths of a lake of this mean depth (the cells of `mask`, in order), or the mean for a lake all shore."""
    pad = np.pad(mask, 1)
    d = np.maximum(ndi.distance_transform_edt(pad, sampling=(dy, dx))[1:-1, 1:-1][mask] - min(dx, dy) / 2, 0)
    shore = dx * (pad[1:] != pad[:-1]).sum() + dy * (pad[:, 1:] != pad[:, :-1]).sum()
    shape = 1 - np.exp(-d / (mask.sum() * dx * dy / shore / 2))
    return mean * shape / shape.mean()


def main(earthdata, hydrolakes, etopo, out, report=None):
    elev, level, flags, terminal = grid(earthdata)
    H, W = level.shape
    lake = ((flags & FLAG_LAKE) > 0) & (level != NO_LEVEL)
    number, n = lakes_of(lake, level)
    S = tifffile.imread(etopo).astype(np.float32).reshape(H, 2, W, 2)
    floor_share = (S < np.where(lake, level, 0)[:, None, :, None] - 1).mean((1, 3))
    S = S.mean((1, 3))
    rows, cols = np.nonzero(lake)
    k = number[rows, cols]
    lat, lon = 90 - (rows + .5) / RES, (cols + .5) / RES - 180
    cell = (KM / RES) ** 2 * np.cos(np.radians(lat))
    area = np.bincount(k, cell, n + 1)
    share = np.bincount(k, cell * floor_share[lake], n + 1) / np.maximum(area, 1e-9)
    of_terminal = np.bincount(k, terminal[lake], n + 1) > 0
    lv = np.zeros(n + 1); lv[k] = level[lake]
    salt = np.bincount(k, (flags[lake] & FLAG_SALT) > 0, n + 1) > 0

    # HydroLAKES' lakes on the grid's: the lake by the outlet that is nearest and nearest in area
    tree = cKDTree(xyz(lat, lon))
    r = shapefile.Reader(hydrolakes, encoding="latin-1")
    volume, covered, flow, names = np.zeros(n + 1), np.zeros(n + 1), np.zeros(n + 1), {}
    standing = {}

    def outlet_lake(at, a, reach, smaller, larger):
        near = np.array(tree.query_ball_point(at, reach), np.int64)
        best = None
        for g in np.unique(k[near]):
            ratio = area[g] / a
            if not 1 / smaller <= ratio <= larger:
                continue
            dist = np.min(np.linalg.norm(tree.data[near[k[near] == g]] - at, axis=1))
            score = dist / reach + (math.log(1 / ratio) if ratio < 1 else 0.25 * math.log(ratio))
            if best is None or score < best[0]:
                best = (score, g)
        return best and best[1]

    for rec in r.iterRecords(fields=["Hylak_id", "Lake_name", "Lake_area", "Depth_avg", "Elevation", "Dis_avg", "Pour_lat", "Pour_long"]):
        a = rec["Lake_area"]
        if a < HL_KM2:
            continue
        reach = max(MATCH_KM, min(MATCH_MAX_KM, MATCH_ROOT * math.sqrt(a)))
        at = xyz(np.array([rec["Pour_lat"]]), np.array([rec["Pour_long"]]))[0]
        g = outlet_lake(at, a, reach, MATCH_RATIO, math.inf) or a >= FAR_KM2 and outlet_lake(at, a, FAR_KM, FAR_RATIO, FAR_RATIO)
        if not g:
            continue
        if of_terminal[g]:
            standing.setdefault(g, []).append((a, rec["Depth_avg"], at))
        volume[g] += a * rec["Depth_avg"]
        covered[g] += a
        flow[g] = max(flow[g], rec["Dis_avg"] or 0)
        if g not in names or a > names[g][1]:
            names[g] = (rec["Lake_name"] or "?", a)

    flow[salt] = 0

    by_area = [l.split("\t") for l in open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "data", "lake-area-depths-1.tsv"),
                                           encoding="utf-8").read().splitlines() if l and l[0] != "#"][1:]
    depth = np.zeros((H, W), np.float32)
    rep = ["lat\tlon\tlevel\tkm2\tcells\tsalt\tkind\tname\tcover\told_mean\told_max\tnew_mean\tnew_max\toutflow"]
    for g, s in enumerate(ndi.find_objects(number), start=1):
        m = number[s] == g
        dy = KM / RES
        dx = dy * math.cos(math.radians(90 - (s[0].start + s[0].stop) / 2 / RES))
        kind = None
        if of_terminal[g]:
            kind = "basin"
            d = np.maximum(lv[g] - S[s][m], 0)
            for a, mean, at in standing.get(g, []):
                # its cells: ETOPO's flat water surface, the lowest of the basin near its outlet
                rr, cc = np.nonzero(m)
                la, lo = 90 - (rr + s[0].start + .5) / RES, (cc + s[1].start + .5) / RES - 180
                near = np.linalg.norm(xyz(la, lo) - at, axis=1) <= max(MATCH_KM, 2 * math.sqrt(a))
                if not near.any():
                    continue
                water = np.zeros(m.shape, bool)
                water[rr, cc] = near & (S[s][m] <= np.min(S[s][m][near]) + STANDING_M)
                if 0.5 * a <= water.sum() * dx * dy <= 2 * a:
                    d[water[m]] += curve(water, mean, dy, dx)
        elif share[g] < BATHYMETRY_SHARE:
            kind = "hydrolakes" if covered[g] >= MIN_COVER * area[g] else "area"
            mean = volume[g] / covered[g] if kind == "hydrolakes" else next(float(b) for a, b in by_area if not a or area[g] < float(a))
            d = curve(m, mean, dy, dx)
        old = lv[g] - elev[s][m]
        if kind:
            depth[s][m] = np.maximum(d, 0.05)
        c = np.flatnonzero(k == g) if area[g] > 2000 else None
        if c is not None or kind is None:
            c = np.flatnonzero(k == g) if c is None else c
            nm = names.get(g, ("-", 0))[0]
            d = d if kind else old
            rep.append(f"{lat[c].mean():.2f}\t{lon[c].mean():.2f}\t{lv[g]:.0f}\t{area[g]:.0f}\t{len(c)}\t{int(salt[g])}\t{kind or 'ETOPO (left out)'}\t{nm}\t"
                       f"{covered[g] / area[g]:.2f}\t{old.mean():.1f}\t{old.max():.0f}\t{d.mean():.1f}\t{d.max():.0f}\t{flow[g]:.0f}")

    flows = np.clip(np.round(FLOW_CODE * np.log1p(flow)), 0, 255).astype(np.uint8)[number]
    cells = np.flatnonzero((depth > 0) | (flows > 0))
    d = depth.ravel()[cells]
    codes = np.where(d > 0, np.clip(np.round(DEPTH_CODE * np.log1p(d)), 1, 255), 0).astype(np.uint8)
    body = b"".join(varint(int(v)) for v in np.diff(cells, prepend=0)) + codes.tobytes() + flows.ravel()[cells].tobytes()
    data = b"EMGD" + struct.pack("<iii", VERSION, W, len(cells)) + brotli.compress(body, quality=11, lgwin=24)
    open(out, "wb").write(data)
    print(f"{out}: {len(data)} bytes, {len(cells)} cells; {n} lakes: {int((covered > 0).sum())} with a HydroLAKES lake,"
          f" {int(((share >= BATHYMETRY_SHARE) & ~of_terminal)[1:].sum())} keep ETOPO's floor, {int(of_terminal.sum())} terminal")
    if report:
        open(report, "w", encoding="utf-8").write("\n".join(rep[:1] + sorted(rep[1:], key=lambda x: -float(x.split("\t")[3]))) + "\n")


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    main(*sys.argv[1:])
