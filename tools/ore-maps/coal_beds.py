"""Beds that could hold coal, and how much coal each kind of them has shown.

A kind is an age and what a national map says of the bed: coal named, laid down on land or in lakes, or neither.
"""
import collections, re

import numpy as np
from scipy.ndimage import gaussian_filter1d

from layers import CELL_KM, COLS, ROWS, cell_of

REACH_KM = 150                     # how far a known field speaks for beds of its kind: the width of a bell
WORLDWIDE = .1                     # weight of a kind's worldwide rate beside what the ground within reach shows
LOOSE_COVER = 2.6                  # million years; ground younger than this hides the rock below, so the world map is asked instead
TOO_LONG = 200                     # a unit of more million years than this tells no age
OLDEST = 420                       # no land plants before, no coal
FIELD_KM = (8, 15)                 # the beds of a field are read this far round its middle, at least and at most

AGES = {"Early Carboniferous": (359, 323), "Late Carboniferous": (323, 299), "Permian": (299, 252), "Triassic": (252, 201), "Early Jurassic": (201, 174),
        "Later Jurassic": (174, 145), "Early Cretaceous": (145, 100), "Late Cretaceous": (100, 66), "Paleocene-Eocene": (66, 34), "Oligocene": (34, 23),
        "Miocene": (23, 5.3), "Pliocene": (5.3, 2.6), "Quaternary": (2.6, 0)}
COAL = re.compile(r"\bcoal|lignit|steinkohl|braunkohl|houill|carb[oó]n\b|hulla|westphal|stephan|brown.?coal", re.I)
ONLAND = re.compile(r"continental|fluvi|lacustr|limnic|freshwater|fresh.water|brackish|alluvi|terrestr|delta|paral|swamp|peat|molasse|lake|river|torf|s[uü]sswasser", re.I)
CLASTIC = re.compile(r"sand|silt|clay|mud|shale|marl|coal|lignit|conglomerat|gravel|clastic|molasse|flysch|argil|gr[eè]s|arenisc|lutit|arcill", re.I)
SEDIMENT = re.compile(r"sediment|sandstone|siltstone|claystone|mudstone|shale|marl|conglomerat|clastic|limestone|coal|lignit|molasse|flysch|sand\b|clay", re.I)
MOLTEN = re.compile(r"volcan|basalt|andesit|granit|ophiolit|gneiss|schist|intrusi|gabbro|rhyolit|tuff", re.I)


def smooth(grid, kilometres):
    """Mean of a grid round each cell, weighted by a bell of this width."""
    grid = gaussian_filter1d(grid.astype(np.float32), kilometres / CELL_KM, axis=0, mode="constant")
    for row in np.flatnonzero(grid.any(1)):
        narrow = max(.05, np.cos(np.radians(90 - (row + .5) / 10)))
        grid[row] = gaussian_filter1d(grid[row], min(400, kilometres / CELL_KM / narrow), mode="wrap", truncate=3)
    return grid


def is_sediment(unit):
    if "sediment" in f"{unit['type']} {unit['class']}".lower():
        return unit["type"] != "carbonate" or bool(CLASTIC.search(unit["text"]))
    return bool(SEDIMENT.search(unit["text"])) and not MOLTEN.search(unit["text"])


def tells_no_rock(unit):
    return not unit["type"] and not unit["class"] and "undifferentiated" in unit["text"]


def ages_of(oldest, youngest):
    """The ages a unit spans, each with a third of itself or of the unit."""
    if oldest is None or oldest > OLDEST or oldest - (youngest or 0) > TOO_LONG:
        return []
    youngest = youngest or 0
    return [age for age, (start, end) in AGES.items()
            if min(oldest, start) - max(youngest, end) >= min(start - end, max(oldest - youngest, .01)) / 3]


class CoalBeds:
    def __init__(self, layers, land):
        self.layers, self.land = layers, land
        self.kinds = self._kinds()                         # {(age, what the map says): grid}

    def _cells_of(self, units):
        cell, unit, _ = self.layers.national_units
        marked = np.zeros(ROWS * COLS, bool)
        marked[cell[np.isin(unit, units)]] = True
        return marked.reshape(ROWS, COLS) & (self.layers.land.area > 0)

    def _kinds(self):
        told, untold, dated, kinds = collections.defaultdict(list), collections.defaultdict(list), [], {}
        for code, unit in self.layers.national_units[2].items():
            oldest, youngest = unit["oldest"], unit["youngest"]
            if oldest is None or oldest <= LOOSE_COVER:
                continue
            if oldest - (youngest or 0) <= TOO_LONG:
                dated.append(code)
            if is_sediment(unit):
                bed = "coal named" if COAL.search(unit["text"]) else "land or lake" if ONLAND.search(unit["text"]) else "other"
                for age in ages_of(oldest, youngest):
                    told[age, bed].append(code)
            elif tells_no_rock(unit):
                for age in ages_of(oldest, youngest):
                    untold[age].append(code)

        def add(age, bed, cells):
            if age != "Quaternary":
                kinds[age, bed] = kinds[age, bed] | cells if (age, bed) in kinds else cells
        for (age, bed), units in told.items():
            add(age, bed, self._cells_of(units))
        beds_or_loose = self.layers.world("rock-litho-30s", "Unconsolidated", "Siliciclastic", "Mixed sed") & (self.layers.land.area > 0)
        for age, units in untold.items():                  # the national map tells the age, the world map that it is beds
            add(age, "other", self._cells_of(units) & beds_or_loose)
        open_ground = beds_or_loose & ~self._cells_of(dated)
        for era in ("Cenozoic", "Mesozoic-Cenozoic", "Mesozoic", "Paleozoic-Mesozoic"):
            add(era, "world map", open_ground & self.layers.world("rock-era", era))
        return kinds

    def possible(self):
        return np.any(list(self.kinds.values()), 0)

    def rate(self, fields):
        """Known fields for the area of each cell's best kind of bed nearby. Far from any field a kind is worth its worldwide rate."""
        area, best = self.layers.land.area, np.zeros((ROWS, COLS), np.float32)
        least, most = FIELD_KM
        ground = [self.land.circles([p], lambda p: max(least, min(p["radius"], most))) for p in fields]
        weight = WORLDWIDE * float(np.percentile(smooth(area, REACH_KM)[area > 0], 90))
        for bed in self.kinds.values():
            dots, on_land = np.zeros((ROWS, COLS)), self.land.of(bed)
            for p, cells in zip(fields, ground):
                if cells.any():
                    dots[cell_of(p["lat"], p["lon"])] += on_land[cells].mean()
            worldwide = dots.sum() / max(area[bed].sum(), 1e-9) / 1.05
            rate = (smooth(dots, REACH_KM) + weight * worldwide) / (smooth(bed * area, REACH_KM) + weight)
            best = np.where(bed, np.maximum(best, rate), best)
        return best
