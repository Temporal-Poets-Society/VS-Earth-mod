"""The land cells as one list, and what every rule asks of them: what lies near a place, and the mean of the ground round each cell."""
import numpy as np
from scipy.ndimage import gaussian_filter1d

from layers import CELL_KM, COLS, ROWS

DEGREE_KM = 111
TOUCH_KM = 4                       # a cell's ground counts as this near when its middle lies at most this much farther
SHORE_KM = 16                      # a place on the shore or on an islet may fall in this grid's sea: then it marks the nearest land within this


class LandCells:
    def __init__(self, layers):
        area = layers.land.area.ravel()
        self.cell = np.flatnonzero(area > 0)
        self.area = area[self.cell]
        self.total = self.area.sum()
        self.lat, self.lon = 90 - (self.cell // COLS + .5) / 10, (self.cell % COLS + .5) / 10 - 180
        self.country = layers.land.country.ravel()[self.cell]
        self.codes = layers.land.codes
        self._number = np.full(ROWS * COLS, -1)
        self._number[self.cell] = np.arange(len(self.cell))

    def __len__(self):
        return len(self.cell)

    def of(self, grid):
        """The land cells' values of a whole grid."""
        return np.asarray(grid).ravel()[self.cell]

    def on_grid(self, values, sea=0):
        grid = np.full(ROWS * COLS, sea, np.asarray(values).dtype)
        grid[self.cell] = values
        return grid.reshape(ROWS, COLS)

    def share(self, marked):
        """The share of all land these cells hold."""
        return self.area[marked].sum() / self.total

    def within(self, place, kilometres):
        """Land cells whose middle lies within this distance of a place."""
        row, col = int((90 - place["lat"]) * 10), int((place["lon"] + 180) * 10)
        narrow = np.cos(np.radians(place["lat"]))
        across, down = min(COLS // 2 - 1, int(kilometres / CELL_KM / max(1e-6, narrow)) + 1), int(kilometres / CELL_KM) + 1
        rows, cols = np.meshgrid(np.arange(max(0, row - down), min(ROWS, row + down + 1)), np.arange(col - across, col + across + 1) % COLS, indexing="ij")
        near = self._number[(rows * COLS + cols).ravel()]
        near = near[near >= 0]
        return near[self._away(near, place) <= kilometres]

    def _away(self, cells, place):
        """Kilometres from a place to the middle of each of these cells."""
        east = (self.lon[cells] - place["lon"] + 180) % 360 - 180
        return np.hypot((self.lat[cells] - place["lat"]) * DEGREE_KM, east * DEGREE_KM * np.cos(np.radians(place["lat"])))

    def nearest(self, place, kilometres):
        """The land cell nearest to a place, in a list: empty when none lies this near."""
        near = self.within(place, kilometres)
        return near[[self._away(near, place).argmin()]] if len(near) else near

    def touched(self, place, kilometres=12):
        """Land cells whose ground lies this near a place."""
        return self.within(place, kilometres + TOUCH_KM)

    def near_marked(self, marked, places, kilometres=12):
        """Which of these places have marked ground this near."""
        return np.array([marked[self.touched(p, kilometres)].any() for p in places], bool)

    def circles(self, places, radius_of):
        """The ground round these places, each as wide as radius_of says; one too small to reach the middle of a cell marks the nearest."""
        marked = np.zeros(len(self), bool)
        for p in places:
            inside = self.within(p, radius_of(p))
            marked[inside if len(inside) else self.nearest(p, SHORE_KM)] = True
        return marked

    def smooth(self, values, kilometres):
        """Sum of a value round each cell, weighted by a bell of this width; the sea counts as nothing."""
        width = kilometres / CELL_KM
        grid = gaussian_filter1d(self.on_grid(np.asarray(values, float)), width, axis=0, mode="constant")
        for row in range(0, ROWS, 25):                     # a degree of longitude shrinks with latitude
            narrow = max(.08, np.cos(np.radians(90 - (row + 12.5) / 10)))
            grid[row:row + 25] = gaussian_filter1d(grid[row:row + 25], width / narrow, axis=1, mode="wrap")
        return self.of(grid)

    def mean_round(self, values, kilometres):
        """Mean of a value over the land round each cell."""
        return self.smooth(values, kilometres) / np.maximum(self.smooth(np.ones(len(self)), kilometres), 1e-3)


def kilometres_between(some, others):
    """Distance of each of some places from each of others."""
    a, b = (np.radians([[p["lat"], p["lon"]] for p in places]) for places in (some, others))
    cosine = np.sin(a[:, :1]) * np.sin(b[None, :, 0]) + np.cos(a[:, :1]) * np.cos(b[None, :, 0]) * np.cos(a[:, 1:] - b[None, :, 1])
    return 6371 * np.arccos(np.clip(cosine, -1, 1))
