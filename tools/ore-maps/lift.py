"""Lift: how many times likelier than chance a bit of land holds an ore.

A kind of rock is worth what it has shown nearby: the named places of the ore on it, against its area there and against how well
known the region is. Far from any place it is worth what it has shown worldwide. For tin a wide region that has shown less speaks against it (likely_ground.py, doubted).
"""
from functools import cached_property

import numpy as np
from scipy.ndimage import distance_transform_edt, gaussian_filter1d

from layers import CELL_KM, COLS, ROWS
from known_places import trust

FAME_LEAST = 30                    # cells of land; keeps a lone islet with one place from being the best-known land of all
REACH_KM = 150                     # how far a place speaks for rock of its kind: the width of a bell
WORLDWIDE = .1                     # weight of the worldwide rate beside what the ground within reach shows
FAME_KM = 500                      # how well known a region is, is told by the places of all ores within this
REGION_KM = 500                    # the wide region: as far as it is told how well known a region is
REGION_DOUBT = 3                   # one great place (size 3), found or missing, is not enough for a region to speak: this many are added to both sides
SILENT, SPEAKS = .5, .75            # a region searched half as well as the mean says nothing by what it lacks, from three quarters on it speaks fully
HAS_IT = 6                         # up to two great places (size 3) a wide region is still poor in the ore; with twice that it has the ore, and nothing speaks against its rock
LEAST_FAME = .25                   # no region counts as less searched than this many times the mean
ROCK_KM = 10                       # the rock of a place is the rock this near it
LEAST_ROCK = .12                   # a kind that fills less of a cell than this does not speak for it: the world map counts from a tenth, and this leaves its slivers out
LONE_KM = 300                      # places this near make a pattern together, the less the farther they lie
COARSE = 5                         # nearness is worked out on cells this many times wider
COARSE_ROWS, COARSE_COLS = ROWS // COARSE, COLS // COARSE


def spread(grid, kilometres):
    """Sum of a coarse grid round each of its cells, weighted by a bell of this width."""
    width = kilometres / CELL_KM / COARSE
    grid = gaussian_filter1d(grid.astype(np.float64), width, axis=0, mode="constant") * np.sqrt(2 * np.pi) * width
    for row in np.flatnonzero(grid.any(1)):
        narrow = min(COARSE_COLS / 6, width / max(.05, np.cos(np.radians(90 - (row + .5) * COARSE / 10))))
        grid[row] = gaussian_filter1d(grid[row], narrow, mode="wrap") * np.sqrt(2 * np.pi) * narrow
    return grid


class Lift:
    def __init__(self, land, rocks, places):
        """places: every named place of every ore, for how well known each region is."""
        self.land, self.rocks = land, rocks
        coarse = (land.cell // COLS // COARSE) * COARSE_COLS + (land.cell % COLS) // COARSE
        self._used = np.unique(coarse)                     # coarse cells with land
        number = np.full(COARSE_ROWS * COARSE_COLS, -1)
        number[self._used] = np.arange(len(self._used))
        self._coarse, self._of_cell = coarse, number[coarse]
        self._rock_at = {}
        self._fame = self._how_well_known(places)
        self._area_near = self._area_of_kinds_near()
        self._worldwide = WORLDWIDE * 2 * np.pi * (REACH_KM / CELL_KM) ** 2
        self._area_searched = np.asarray(rocks.share.T @ (land.area * self.fame)).ravel()
        self._searched_near = self._area_of_kinds_near(REGION_KM, self.fame)

    @property
    def fame(self):
        """How well known the region of each land cell is, 1 in the mean."""
        return self._fame[self._of_cell]

    def _gather(self, coarse_cells, weights):
        return np.bincount(coarse_cells, weights, COARSE_ROWS * COARSE_COLS).reshape(COARSE_ROWS, COARSE_COLS)

    def _dots(self, places, weights):
        cells = [int((90 - p["lat"]) * 10 / COARSE) * COARSE_COLS + int((p["lon"] + 180) * 10 / COARSE) % COARSE_COLS for p in places]
        return self._gather(cells, weights)

    def _how_well_known(self, places):
        dots = self._dots(places, [trust(p) for p in places])
        fame = spread(dots, FAME_KM).ravel()[self._used] / (spread(self._gather(self._coarse, self.land.area), FAME_KM).ravel()[self._used] + FAME_LEAST)
        area = np.bincount(self._of_cell, self.land.area)
        return np.maximum(fame / ((fame * area).sum() / area.sum()), LEAST_FAME)

    def _area_of_kinds_near(self, kilometres=REACH_KM, weight=1):
        """The land of each kind of rock round each coarse cell."""
        area = self.land.area * weight
        kinds = self.rocks.share.T.tocsr()
        near = np.empty((len(self._used), kinds.shape[0]), np.float32)
        for k in range(kinds.shape[0]):
            row = kinds[k]
            near[:, k] = spread(self._gather(self._coarse[row.indices], row.data * area[row.indices]), kilometres).ravel()[self._used]
        return near

    @cached_property
    def _corners(self):
        """For every land cell the four coarse cells round it and their weights; a corner without land stands for its nearest with land."""
        number = np.full(COARSE_ROWS * COARSE_COLS, -1)
        number[self._used] = np.arange(len(self._used))
        number = number.reshape(COARSE_ROWS, COARSE_COLS)
        number = number[tuple(distance_transform_edt(number < 0, return_distances=False, return_indices=True))]
        down, across = (self.land.cell // COLS + .5) / COARSE - .5, (self.land.cell % COLS + .5) / COARSE - .5
        row, col = np.floor(down).astype(int), np.floor(across).astype(int)
        a, b = down - row, across - col
        at = lambda r, c: number[np.clip(r, 0, COARSE_ROWS - 1), c % COARSE_COLS]
        return (np.stack([at(row, col), at(row, col + 1), at(row + 1, col), at(row + 1, col + 1)]),
                np.stack([(1 - a) * (1 - b), (1 - a) * b, a * (1 - b), a * b]).astype(np.float32))

    def _read_off(self, values, cells):
        """A number per coarse cell, read off smoothly at these land cells."""
        corner, weight = self._corners
        return (values[corner[:, cells]] * weight[:, cells]).sum(0)

    def _rock_at_place(self, place):
        """Share of each kind of rock round a place."""
        key = place["lat"], place["lon"]
        if key not in self._rock_at:
            near = self.land.within(place, ROCK_KM)
            self._rock_at[key] = np.asarray(self.rocks.share[near].mean(0)).ravel() if len(near) else np.zeros(len(self.rocks.kinds))
        return self._rock_at[key]

    def _pull(self, places, kilometres=REACH_KM):
        """How strongly each place speaks at each coarse cell."""
        lat, lon = 90 - (self._used // COARSE_COLS + .5) * COARSE / 10, (self._used % COARSE_COLS + .5) * COARSE / 10 - 180
        a, b = np.radians([p["lat"] for p in places])[:, None], np.radians(lat)[None]
        turn = np.radians([p["lon"] for p in places])[:, None] - np.radians(lon)[None]
        distance = 6371 * np.arccos(np.clip(np.sin(a) * np.sin(b) + np.cos(a) * np.cos(b) * np.cos(turn), -1, 1))
        return np.exp(-distance * distance / 2 / kilometres / kilometres).astype(np.float32)

    def _best_rock(self, ground, value_of, worth_it=lambda k: True):
        """Each cell takes the value of its best kind of rock."""
        best, share = np.zeros(len(self.land), np.float32), self.rocks.share[:, ground.kinds].tocsc()
        for k in range(len(ground.kinds)):
            part = slice(share.indptr[k], share.indptr[k + 1])
            cells = share.indices[part][share.data[part] >= LEAST_ROCK]
            cells = cells[ground.where[k][cells]]
            if len(cells) and worth_it(k):
                best[cells] = np.maximum(best[cells], value_of(k, cells))
        return best

    def _weights_and_rock(self, ground, places):
        weight = np.array([p["size"] * trust(p) for p in places], np.float32)[:, None]
        return weight, np.array([self._rock_at_place(p) for p in places])[:, ground.kinds]

    def _worldwide_worth(self, ground, places):
        """Places for each cell of searched land, for each kind of rock, over the whole world."""
        weight, rock = self._weights_and_rock(ground, places)
        return (weight * rock).sum(0) / np.maximum(self._area_searched[ground.kinds], 1e-6)

    def what_the_region_shows(self, ground, places):
        """How many of an ore's places the wide region has, against what its rocks promise by their worldwide worth: 1 as many or more, under 1 fewer.
        Old granite holds tin in Bohemia and hardly any in Patagonia, though both are searched: the rock's name does not tell them apart, the places do.
        It only speaks against ground, never for it: that is for the places near by (REACH_KM). And it keeps silent where few have searched, and where it plainly has the ore."""
        weight, rock = self._weights_and_rock(ground, places)
        promised = self._searched_near[:, ground.kinds] @ self._worldwide_worth(ground, places)
        shown = self._pull(places, REGION_KM).T @ (weight * rock).sum(1)
        lacks = 1 - np.minimum((shown + REGION_DOUBT) / (promised + REGION_DOUBT), 1)
        searched = np.clip((self._fame - SILENT) / (SPEAKS - SILENT), 0, 1)
        poor = np.clip(2 - shown / HAS_IT, 0, 1)
        return 1 - lacks * searched * poor

    def of(self, ground, places, region=1):
        """The lift of every land cell, from an ore's places and the ground that can hold it. region: what_the_region_shows, or 1 to leave it out."""
        weight, rock = self._weights_and_rock(ground, places)
        far = region * self._fame
        rate = ((self._pull(places).T @ (weight * rock) + self._worldwide * self._worldwide_worth(ground, places) * far[:, None])
                / (self._area_near[:, ground.kinds] + self._worldwide))
        rate /= self._fame[:, None] * weight.sum() / self.land.total
        return self._best_rock(ground, lambda k, cells: self._read_off(rate[:, k], cells), lambda k: rate[:, k].max() >= 1)

    def of_rock_alone(self, ground, places):
        """The lift when the whole world is counted at once, wherever the places lie."""
        weight, _ = self._weights_and_rock(ground, places)
        rate = self._worldwide_worth(ground, places) / (weight.sum() / self.land.total)
        return self._best_rock(ground, lambda k, cells: rate[k])

    def on_cells(self, region):
        """What the region shows, at every land cell."""
        return 1 if np.isscalar(region) else self._read_off(region, np.arange(len(self.land))).astype(np.float32)

    def one_place_is_no_pattern(self, lift, rock_alone, places):
        """One place alone makes nothing near it richer than its rock is worth far from every place; two close together do so fully, and the less the farther they are.
        A place counts 1 where it lies and half at 180 km; the pattern begins above 1 and is full at 1.5."""
        near = spread(self._dots(places, np.ones(len(places))), LONE_KM / 2).ravel()[self._used]          # one place alone gives 1 at most
        pattern = self._read_off(np.clip(near - 1, 0, .5) * 2, np.arange(len(self.land))).astype(np.float32)
        return lift * pattern + np.minimum(lift, rock_alone) * (1 - pattern)
