"""Writes the rock the game lays where nobody has mapped any (geology rules 7), so that the ore maps and the ground agree. Run after bare_islands.py.

  assets/earth/config/rock-unmapped-3.bin   cells of 0.1 degree. 0: the rock map alone decides, as before. 1: land that was added to the ore maps and has
                                            mapped rock. Higher: the code, in the file's list, of the rock this cell borrows

UnmappedRock.cs pins the file's bytes, so the game reads no other. A change of it after a release gets a new file name and new geology rules:
worlds already made keep theirs.
"""
import hashlib, json, struct, sys

import brotli
import numpy as np

from borrowed_land import BORROWED, BORROWED_BY_ISLANDS
from layers import COLS, EARTH_LAND, ICE_LANDS, ROWS, SUITE, TOOLS, Layers, read_land, RAW, COUNTRIES_IN

FILE = TOOLS.parent / "assets/earth/config/rock-unmapped-3.bin"
NO_CODE = 2                         # numbers of the grid that name no rock
sys.stdout.reconfigure(encoding="utf8")


def rock_of_land():
    """(the grid, its codes)"""
    layers, lender, of_islands, earth = Layers(), np.load(BORROWED).ravel(), np.load(BORROWED_BY_ISLANDS)["lender"].ravel(), np.load(EARTH_LAND)
    assert ((lender >= 0) == layers.unmapped.ravel()).all(), "run borrowed_land.py again: the land has changed"
    before = read_land(RAW / COUNTRIES_IN, without=ICE_LANDS).country > 0                        # the land of the first ore maps keeps its rock
    grid = np.where((layers.land.area > 0) & ~before, 1, 0).ravel()
    assert not before.ravel()[lender >= 0].any()
    lender = np.where(of_islands >= 0, of_islands, lender)                                      # an island the first ore maps left bare, its shore too
    borrows = np.flatnonzero(lender >= 0)
    code = earth["code"].ravel()[lender[borrows]]
    assert (code > 0).all()
    used, number = np.unique(code, return_inverse=True)
    grid[borrows] = number + NO_CODE
    return grid, [str(c) for c in earth["codes"][used]]


def main():
    grid, codes = rock_of_land()
    assert len(codes) + NO_CODE <= 256, f"{len(codes)} codes do not fit in a byte"
    head = json.dumps({"rows": ROWS, "cols": COLS, "codes": codes}).encode()
    data = b"ERU1" + struct.pack("<I", len(head)) + head + brotli.compress(grid.astype(np.uint8).tobytes(), quality=11, lgwin=24)
    FILE.write_bytes(data)
    print(f"{FILE.name}: {len(data):,} bytes, {(grid >= NO_CODE).sum():,} cells borrow {len(codes)} kinds of rock, {(grid == 1).sum():,} added cells have mapped rock; SHA-256 {hashlib.sha256(data).hexdigest()}")


if __name__ == "__main__":
    main()
