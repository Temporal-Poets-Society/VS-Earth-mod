"""Islands the first ore maps left bare borrow rock and ore from other islands. The rules are in README.md beside this file. Run after borrowed_land.py.

Most stood on the first maps as part of a country, such as Kerguelen of France, but nobody has mapped their rock, so no ore could be there at any
seed. The others can hold no ore on the rock they have, or their rock is published but not mapped on all of the island. Writes borrowed-islands.npz beside this file: for each cell of the
grid the cell it borrows from, and their published rock. Run it again only when the land or its rock has changed (borrowed_land.py says why).
"""
import json, sys

import numpy as np
from scipy.ndimage import distance_transform_edt, label

from borrowed_land import BORROWED_BY_ISLANDS, PUBLISHED_ROCKS, Pieces
from layers import COLS, ICE_LANDS, ROWS, TOOLS, Layers
sys.path.insert(0, str(TOOLS / "ore-types"))
from pack_for_game import AllLand

CELL_KM2 = 123.9                   # a cell of 0.1 degree at the equator
LARGEST_LENDER_KM2 = 150_000       # an island up to Iceland's size may lend; larger ones have rocks of a continent, which small islands do not have


class Islands:
    """Land on the grid in connected pieces, and which of them are bare."""

    def __init__(self, layers, published):
        all_land = AllLand(layers); land, kept = all_land.is_land, all_land.of_countries
        self.number, self.count = label(land, np.ones((3, 3)))
        self.rock = land & (layers.rock_class != "")
        self.some_ore = np.any([levels > 0 for _, levels in all_land.every_map()], axis=0)
        narrow = np.cos(np.radians(90 - (np.arange(land.shape[0]) + .5) / 10))[:, None]
        self.km2 = np.bincount(self.number.ravel(), (land * narrow * CELL_KM2).ravel())
        left_bare = self.has(kept) & (~self.has(self.rock) | ~self.has(self.some_ore & kept))      # ore on an added shore alone does not help its middle
        self.is_bare = ~self.has(all_land.ice_lands) & (left_bare | ~self.has(self.some_ore) | self.has(land & ~self.rock & (published != "")))
        self.is_bare[0] = False                                              # the sea

    def has(self, cells):
        """Whether each island has any of these cells."""
        return np.bincount(self.number.ravel(), cells.ravel(), self.count + 1) > 0

    def bare(self):
        return self.is_bare[self.number]

    def lenders(self):
        """Cells with mapped rock that can hold some ore, on the other islands that are not too large."""
        return self.rock & self.some_ore & (~self.is_bare & (self.km2 <= LARGEST_LENDER_KM2))[self.number]


def published_rock(table):
    """The rock of each cell by the table of published rocks, "" where it names none. The first row whose box holds a cell decides."""
    lat = 90 - (np.arange(ROWS)[:, None] + .5) / 10; lon = (np.arange(COLS)[None] + .5) / 10 - 180
    rock = np.full((ROWS, COLS), "", "<U2")
    for row in reversed(table):
        south, north, west, east = row["box"]
        box = (lat > south) & (lat < north) & (lon > west) & (lon < east); rock[box] = row["rock"]
        for part in row.get("parts", []):
            km = np.hypot(lat - part["lat"], (lon - part["lon"]) * np.cos(np.radians(part["lat"]))) * 111.2
            rock[box & (km <= part["km"])] = part["rock"]
    return rock


def lend(islands, rock_class, published):
    """For each cell of the grid the cell it borrows from, -1 where it borrows nothing. An island whose rock is published borrows from land of that
    rock. A cell whose rock is mapped keeps it in the game, so it borrows from the nearest cell of the same rock."""
    lenders = islands.lenders(); result = Pieces(islands.bare(), lenders, rock_class).lend()
    for rock in np.unique(published[islands.bare() & (published != "")]):
        cells = islands.bare() & (published == rock)
        result = np.where(cells, Pieces(cells, lenders & (rock_class == rock), rock_class).lend(), result)
    with_rock = islands.bare() & islands.rock
    for rock in np.unique(rock_class[with_rock]):
        same = lenders & (rock_class == rock); cells = with_rock & (rock_class == rock)
        if same.any():
            row, col = distance_transform_edt(~same, return_distances=False, return_indices=True)
            result[cells] = row[cells] * COLS + col[cells]
    return result


def main():
    layers = Layers(); published = published_rock(json.loads(PUBLISHED_ROCKS.read_text(encoding="utf8"))["islands"])
    islands = Islands(layers, published); result = lend(islands, layers.rock_class, published)
    np.savez_compressed(BORROWED_BY_ISLANDS, lender=result, rock=np.where(islands.bare(), published, ""))
    known = islands.bare() & (published != "")
    print(f"{islands.is_bare.sum()} bare islands, {(result >= 0).sum():,} cells, {known.sum():,} of them on {len(np.unique(islands.number[known]))} islands with a published rock, borrow the rock of {len(np.unique(result)) - 1:,} cells of {len(np.unique(islands.number[islands.lenders()])):,} other islands")


if __name__ == "__main__":
    main()