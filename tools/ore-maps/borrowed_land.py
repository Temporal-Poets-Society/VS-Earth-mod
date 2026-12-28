"""Land whose rock nobody has mapped, most of it under ice, borrows the rock of mapped land of the same kind. The rules are in README.md beside this file.

A piece of land under the ice is a copy of a real piece of land elsewhere, whose crust was made the same way and at the same time. So its
rocks lie as rocks do lie, and each ore lies in them as it does there. Writes borrowed-land.npy: for each cell of the grid the cell it borrows from.
"""
import sys

import numpy as np
from scipy.ndimage import distance_transform_edt
from scipy.spatial import cKDTree

from layers import CELL_KM, COLS, ICE_LANDS, OUT, ROWS, TOOLS, Layers, numbers_of

BORROWED = OUT / "borrowed-land.npy"
# Written by bare_islands.py: "lender", and "rock", the published rock of those islands, "" where none is. Kept in Git and not made again with every bake:
# which islands are bare hangs on the ore maps too, and a new rule for an ore must not move the rock of worlds.
BORROWED_BY_ISLANDS = TOOLS / "ore-maps/borrowed-islands.npz"
PUBLISHED_ROCKS = TOOLS / "ore-maps/island-rocks.json"

PIECE_KM = 300                     # about how far one copied piece reaches: wider ones show which land it is, smaller ones are a patchwork
WAVES_KM = (250, 100, 40)          # the edges between pieces, and between kinds of crust, wander in waves this long: long ones bend them, short ones fray them
WANDER = .1                        # how far each wave moves them, as a share of its length
LEAST_LENDERS = 300                # cells of mapped land of one kind; with fewer only the kind of crust counts, not its age
TRIES = 300                        # of so many pieces of mapped land the one is taken that fits best
EDGE_KM = 80                       # it should also have the rock that is mapped this near the edge of the unmapped land, or every edge would show
EDGE_WEIGHT = 1.5                  # how much that counts against having land of the right kind
SEED = 407                         # of the item that asked for it


sys.stdout.reconfigure(encoding="utf8")


def classes(layer):
    """A class map of the atlas at the middle of each cell."""
    image = numbers_of(layer)
    finer = image.shape[0] // ROWS
    return image[finer // 2::finer, finer // 2::finer].astype(int)


def on_sphere(lat, lon):
    """Points as kilometres from the middle of the Earth."""
    a, o = np.radians(lat), np.radians(lon)
    return 6371 * np.stack([np.cos(a) * np.cos(o), np.cos(a) * np.sin(o), np.sin(a)], -1)


def wander(points, chance):
    """Each point moved by smooth waves, so that no edge between two pieces is straight."""
    moved = points.copy()
    for wave in np.repeat(WAVES_KM, 6):
        way = chance.normal(size=3); way *= 2 * np.pi / (wave * chance.uniform(.5, 1.5)) / np.linalg.norm(way)
        moved += np.sin(points @ way + chance.uniform(0, 2 * np.pi))[:, None] * chance.normal(size=3) * wave * WANDER
    return moved


def kinds_of_crust(lenders):
    """What kind of crust each cell has: how it was made and when it was last folded, or only how, where too little mapped land is like it."""
    made, folded = classes("rock-provinces"), classes("rock-last-orogen")
    both = made * 1000 + folded
    count = np.bincount(both[lenders], minlength=both.max() + 1)
    return np.where(count[both] >= LEAST_LENDERS, both, made * 1000 + 999), made


class Pieces:
    """Cuts the unmapped land into pieces and finds a lender for each."""

    def __init__(self, borrowers, lenders, rock):
        """borrowers, lenders: cells of the whole grid; rock: the class of its rock in each cell, empty where nobody knows it."""
        self.rock = rock
        self.borrowers, self.lenders, self.chance = borrowers, lenders, np.random.default_rng(SEED)
        self.kind, self.made = kinds_of_crust(lenders)
        rows, cols = np.nonzero(borrowers)
        self.rows, self.cols = rows, cols
        self.lat, self.lon = 90 - (rows + .5) / 10, (cols + .5) / 10 - 180
        self.points = on_sphere(self.lat, self.lon)
        self.moved = wander(self.points, self.chance)

    def kinds(self):
        """The kind of crust of each unmapped cell; its map has long straight edges, so it is read where the cell was moved to."""
        x, y, z = self.moved.T
        rows = np.clip(((90 - np.degrees(np.arctan2(z, np.hypot(x, y)))) * 10).astype(int), 0, ROWS - 1)
        cols = ((np.degrees(np.arctan2(y, x)) + 180) * 10).astype(int) % COLS
        return np.where(self.made[rows, cols] > 0, self.kind[rows, cols], self.kind[self.rows, self.cols])

    def numbers(self):
        """(which piece each cell is in, the middles of the pieces)"""
        points = self.points
        middles, left = [], self.chance.permutation(len(points))
        for i in left:                                                       # middles at least a piece apart
            if all(np.linalg.norm(points[i] - points[m]) > PIECE_KM for m in middles):
                middles.append(i)
        nearest, best = np.zeros(len(points), int), np.full(len(points), np.inf)
        for number, m in enumerate(middles):
            away = np.linalg.norm(self.moved - points[m], axis=1)
            nearest[away < best] = number; best = np.minimum(best, away)
        return nearest, middles

    def edges(self, number):
        """(latitude, longitude, rock, piece) of the mapped cells round the unmapped land, each with the piece it borders on."""
        rows, cols = np.nonzero((self.rock != "") & ~self.borrowers)
        lat, lon = 90 - (rows + .5) / 10, (cols + .5) / 10 - 180
        away, nearest = cKDTree(on_sphere(self.lat, self.lon)).query(on_sphere(lat, lon), distance_upper_bound=EDGE_KM)
        near = np.isfinite(away)
        return lat[near], lon[near], self.rock[rows[near], cols[near]], number[nearest[near]]

    def _copy(self, lat, lon, middle, turn, row, col):
        """The cells of the lender that these places copy: as far from its middle, and turned."""
        east, north = self._flat(lat, lon, self.lat[middle], self.lon[middle])
        east, north = east * np.cos(turn) - north * np.sin(turn), east * np.sin(turn) + north * np.cos(turn)
        r = np.clip(np.round(row - north / CELL_KM).astype(int), 0, ROWS - 1)
        narrow = np.maximum(.1, np.cos(np.radians(90 - (r + .5) / 10)))
        return r, np.round(col + east / CELL_KM / narrow).astype(int) % COLS

    @staticmethod
    def _flat(lat, lon, lat0, lon0):
        """Kilometres east and north of a middle, true near the poles too."""
        a, b, o = np.radians(lat), np.radians(lat0), np.radians(lon - lon0)
        cosine = np.clip(np.sin(a) * np.sin(b) + np.cos(a) * np.cos(b) * np.cos(o), -1, 1)
        far = np.arccos(cosine); stretch = 6371 * np.where(far > 1e-9, far / np.maximum(np.sin(far), 1e-9), 1)
        return stretch * np.cos(a) * np.sin(o), stretch * (np.cos(b) * np.sin(a) - np.sin(b) * np.cos(a) * np.cos(o))

    def lend(self):
        """For each cell of the grid the cell it borrows from, -1 where it borrows nothing."""
        number, middles = self.numbers()
        kind = self.kinds()
        edge_lat, edge_lon, edge_rock, edge_piece = self.edges(number)
        result = np.full((ROWS, COLS), -1, np.int32)
        for of in np.unique(kind):
            fits = self.lenders & (self.kind == of if of % 1000 != 999 else self.made == of // 1000)
            if not fits.any():
                fits = self.lenders
            fit_rows, fit_cols = np.nonzero(fits)
            weight = np.cos(np.radians(90 - (fit_rows + .5) / 10)); weight /= weight.sum()
            near_row, near_col = distance_transform_edt(~fits, return_distances=False, return_indices=True)
            mine = kind == of
            for piece in np.unique(number[mine]):
                cells = np.flatnonzero(mine & (number == piece)); best = (-1, None)
                edge = np.flatnonzero(edge_piece == piece)
                edge = edge if len(edge) < 400 else self.chance.choice(edge, 400, replace=False)
                sample = cells if len(cells) < 400 else self.chance.choice(cells, 400, replace=False)
                for at in self.chance.choice(len(fit_rows), TRIES, p=weight):
                    turn = self.chance.uniform(0, 2 * np.pi)
                    copy = lambda lat, lon: self._copy(lat, lon, middles[piece], turn, fit_rows[at], fit_cols[at])
                    good = fits[copy(self.lat[sample], self.lon[sample])].mean()
                    if len(edge):
                        good += EDGE_WEIGHT * (self.rock[copy(edge_lat[edge], edge_lon[edge])] == edge_rock[edge]).mean()
                    if good > best[0]:
                        best = good, (turn, fit_rows[at], fit_cols[at])
                r, c = self._copy(self.lat[cells], self.lon[cells], middles[piece], *best[1])
                r, c = near_row[r, c], near_col[r, c]                        # what would fall in the sea or on other crust takes the nearest of its kind
                result[self.rows[cells], self.cols[cells]] = r * COLS + c
        return result


def main():
    layers = Layers()
    mapped = (layers.land.area > 0) & (layers.rock_class != "") & ~layers.unmapped & ~np.isin(layers.land.country, [layers.land.codes.index(c) for c in ICE_LANDS])
    result = Pieces(layers.unmapped, mapped, layers.rock_class).lend()
    np.save(BORROWED, result)
    print(f"{(result >= 0).sum():,} cells borrow the rock of {len(np.unique(result)) - 1:,} others")


if __name__ == "__main__":
    main()
