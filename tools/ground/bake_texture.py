"""SoilGrids 2.0 texture of the deepest layer (100-200 cm) as a ground tile set, for ground rules 3 (ground columns 3,
phase 2: texture). Input: tools/ground/fetch_soilgrids_texture.py's 10° tiles. One EGT1 tile per 10° tile, at 2':
  sand_deep_pct, clay_deep_pct   sand and clay (%, from g/kg)
  stones_deep_pct                coarse fragments (% by volume, from cm3/dm3)
u16 in tenths of a percent, nodata 0 (SoilGrids' no data: sea, lakes, towns, ice).

Usage: python -I tools/ground/bake_texture.py <data dir holding soilgrids-texture-2min> <out .egts>
SoilGrids 2.0 (Poggio et al. 2021, ISRIC), CC BY 4.0.
"""
import os, sys, glob
import numpy as np, tifffile
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import tiles

FIELDS = [("sand", "sand_deep_pct"), ("clay", "clay_deep_pct"), ("cfvo", "stones_deep_pct")]


def main(data, out):
    root = os.path.join(data, "soilgrids-texture-2min")
    names = sorted(os.path.basename(p)[:-4] for p in glob.glob(os.path.join(root, "sand", "*.tif")))
    blobs = []
    for name in names:
        w, s = (int(x) for x in name.split("_"))
        fields = []
        for src, field in FIELDS:
            p = os.path.join(root, src, name + ".tif")
            if not os.path.exists(p):
                break
            a = tifffile.imread(p).astype(np.int32)
            if a.shape != (300, 300):
                raise SystemExit(f"{p}: {a.shape}")
            a = np.where(a > 0, np.clip(a, 1, 1000), 0).astype(np.uint16)
            fields.append(tiles.field(field, a, type="u16", scale=0.1, nodata=0))
        if len(fields) != len(FIELDS):
            print(f"  {name}: a field is missing, skipped")
            continue
        blobs.append(tiles.pack(f"soilgrids-texture {name}", "SoilGrids 2.0 sand, clay, coarse fragments 100-200 cm (Poggio et al. 2021)",
                                "CC BY 4.0 (ISRIC)", float(w), float(s + 10), 1 / 30, fields))
    n = tiles.write_set(out, blobs)
    print(f"{out}: {len(blobs)} tiles, {n / 1e6:.1f} MB")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
