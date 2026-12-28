"""A category's share per cell (GroundCheck share's "ESHR" grid) as a ground tile set, for ground rules 3: the share of
SoilGrids' Histosols in each 0.1° cell, by which the peat event thins the soil map's peat to GLWD's peatland.

Usage: python -I tools/ground/bake_share.py <grid.bin> <field name> <source> <licence> <out .egts>
One EGT1 tile per 10° square with any value: the field as u8 in 250ths (scale 0.004), nodata 255 (no sample had the field).
"""
import os, sys, struct
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import tiles


def main(src, field, source, licence, out):
    b = open(src, "rb").read()
    if b[:4] != b"ESHR":
        raise SystemExit("not a GroundCheck share grid")
    west, north, step = struct.unpack_from("<ddd", b, 4)
    nx, ny = struct.unpack_from("<ii", b, 28)
    g = np.frombuffer(b, np.uint8, nx * ny, 36).reshape(ny, nx)
    per = int(round(10 / step))
    blobs = []
    for j0 in range(0, ny, per):
        for i0 in range(0, nx, per):
            a = g[j0:j0 + per, i0:i0 + per]
            if (a == 255).all() or not (a < 255).any():
                continue
            blobs.append(tiles.pack(f"{field} {west + i0 * step:.0f}_{north - j0 * step:.0f}", source, licence,
                                    west + i0 * step, north - j0 * step, step,
                                    [tiles.field(field, np.ascontiguousarray(a), type="u8", scale=0.004, nodata=255)]))
    n = tiles.write_set(out, blobs)
    print(f"{out}: {len(blobs)} tiles, {n / 1e6:.1f} MB")


if __name__ == "__main__":
    main(*sys.argv[1:6])
