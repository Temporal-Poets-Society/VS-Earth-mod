"""Bake assets/earth/config/wetlands.bin: the share of each grid cell covered by seven groups of wetland vegetation.

Source: Global Lakes and Wetlands Database version 2 (GLWD v2), "combined classes" GeoTIFFs (15 arc-seconds, 86400 x
33600 pixels, 180 W..180 E, 84 N..56 S, 128 x 128 LZW tiles, nodata 255 = sea):
  Lehner, B., Anand, M., Fluet-Chouinard, E., Tan, F., Aires, F., Allen, G. H., Bousquet, P., Canadell, J. G.,
  Davidson, N., Ding, M., Finlayson, C. M., Gumbricht, T., Hilarides, L., Hugelius, G., Jackson, R. B., Korver, M. C.,
  Liu, L., McIntyre, P. B., Nagy, S., Olefeldt, D., Pavelsky, T. M., Pekel, J.-F., Poulter, B., Prigent, C., Wang, J.,
  Worthington, T. A., Yamazaki, D., Zhang, X., and Thieme, M. (2025): Mapping the world's inland surface waters: an
  upgrade to the Global Lakes and Wetlands Database (GLWD v2). Earth Syst. Sci. Data 17, 2277-2329,
  https://doi.org/10.5194/essd-17-2277-2025
  Data: https://www.hydrosheds.org/products/glwd, https://doi.org/10.6084/m9.figshare.28519994
  Attribution shipped with the grid: assets/earth/config/wetland-attribution.txt
  Licence: Creative Commons Attribution 4.0 (https://creativecommons.org/licenses/by/4.0/). The authors ask that the
  original data are not redistributed whole in their original format; Earth ships only this aggregate.

The combined-classes zip holds, per pixel, GLWD_v2_0_main_class (the dominant of the 33 classes, ties to the lower
class; 0 dryland) and GLWD_v2_0_area_pct (the percentage of the pixel covered by all 33 classes together). It has no
per-class fractions, so each pixel's whole wetland percentage is given to its dominant class: a pixel 60 % bog and 30 %
lake counts as 90 % bog. Minor classes inside mixed pixels are lost, which at 15" (about 500 m) matters little at the
grid step. Sea pixels (nodata) count as area without wetland, so a coastal cell's share is of the whole cell.

Groups (layer order of the file; GLWD class IDs as in GLWD_Legend_v2_0.csv):
  0 bog          open peatland: 23 arctic/boreal, 25 temperate, 27 tropical peatland, non-forested
  1 peatforest   wooded peatland: 22, 24, 26
  2 swampforest  wooded swamp and floodplain, flooded: 8 lacustrine, 10/12 riverine, 16 palustrine (forested)
  3 marsh        open marsh, flooded: 9, 11, 13, 17 (non-forested), 30 large river delta, 31 other coastal wetland
  4 mangrove     28
  5 saltmarsh    29
  6 damp         seasonally saturated or ephemeral ground, forested or not: 14, 15, 18, 19, 20, 21. GLWD maps these from
                 maximum-inundation models and calls them its most uncertain classes (overestimated); their wooded or
                 open state is mostly today's farming (much of Picardy, the Beauce and the Po plain), so in a world of 1318
                 they are wet ground, not open marsh.
Left out: 1-7 lakes, reservoirs, rivers and streams (Earth's own water), 32 salt pans (not wetland vegetation), 33 rice
paddies (modern farmland).

File (little-endian): "EWL1", west, north, step (doubles), columns, rows, layer count (int32), each layer's name (a byte
length, then ASCII), then every layer's cells (layer-major, rows from the north, columns from the west) as bytes
round(250 x share), all in one raw deflate stream (System.IO.Compression.DeflateStream). Read by src/Ground/Core/WetlandGrid.cs.
Pixel sums are integers and zlib's level 9 is deterministic, so the same zip always gives the same file.

What is no marsh (EA-0473, decision 0158): --cuts bakes assets/earth/config/wetland-cuts-2.bin instead, four layers on the same cells,
which new worlds take out of the open marsh (WetlandGrid.WithCuts, wetland rules 3). --cuts 1 bakes wetland-cuts-1.bin, the first three of
them, which worlds with wetland rules 2 keep. GLWD tells "forested" from "non-forested" as it is
today, and on a farmed flood plain that says nothing about the land without people. So each pixel counts by how surely people had cleared
it: the share of the dry land under crops in 1300, over 3 x 3 cells of 5', says nothing up to CROPS_FEW and all from CROPS_MANY.
  0 delta        class 30, the outline of a whole river delta with its farmland, woods and towns (Bangladesh, the Po)
  1 cleared      9, 11 and 13; 9, a lake's shore, only where next to no lake is near (LAKES_FEW, LAKES_MANY): Flanders' polders, not Neusiedl's reeds
  2 coast        31
  3 outline      class 30 whole, fields or not (EA-0481, decision 0159)
The mod keeps the marsh of 0 and 2 near the sea, where water keeps the trees away, farmed or not: it knows the height. Of 3 it takes what
stands high in GLO-90, which measures treetops: a delta is flat, so high means forest.
Crops: HYDE 3.2.1, cropland of 1300 AD, km2 per 5' cell, CC0 1.0: K. Klein Goldewijk, A. Beusen, J. Doelman and E. Stehfest (2017),
  Anthropogenic land use estimates for the Holocene - HYDE 3.2, Earth Syst. Sci. Data 9, 927-953,
  https://doi.org/10.5194/essd-9-927-2017; data https://doi.org/10.17026/dans-25g-gez3

    .venv/Scripts/python -I tools/bake_wetlands.py [--zip combined_classes_tif.zip] [--step 0.05] [--out wetlands.bin]
    .venv/Scripts/python -I tools/bake_wetlands.py --cuts [1|2] [--crops cropland1300AD.asc]
"""
import argparse, math, os, shutil, struct, sys, tempfile, time, zipfile, zlib
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np
import tifffile

ROOT = Path(__file__).resolve().parents[1]
RAW = ROOT.parents[2]/'rawdata' if ROOT.parent.name == 'worktrees' else ROOT/'rawdata'
MAIN, PCT = 'GLWD_v2_0_main_class.tif', 'GLWD_v2_0_area_pct.tif'
PIXELS_PER_DEGREE = 240          # 15 arc-seconds
NODATA = 255
NORTH = 84.0                     # GLWD's north edge and the grid's
GROUPS = [
    ('bog', (23, 25, 27)),
    ('peatforest', (22, 24, 26)),
    ('swampforest', (8, 10, 12, 16)),
    ('marsh', (9, 11, 13, 17, 30, 31)),
    ('mangrove', (28,)),
    ('saltmarsh', (29,)),
    ('damp', (14, 15, 18, 19, 20, 21)),
]
CUTS = [('delta', (30,)), ('cleared', (9, 11, 13)), ('coast', (31,))]
OUTLINE = ('outline', (30,))      # wetland rules 3: class 30 a second time, without the crops
WATER = (1, 2, 3, 4, 5, 6)       # lakes and large rivers: no land for crops
CROP_PIXELS = 20                 # GLWD pixels across a 5' cell of HYDE
# From 3/10 on the meadows and pastures that go with the fields fill the plain (Bruges 30 %, Ghent 34, the Seine 38, the Po 79). From 1/10
# to 1/5 it is a guess, and a wrong one on a natural marsh (Basra 15 %, Kolleru 12) is worse than a doubtful plain left as it is.
CROPS_FEW, CROPS_MANY = 0.20, 0.30
# A lake's shore needs a lake. Lakes and reservoirs in the same 3 x 3 cells: 1 % at the most by nine tenths of Flanders' class 9, 15 % and more
# by Neusiedl's, 9 % and more by three quarters of Poyang's.
SHORE, LAKES = 9, (1, 2, 3)
LAKES_FEW, LAKES_MANY = 0.01, 0.05
SURE = 1000                      # a weight of 1, as an integer

p = argparse.ArgumentParser(description=__doc__.split('\n')[0])
p.add_argument('--zip', type=Path, default=RAW/'glwd-v2'/'combined_classes_tif.zip',
               help='GLWD v2 combined classes GeoTIFF zip, or a folder holding its two rasters already extracted')
p.add_argument('--step', type=float, default=0.1, help='grid step in degrees (a whole number of 15" pixels)')
p.add_argument('--south', type=float, default=-60.0, help='south edge of the grid (its north edge is GLWD\'s, 84 N)')
p.add_argument('--cuts', type=int, nargs='?', const=2, default=0, choices=(1, 2), help='bake wetland-cuts-2.bin (or -1) instead: what of the marsh is only a delta\'s outline or cleared land')
p.add_argument('--crops', type=Path, default=RAW/'hyde-3.2'/'cropland1300AD.asc', help='HYDE 3.2.1 cropland of 1300 AD, ESRI ASCII grid')
p.add_argument('--out', type=Path)
args = p.parse_args()
if args.cuts:
    GROUPS = CUTS
args.out = args.out or ROOT/'assets/earth/config'/(f'wetland-cuts-{args.cuts}.bin' if args.cuts else 'wetlands.bin')

T0 = time.time()
POOL = ThreadPoolExecutor(max(1, min(16, os.cpu_count() or 1)))


def log(msg):
    print(f'[{time.time() - T0:7.1f}s] {msg}', flush=True)


class Raster:
    """One tiled single-band uint8 GeoTIFF, read by rows of tiles."""

    def __init__(self, path):
        self.tif = tifffile.TiffFile(path)
        pg = self.page = self.tif.pages[0]
        if not pg.is_tiled or pg.dtype != np.uint8 or len(pg.shape) != 2:
            raise ValueError(f'{path}: expected a tiled single-band uint8 raster, got {pg.shape} {pg.dtype}')
        self.h, self.w = pg.shape
        self.th, self.tw = pg.tilelength, pg.tilewidth
        self.per_row = -(-self.w // self.tw)
        tie, px = pg.tags['ModelTiepointTag'].value, pg.tags['ModelPixelScaleTag'].value
        nodata = int(float(str(pg.tags['GDAL_NODATA'].value).strip('\x00 '))) if 'GDAL_NODATA' in pg.tags else None
        if abs(tie[3] + 180) > 1e-6 or abs(tie[4] - 84) > 1e-6 or abs(px[0] - 1 / PIXELS_PER_DEGREE) > 1e-9 \
                or abs(px[1] - 1 / PIXELS_PER_DEGREE) > 1e-9 or self.w != 360 * PIXELS_PER_DEGREE or nodata != NODATA:
            raise ValueError(f'{path}: unexpected georeference (tie {tie[3:5]}, pixel {px[:2]}, width {self.w}, nodata {nodata})')
        self.south = 84 - self.h / PIXELS_PER_DEGREE

    def rows(self, r0, r1):
        pg, fh = self.page, self.tif.filehandle
        out = np.full((r1 - r0, self.w), NODATA, np.uint8)
        segs = [s * self.per_row + k for s in range(r0 // self.th, (r1 - 1) // self.th + 1) for k in range(self.per_row)]
        data = []
        for i in segs:
            if pg.databytecounts[i]:
                fh.seek(pg.dataoffsets[i])
                data.append(fh.read(pg.databytecounts[i]))
            else:
                data.append(None)

        def decode(item):
            i, d = item
            y, x = (i // self.per_row) * self.th, (i % self.per_row) * self.tw
            ya, yb, xb = max(y, r0), min(y + self.th, r1, self.h), min(x + self.tw, self.w)
            if d is None:
                return
            seg = pg.decode(d, i)[0]
            seg = np.asarray(seg).reshape(seg.shape[-3], seg.shape[-2])
            out[ya - r0:yb - r0, x:xb] = seg[ya - y:yb - y, :xb - x]
        list(POOL.map(decode, zip(segs, data)))
        return out

    def close(self):
        self.tif.close()


def crops_weight(main):
    """0..SURE for each 5' cell from 84 N: how surely the crops of 1300 say that people had cleared its flood plains; and the same of what GLWD calls a lake's shore."""
    with open(args.crops) as f:
        head = [f.readline().split() for _ in range(6)]
        want = {'ncols': 4320, 'nrows': 2160, 'xllcorner': -180, 'yllcorner': -90, 'cellsize': 1 / 12, 'NODATA_value': -9999}
        if any(k not in want or abs(float(v) - want[k]) > 1e-6 for k, v in head):
            raise ValueError(f'{args.crops}: not a HYDE grid of 5 arc-minutes: {head}')
        crops = np.stack([np.array(line.split(), np.float64) for line in f])
    rows = main.h // CROP_PIXELS
    crops = np.maximum(crops[round((90 - NORTH) * 12):][:rows], 0)       # km2; no data is sea
    dry, lakes, all_land = np.zeros((rows, 4320)), np.zeros((rows, 4320)), np.zeros((rows, 4320))
    for r in range(0, rows, 24):
        cls = main.rows(r * CROP_PIXELS, min(r + 24, rows) * CROP_PIXELS)
        for of, pixels in ((dry, (cls != NODATA) & ~np.isin(cls, WATER)), (lakes, np.isin(cls, LAKES)), (all_land, cls != NODATA)):
            of[r:r + 24] = pixels.reshape(-1, CROP_PIXELS, 4320, CROP_PIXELS).sum(axis=(1, 3))
    cell = (6371.0 * math.pi / 180 / 12) ** 2 * np.cos(np.radians(NORTH - (np.arange(rows) + 0.5) / 12))[:, None]
    dry *= cell / CROP_PIXELS ** 2                                       # km2

    def around(a):
        # HYDE spreads a district's crops over its cells unevenly (4 % beside 97 % in Flanders), so 3 x 3 are read together
        a = np.pad(a, ((1, 1), (0, 0)))
        a = a + np.roll(a, 1, 1) + np.roll(a, -1, 1)
        return a[:-2] + a[1:-1] + a[2:]
    land = around(dry)
    share = np.where(land > 0.02 * cell, around(crops) / np.maximum(land, 1e-9), 0)

    def ease(v, few, many):
        t = np.clip((v - few) / (many - few), 0, 1)
        return t * t * (3 - 2 * t)
    cleared, lakeless = ease(share, CROPS_FEW, CROPS_MANY), 1 - ease(around(lakes) / np.maximum(around(all_land), 1), LAKES_FEW, LAKES_MANY)
    return tuple(np.rint(SURE * w).astype(np.uint32) for w in (cleared, cleared * lakeless))


def bake(folder):
    sub = round(args.step * PIXELS_PER_DEGREE)
    if sub < 1 or abs(sub - args.step * PIXELS_PER_DEGREE) > 1e-6:
        raise ValueError(f'--step {args.step} is not a whole number of 15" pixels')
    cols, rows = round(360 / args.step), round((NORTH - args.south) / args.step)
    if abs(rows * args.step - (NORTH - args.south)) > 1e-6:
        raise ValueError(f'--south {args.south} is not a whole number of steps from 84 N')
    main, pct = Raster(folder/MAIN), Raster(folder/PCT)
    if (main.h, main.w) != (pct.h, pct.w):
        raise ValueError('main class and area rasters differ in size')
    if main.h % sub:
        raise ValueError(f'{main.h} source rows are not a whole number of {sub}-pixel cells')
    log(f'GLWD v2 {main.w} x {main.h} pixels, 84 N to {main.south:g} S; grid {cols} x {rows} at {args.step:g} deg ({sub} x {sub} pixels per cell)')
    lut = np.full(256, len(GROUPS), np.uint8)              # group of each class; len(GROUPS) = no layer
    for g, (_, classes) in enumerate(GROUPS):
        lut[list(classes)] = g
    layers = GROUPS + [OUTLINE] if args.cuts >= 2 else GROUPS
    cells = np.zeros((len(layers), rows, cols), np.uint8)
    weight, shore_weight = crops_weight(main) if args.cuts else (None, None)
    full = 100 * sub * sub                                  # a cell's pixel percentages when all of it is wetland
    class_sums = np.zeros(256, np.int64)
    band = sub * main.th // math.gcd(sub, main.th)
    while band < 384:
        band *= 2
    src_rows = min(main.h, rows * sub)
    for r0 in range(0, src_rows, band):
        r1 = min(r0 + band, src_rows)
        cls, area = main.rows(r0, r1), pct.rows(r0, r1)
        sea = cls == NODATA
        if np.any(sea != (area == NODATA)):
            raise ValueError(f'rows {r0}..{r1}: the two rasters disagree on nodata')
        if np.any(area[~sea] > 100) or np.any(cls[~sea] > 33):
            raise ValueError(f'rows {r0}..{r1}: values outside 0..100 % or classes 0..33')
        area = np.where(sea, 0, area).astype(np.uint16)
        class_sums += np.bincount(cls.ravel(), weights=area.ravel(), minlength=256).astype(np.int64)
        grp = lut[cls]
        if weight is not None:
            y, x = np.arange(r0, r1) // CROP_PIXELS, np.arange(main.w) // CROP_PIXELS
            sure = np.where(cls == SHORE, shore_weight[y][:, x], weight[y][:, x])
        n = (r1 - r0) // sub
        c0 = r0 // sub
        for g in range(len(layers)):
            of = grp == g if g < len(GROUPS) else np.isin(cls, OUTLINE[1])
            part, whole = np.where(of, area, 0), full
            if weight is not None and g < len(GROUPS):
                part, whole = part * sure, full * SURE
            s = part.reshape(n, sub, cols, sub).sum(axis=(1, 3), dtype=np.int64)
            cells[g, c0:c0 + n] = (s * 500 + whole) // (2 * whole)  # round(250 x share), half up
        if (r0 // band) % 10 == 0:
            log(f'rows {r0}..{r1} of {src_rows}')
    main.close(); pct.close()
    log('wetland area attributed to each dominant class (pixel-percent sums / 100 = 15" pixels):')
    for c in range(1, 34):
        print(f'  {c:2d} {class_sums[c] / 100:14,.0f}  -> {GROUPS[lut[c]][0] if lut[c] < len(GROUPS) else "-"}')
    return cols, rows, layers, cells


def write(cols, rows, layers, cells):
    head = b'EWL1' + struct.pack('<dddiii', -180.0, NORTH, args.step, cols, rows, len(layers))
    for name, _ in layers:
        head += bytes([len(name)]) + name.encode('ascii')
    z = zlib.compressobj(level=9, method=zlib.DEFLATED, wbits=-15)
    body = z.compress(cells.tobytes(order='C')) + z.flush()
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_bytes(head + body)
    log(f'wrote {args.out} ({len(head) + len(body):,} bytes)')
    lat = NORTH - (np.arange(rows) + 0.5) * args.step
    cell_km2 = (111.32 * args.step) ** 2 * np.cos(np.radians(lat))
    for g, (name, _) in enumerate(layers):
        layer = cells[g]
        km2 = float((layer.sum(axis=1, dtype=np.int64) / 250.0 * cell_km2).sum())
        print(f'  {g} {name:12s} cells > 0: {np.count_nonzero(layer):9,d}  area {km2 / 1e6:6.3f} million km2')


if args.zip.is_dir():
    baked = bake(args.zip)
else:
    with tempfile.TemporaryDirectory(prefix='glwd-') as tmp, zipfile.ZipFile(args.zip) as z:
        names = {Path(n).name: n for n in z.namelist()}
        for want in (MAIN, PCT):
            if want not in names:
                sys.exit(f'{args.zip} has no {want}; expected the GLWD v2 combined classes GeoTIFF zip')
            log(f'extracting {names[want]}')
            with z.open(names[want]) as src, open(Path(tmp)/want, 'wb') as dst:
                shutil.copyfileobj(src, dst, 1 << 22)
        baked = bake(Path(tmp))
write(*baked)
