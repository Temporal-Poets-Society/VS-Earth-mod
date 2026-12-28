"""Fetch SoilGrids 2.0 texture of the deepest layer (100-200 cm): sand, clay and coarse fragments, at 2' (1/30 degree), in
10-degree tiles, for ground rules 3's grain size (ground columns 3, phase 2: texture). The layer nearest the loose ground
1-5 m down that the rules place.

Usage: python -I tools/ground/fetch_soilgrids_texture.py <out dir> [west south east north] [workers]
Writes <out dir>/soilgrids-texture-2min/<field>/<west>_<south>.tif (300x300, EPSG:4326, the WCS's own resampling to 2'),
only for tiles with land (GLiM's 0.5° grid) inside the box (default: the world). Tiles on disk are skipped, so it reruns.
Values as SoilGrids stores them: sand and clay in g/kg, coarse fragments in cm3/dm3 (both tenths of a percent).
SoilGrids 2.0 (Poggio et al. 2021, ISRIC), CC BY 4.0. Be gentle with the server: a few workers at most.
"""
import os, sys
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fetch_soilgrids_2min as F

F.FIELDS = {
    "sand": ("sand", "sand_100-200cm_mean"),
    "clay": ("clay", "clay_100-200cm_mean"),
    "cfvo": ("cfvo", "cfvo_100-200cm_mean"),
}


def land_tiles():
    """fetch_soilgrids_2min.land_tiles with GLiM's 0.5° grid found where it lives now: EARTH_RESEARCH, else the suite's
    data/earth-research (it moved out of the repository's docs)."""
    import zipfile
    import numpy as np
    for root in (os.environ.get("EARTH_RESEARCH"), os.path.join(F.REPO, "docs", "research"),
                 os.path.abspath(os.path.join(F.REPO, "..", "data", "earth-research")),
                 os.path.abspath(os.path.join(F.REPO, "..", "..", "..", "..", "data", "earth-research"))):
        src = root and os.path.join(root, "regional-geology-2026-09-29", "glim-download.zip")
        if src and os.path.exists(src):
            break
    else:
        raise SystemExit("GLiM's glim-download.zip not found (set EARTH_RESEARCH)")
    with zipfile.ZipFile(src) as z:
        glim = np.loadtxt(z.open("glim_wgs84_0point5deg.txt.asc"), skiprows=6).astype(int)
    out = []
    for s in range(-60, 90, 10):
        for w in range(-180, 180, 10):
            r0 = int((90 - (s + 10)) / 0.5); c0 = int((w + 180) / 0.5)
            block = glim[r0:r0 + 20, c0:c0 + 20]
            if ((block > 0) & (block != 16)).any():   # any land that is not ice
                out.append((w, s))
    return out


def main(out, box=(-180, -60, 180, 90), workers=3):
    w0, s0, e0, n0 = box
    tiles = [(w, s) for w, s in land_tiles() if w + 10 > w0 and w < e0 and s + 10 > s0 and s < n0]
    jobs = []
    for field in F.FIELDS:
        d = os.path.join(out, "soilgrids-texture-2min", field)
        os.makedirs(d, exist_ok=True)
        for w, s in tiles:
            p = os.path.join(d, f"{w}_{s}.tif")
            if not os.path.exists(p):
                jobs.append((field, w, s, p))
    print(f"{len(tiles)} land tiles, {len(jobs)} requests to make", flush=True)
    failed = 0
    with ThreadPoolExecutor(workers) as ex:
        for i, (field, w, s, n, err) in enumerate(ex.map(F.fetch, jobs), 1):
            if err:
                failed += 1
                print(f"FAILED {field} {w},{s}: {err}", flush=True)
            elif i % 50 == 0:
                print(f"{i}/{len(jobs)}", flush=True)
    print(f"finished, {failed} failed", flush=True)


if __name__ == "__main__":
    a = sys.argv[1:]
    box = tuple(float(x) for x in a[1:5]) if len(a) >= 5 else (-180, -60, 180, 90)
    main(a[0], box, int(a[5]) if len(a) > 5 else 3)
