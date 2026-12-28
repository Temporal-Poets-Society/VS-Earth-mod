"""Earth's own land on cells of 0.1 degree, and the rock the game knows there. Writes earth-land.npz, which layers.py reads.

  land    some of the cell is dry land: in terrain.bin, or an island of islands.bin that is too small for it
  code    the number in codes of the rock at the cell's middle, 0 where nobody knows it. The codes are GLiM's. The game's rock map goes on up to a
          degree under the ice, with the rock of the nearest bare ground; here only so far as that is a fair guess
"""
import json, os, struct, sys, zlib
from pathlib import Path

import brotli
import numpy as np
from PIL import Image, ImageDraw
from scipy.spatial import cKDTree

from borrowed_land import on_sphere, wander
from layers import COLS, EARTH_LAND, OPEN_ROCK, ROWS

sys.stdout.reconfigure(encoding="utf8")

STORE = Path(os.environ["APPDATA"]) / "VintagestoryData/ModData/earth"
NOT_ROCK = ("su", "wb", "ig", "nd")           # loose ground, water, ice, no data
SEA, LAKE = 1, 2                               # terrain.bin's flags
UNDER_ICE_KM = 30                              # about so far the rock of bare ground goes on under the ice
FINER = 10                                     # islands are drawn this many times finer than the cells


def terrain_land():
    """Cells with land in terrain.bin, whose cells are three times finer."""
    data = (STORE / "data/terrain.bin").read_bytes()
    _, _, width, height, side, count = struct.unpack_from("<4s5i", data)
    index, flags, cells = np.frombuffer(data, "<i4", count * 2, 24).reshape(count, 2), np.full((height, width), SEA, np.uint8), side * side
    for tile, (start, length) in enumerate(index):
        if length:
            row, col = divmod(tile, width // side)
            tile = np.frombuffer(brotli.decompress(data[start:start + length]), np.uint8, cells, 4 * cells)          # after two bytes of height and two of depth for each cell
            flags[row * side:(row + 1) * side, col * side:(col + 1) * side] = tile.reshape(side, side)
    return ((flags & (SEA | LAKE)) == 0).reshape(ROWS, height // ROWS, COLS, width // COLS).any((1, 3))


def whole_numbers(data):
    """Numbers of seven bits a byte, the sign in the lowest bit."""
    last = data < 128
    which = np.concatenate([[0], np.cumsum(last)[:-1]])
    first = np.flatnonzero(np.concatenate([[True], last[:-1]]))
    values = np.zeros(last.sum(), np.int64)
    np.add.at(values, which, (data & 127).astype(np.int64) << 7 * (np.arange(len(data)) - first[which]))
    return values >> 1 ^ -(values & 1)


def islands_land():
    """Cells with an island of islands.bin."""
    data = (STORE / "data/islands.bin").read_bytes()
    _, _, _, cells, islands = struct.unpack_from("<4s4i", data)
    body = np.frombuffer(brotli.decompress(data[20:]), np.uint8)
    start = np.flatnonzero(body < 128)[:cells][-1] + 1 + 5 * cells                        # past the index of cells; then area, top, width and corners of each island
    corners = np.frombuffer(body.tobytes(), "<i4", islands, start + 12 * islands)
    steps = whole_numbers(body[start + 16 * islands:])
    lon, lat = np.cumsum(steps[0::2]) / 1e5, np.cumsum(steps[1::2]) / 1e5
    assert len(lon) == corners.sum()
    image = Image.new("1", (COLS * FINER, ROWS * FINER)); draw, at = ImageDraw.Draw(image), 0
    for number in corners:
        if number > 2:
            draw.polygon(list(zip((lon[at:at + number] + 180) * 10 * FINER, (90 - lat[at:at + number]) * 10 * FINER)), fill=1)
        at += number
    return np.asarray(image).reshape(ROWS, FINER, COLS, FINER).any((1, 3))


def rock_codes():
    """(number of the rock's code at each cell's middle, the codes, cells with ice on top) of the 30 arc second rock set; under loose ground and at the
    edge of the ice the rock below."""
    data = OPEN_ROCK.read_bytes()
    at, codes, number, grid, iced = 8, [""], {}, np.zeros((ROWS, COLS), np.uint16), np.zeros((ROWS, COLS), bool)
    for _ in range(struct.unpack_from("<I", data, 4)[0]):
        size = struct.unpack_from("<I", data, at)[0]; tile = data[at + 4:at + 4 + size]; at += 4 + size
        length = struct.unpack_from("<I", tile, 4)[0]
        head, body, start, fields = json.loads(tile[8:8 + length]), zlib.decompress(tile[8 + length:]), 0, {}
        shape = head["ny"], head["nx"]; finer = head["nx"] // 100
        for field in head["fields"]:
            values = np.frombuffer(body, {"u8": "<u1", "u16": "<u2"}[field["type"]], shape[0] * shape[1], start).reshape(shape); start += values.nbytes
            middle = values[finer // 2::finer, finer // 2::finer].astype(int)
            fields[field["name"]] = np.array([*field["legend"], ""])[np.where(middle == field["nodata"], -1, np.minimum(middle, len(field["legend"])))]
        none = np.full((100, 100), "")
        rock = none
        for name in ("litho", "macro", "bedrock"):                                        # the later one wins where it has something
            rock = np.where(fields.get(name, none) != "", fields.get(name, none), rock)
            if name == "macro":
                surface = np.char.ljust(rock.astype(str), 2)
        row, col = round((90 - head["north"]) * 10), round((head["west"] + 180) * 10)
        iced[row:row + 100, col:col + 100] = np.char.startswith(surface, "ig")
        for code in np.unique(rock):
            if code and code[:2] not in NOT_ROCK:
                if code not in number:
                    number[code] = len(codes); codes.append(str(code))
                grid[row:row + 100, col:col + 100][rock == code] = number[code]
    return grid, codes, iced


def far_under_ice(rock, iced):
    """Cells with ice on top that lie too far from bare rock to share it. The limit wanders, so that it is no line along the coast."""
    cells = lambda marked: on_sphere(90 - (np.nonzero(marked)[0] + .5) / 10, (np.nonzero(marked)[1] + .5) / 10 - 180)
    far = np.zeros((ROWS, COLS), bool)
    far[iced & rock] = cKDTree(cells(rock & ~iced)).query(wander(cells(iced & rock), np.random.default_rng(1)))[0] > UNDER_ICE_KM
    return far


def main():
    land = terrain_land() | islands_land()
    code, codes, iced = rock_codes()
    code[far_under_ice(code > 0, iced)] = 0
    np.savez_compressed(EARTH_LAND, land=land, code=code, codes=np.array(codes))
    print(f"{land.sum():,} cells with land, {(land & (code > 0)).sum():,} of them with rock the game knows, {len(codes) - 1} kinds of it")


if __name__ == "__main__":
    main()
