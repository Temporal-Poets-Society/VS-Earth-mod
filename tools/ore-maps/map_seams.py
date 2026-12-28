"""Where source maps show instead of ground: edges that run dead straight or stop at a country's border, and what is done about them."""
import math
from functools import cached_property

import numpy as np
from scipy.ndimage import distance_transform_edt, label

from layers import CELL_KM, COLS, ROWS

STRAIGHT_KM = 150                  # no edge in nature runs dead straight for so long; it is where two source maps meet
BLEND_KM = 40                      # there the two maps' values pass into each other over about this far
BORDER_KM = 120                    # and over this far at a country's border: two surveys named the same ground differently, not only drew it apart
STRETCH_CELLS = 20                 # a stretch is one border inside a block of this many cells
LEAST_CELLS = 12                   # with fewer cells a stretch is not judged
STEP = .7                          # a level stops at a border when this share of the stretch has it on one side only
OFF_CELLS = 3                      # cells off the border where the two sides are compared; nearer, an edge only pushed aside would pass
WAVE_KM = 15                       # the waves of a limit drawn anew are about this long
FENCED = .5                        # a patch with this much of its outline along borders or straight lines has the shape of a map, not of the ground
FENCED_KM2 = 3000                  # smaller ones show no shape
FENCE_CELLS = 3                    # an outline this near a border runs along it


def straight_edges(levels_on_grid):
    """Inland edges of marked ground that run dead straight too far: a grid of the cells along them, and (direction, degree, start, km) of each.
    levels_on_grid: 1 marked, 0 other land, -1 sea."""
    along, runs = np.zeros((ROWS, COLS), bool), []
    for north_south, levels, mark in ((False, levels_on_grid, along), (True, levels_on_grid.T, along.T)):
        edge = np.where((levels[1:] != levels[:-1]) & (levels[1:] >= 0) & (levels[:-1] >= 0), np.where(levels[1:] > levels[:-1], 1, 2), 0)
        for line in np.flatnonzero((edge > 0).sum(1) >= STRAIGHT_KM // CELL_KM):
            starts = np.flatnonzero(np.diff(np.r_[0, edge[line]]))
            for start, end in zip(starts, np.r_[starts[1:], len(edge[line])]):
                km = (end - start) * CELL_KM * (1 if north_south else math.cos(math.radians(90 - (line + 1) / 10)))
                if edge[line][start] and km >= STRAIGHT_KM:
                    mark[line:line + 2, start:end] = True
                    runs.append(("lon", (line + 1) / 10 - 180, 90 - start / 10, km) if north_south else ("lat", 90 - (line + 1) / 10, start / 10 - 180, km))
    return along, runs


class BorderStretches:
    """Every border cut into stretches, with the cells compared on both sides of each."""

    def __init__(self, country, off=OFF_CELLS):
        """country: a grid of country numbers, -1 at sea."""
        found = []
        for down, across in ((0, 1), (1, 0)):
            for sign in (1, -1):
                beside = np.roll(country, (sign * down, sign * across), (0, 1))
                row, col = np.nonzero((country >= 0) & (beside >= 0) & (country < beside))
                here = ((row + sign * down * off) % ROWS) * COLS + (col + sign * across * off) % COLS
                there = ((row - sign * down * (off + 1)) % ROWS) * COLS + (col - sign * across * (off + 1)) % COLS
                inside = (country.ravel()[here] == country[row, col]) & (country.ravel()[there] == beside[row, col])
                found.append(np.c_[country[row, col], beside[row, col], row // STRETCH_CELLS, col // STRETCH_CELLS, here, there][inside])
        found = np.concatenate(found)
        self.names, number = np.unique(found[:, :4], axis=0, return_inverse=True)
        number = number.ravel()
        self.cells = np.bincount(number)
        judged = self.cells[number] >= LEAST_CELLS
        self.number, self.here, self.there = number[judged], found[judged, 4], found[judged, 5]

    @property
    def judged(self):
        return (self.cells >= LEAST_CELLS).sum()

    def stepped(self, marked_on_grid):
        """The stretches where marked ground stops at the border."""
        a, b = marked_on_grid.ravel()[self.here], marked_on_grid.ravel()[self.there]
        size = np.maximum(np.bincount(self.number, minlength=len(self.names)), 1)
        one, other = (np.bincount(self.number, side, len(self.names)) / size for side in (a & ~b, b & ~a))
        return np.flatnonzero(np.maximum(one, other) >= STEP)

    def along(self, marked_on_grid):
        """A grid of the cells compared along those stretches, and how many stretches there are."""
        bad = self.stepped(marked_on_grid)
        cells, grid = np.isin(self.number, bad), np.zeros(ROWS * COLS, bool)
        grid[self.here[cells]] = grid[self.there[cells]] = True
        return grid.reshape(ROWS, COLS), len(bad)


class MapSeams:
    def __init__(self, land):
        self.land = land
        self.country = land.on_grid(land.country.astype(np.int64), -1)
        self.borders = BorderStretches(self.country)

    def straight(self, marked):
        return straight_edges(self.land.on_grid(marked.astype(np.int8), -1))

    def seams(self, marked):
        """Both kinds of seam the marked ground shows: (cells along it, kilometres over which its two sides are joined)."""
        along, runs = self.straight(marked)
        stepped, stretches = self.borders.along(self.land.on_grid(marked, False))
        return [(grid, km) for grid, found, km in ((along, len(runs), BLEND_KM), (stepped, stretches, BORDER_KM)) if found]

    @cached_property
    def _waves(self):
        noise = self.land.smooth(np.random.default_rng(11).standard_normal(len(self.land)), WAVE_KM)
        return .5 + .35 * np.clip(noise / noise.std() / 1.5, -1, 1)

    def wavy_where_straight(self, marked):
        """Where two source maps end ground in a straight line or at a border, its true limit is unknown: it is drawn wavy, within some tens of kilometres."""
        for _ in range(6):                                 # a mended seam can leave a shorter one
            found = self.seams(marked)
            if not found:
                break
            for along, km in found:
                near = self.land.smooth(self.land.of(along), km / 2) > .02
                marked = np.where(near, self.land.mean_round(marked, km / 2) > self._waves, marked)
        return marked

    def blended(self, lift, marked):
        """Near a seam of the marked ground each cell takes the mean lift of the ground round it, less the farther it lies from the seam."""
        for along, km in self.seams(marked):
            near = np.clip(self.land.smooth(self.land.of(along), km) * 6, 0, 1)
            lift = lift * (1 - near) + near * self.land.mean_round(lift, km)
        return lift

    @cached_property
    def _beside_border(self):
        country, border = self.country, np.zeros((ROWS, COLS), bool)
        across = (country[:, 1:] != country[:, :-1]) & (country[:, 1:] >= 0) & (country[:, :-1] >= 0)
        down = (country[1:] != country[:-1]) & (country[1:] >= 0) & (country[:-1] >= 0)
        border[:, 1:] |= across; border[:, :-1] |= across; border[1:] |= down; border[:-1] |= down
        return distance_transform_edt(~border) <= FENCE_CELLS

    def fenced_by_maps(self, marked, known):
        """Patches whose outline runs mostly along borders or dead straight, with no known place inside: the shape of a source map."""
        grid = self.land.on_grid(marked.astype(np.int8) + 1)
        patch, patches = label(grid == 2)
        bare = grid == 1
        edge = (grid == 2) & (np.roll(bare, 1, 0) | np.roll(bare, -1, 0) | np.roll(bare, 1, 1) | np.roll(bare, -1, 1))
        fence, here = self._beside_border | self.straight(marked)[0], self.land.of(patch)
        outline = np.maximum(np.bincount(patch[edge], minlength=patches + 1), 1)
        fenced = np.bincount(patch[edge & fence], minlength=patches + 1) / outline
        drop = ((np.bincount(here, self.land.area, patches + 1) * CELL_KM ** 2 >= FENCED_KM2) & (fenced >= FENCED)
                & (np.bincount(here, known, patches + 1) == 0))
        drop[0] = False                                    # 0 is the ground that is not marked
        return drop[here]
