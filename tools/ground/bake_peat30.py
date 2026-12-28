"""GLWD v2's peatland at 30" as a ground tile set, for ground rules 3's peat event (ground columns 3, phase 2): in each 30"
cell (2 x 2 of GLWD's 15" pixels) the share covered by bog or wooded peatland (classes 22-27, as wetlands.bin's "bog" and
"peatforest"; each pixel's whole wetland percentage counts for its dominant class, as there). The peat lies where GLWD maps
it, not spread over a 0.1° cell: the Swedish wells (drilled on dry ground) showed that peat spread by a coarse share lands
on them.

Usage: python -I tools/ground/bake_peat30.py <combined_classes_tif.zip or its extracted folder> <out .egts>
One EGT1 tile per 10° square holding any peat: field peat_share, u8 in 250ths (scale 0.004), sea and dry land 0.
Source: Lehner et al. 2025, GLWD v2 (Earth Syst. Sci. Data 17, 2277-2329), CC BY 4.0.
"""
import os, sys, tempfile, zipfile, time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import numpy as np, tifffile
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import tiles

MAIN, PCT = "GLWD_v2_0_main_class.tif", "GLWD_v2_0_area_pct.tif"
PPD = 240          # 15" pixels per degree
NODATA = 255
PEAT = (22, 23, 24, 25, 26, 27)
POOL = ThreadPoolExecutor(max(1, min(16, os.cpu_count() or 1)))
T0 = time.time()


class Raster:
    """One tiled single-band uint8 GeoTIFF from -180, 84 N at 15", read by rows (as tools/bake_wetlands.py)."""

    def __init__(self, path):
        self.tif = tifffile.TiffFile(path)
        pg = self.page = self.tif.pages[0]
        if not pg.is_tiled or pg.dtype != np.uint8:
            raise ValueError(f"{path}: expected a tiled uint8 raster")
        self.h, self.w = pg.shape
        self.th, self.tw = pg.tilelength, pg.tilewidth
        self.per_row = -(-self.w // self.tw)
        tie, px = pg.tags["ModelTiepointTag"].value, pg.tags["ModelPixelScaleTag"].value
        if abs(tie[3] + 180) > 1e-6 or abs(tie[4] - 84) > 1e-6 or abs(px[0] - 1 / PPD) > 1e-9 or self.w != 360 * PPD:
            raise ValueError(f"{path}: unexpected georeference")

    def rows(self, r0, r1):
        pg, fh = self.page, self.tif.filehandle
        out = np.full((r1 - r0, self.w), NODATA, np.uint8)
        segs = [s * self.per_row + k for s in range(r0 // self.th, (r1 - 1) // self.th + 1) for k in range(self.per_row)]
        data = []
        for i in segs:
            if pg.databytecounts[i]:
                fh.seek(pg.dataoffsets[i]); data.append(fh.read(pg.databytecounts[i]))
            else:
                data.append(None)

        def decode(item):
            i, d = item
            if d is None:
                return
            y, x = (i // self.per_row) * self.th, (i % self.per_row) * self.tw
            ya, yb, xb = max(y, r0), min(y + self.th, r1, self.h), min(x + self.tw, self.w)
            seg = pg.decode(d, i)[0]
            seg = np.asarray(seg).reshape(seg.shape[-3], seg.shape[-2])
            out[ya - r0:yb - r0, x:xb] = seg[ya - y:yb - y, :xb - x]
        list(POOL.map(decode, zip(segs, data)))
        return out


def bake(main_path, pct_path, out):
    main, pct = Raster(main_path), Raster(pct_path)
    peat = np.zeros(256, bool); peat[list(PEAT)] = True
    south = 84 - main.h / PPD
    blobs, total = [], 0.0
    # 10° tiles on whole degrees from 90 N; GLWD starts at 84 N, so the 80-90 N tile's top 6° stay empty
    for north in range(90, int(south) - 10, -10):
        top = max(0, north - 84) * 120                      # tile rows above GLWD's north edge
        r0 = max(0, 84 - north) * PPD
        r1 = min(main.h, (84 - north + 10) * PPD)
        if r1 <= r0:
            continue
        cls, area = main.rows(r0, r1), pct.rows(r0, r1)
        a = np.where(peat[cls] & (area != NODATA), area, 0).astype(np.uint16)
        n = (r1 - r0) // 2
        share = a[:2 * n].reshape(n, 2, 360 * PPD // 2, 2).sum(axis=(1, 3))      # 0..400: four pixels' percentages
        cells = ((share.astype(np.int32) * 250 + 200) // 400).astype(np.uint8)
        full = np.zeros((1200, 360 * 120), np.uint8)
        full[top:top + n] = cells[:1200 - top]
        for west in range(-180, 180, 10):
            c0 = (west + 180) * 120
            tile = full[:, c0:c0 + 1200]
            if not tile.any():
                continue
            total += float(tile.sum(dtype=np.int64)) / 250
            blobs.append(tiles.pack(f"glwd-peat {west}_{north}", "GLWD v2 (Lehner et al. 2025): bog and wooded peatland, classes 22-27",
                                    "CC BY 4.0", float(west), float(north), 1 / 120,
                                    [tiles.field("peat_share", np.ascontiguousarray(tile), type="u8", scale=0.004, nodata=255)]))
        print(f"[{time.time() - T0:6.0f}s] tiles down to {north - 10}: {len(blobs)} with peat", flush=True)
    main.tif.close(); pct.tif.close()
    n = tiles.write_set(out, blobs)
    print(f"{out}: {len(blobs)} tiles, {n / 1e6:.1f} MB; peat over {total:,.0f} 30-second cells' worth")


if __name__ == "__main__":
    src, out = Path(sys.argv[1]), sys.argv[2]
    if src.is_dir():
        bake(src / MAIN, src / PCT, out)
    else:
        with tempfile.TemporaryDirectory(prefix="glwd-") as tmp, zipfile.ZipFile(src) as z:
            names = {Path(n).name: n for n in z.namelist()}
            paths = [Path(z.extract(names[want], tmp)) for want in (MAIN, PCT)]
            bake(paths[0], paths[1], out)
