"""Same geology, searched and unsearched: is a searched country richer only because it was searched?

The rules, the pass marks and how to run it are in README.md beside this file.
"""
import argparse, sys
from pathlib import Path

import numpy as np
from scipy import ndimage

from land_grid import COUNTRIES_IN, add_data_folders, read_atlas_layer, read_land

sys.stdout.reconfigure(encoding="utf-8")

APART_AT_MOST = 0.10               # plan 3.3: "within 10 % on the map"
KINDS_OF_GROUND = 20               # land is sorted by its geology value into this many equal parts
STRIP_CELLS = 10                   # a border strip reaches this many 0.1 degree cells into each country
FEWEST_CELLS = 150                 # cells each strip needs (about 15,000 km2 in mid latitudes)
SEARCH_DIFFERS = 0.30              # borders count where the searched share of the two strips differs by this much
METALS = ["copper", "iron", "tin", "gold", "lead", "zinc", "silver", "nickel", "chromium"]
CONTINENTS = ["North America", "South America", "Europe", "Russia", "Asia", "Africa", "Oceania"]


def kind_of_ground(geology, area):
    """Land sorted by its geology value into equal parts; cells of equal value stay together. -1 at sea."""
    kind = np.full(geology.shape, -1)
    land = area > 0
    levels, index = np.unique(np.round(geology[land], 4), return_inverse=True)
    share = np.bincount(index, weights=area[land]) / area[land].sum()
    middle = np.cumsum(share) - share / 2
    kind[land] = np.minimum(KINDS_OF_GROUND - 1, (middle * KINDS_OF_GROUND).astype(int))[index]
    return kind


def against_like_ground(richness, geology, area):
    """Each cell's richness over the mean of all land with the same kind of ground: 1 where only geology counts."""
    kind = kind_of_ground(geology, area)
    land = kind >= 0
    total = np.bincount(kind[land], weights=(richness * area)[land], minlength=KINDS_OF_GROUND)
    size = np.bincount(kind[land], weights=area[land], minlength=KINDS_OF_GROUND)
    mean = total / np.maximum(size, 1e-12)
    out = np.ones(richness.shape)
    out[land] = np.where(mean[kind[land]] > 0, richness[land] / np.maximum(mean[kind[land]], 1e-12), 1)
    return out


def mean_over(values, area, where):
    return float((values * area)[where].sum() / area[where].sum())


def searched_over_unsearched(relative, searched, area):
    """Searched land's mean over unsearched land's, on like ground."""
    land = area > 0
    return mean_over(relative, area, land & searched) / mean_over(relative, area, land & ~searched)


def by_region(relative, land):
    """Each continent's mean on like ground; Russia apart."""
    result = {}
    for name in CONTINENTS:
        cells = np.isin(land.country, [i for i, c in enumerate(land.codes) if c and land.continent[c] == name])
        if cells.any():
            result[name] = mean_over(relative, land.area, cells)
    return result


def border_strips(searched, land):
    """Strips along both sides of every land border where one side was searched much more: (name, searched side, other side)."""
    boxes, sides = ndimage.find_objects(land.country), {}
    for i in range(1, len(land.codes)):
        if boxes[i - 1] is None:
            continue
        rows, cols = boxes[i - 1]
        box = (slice(max(0, rows.start - STRIP_CELLS), rows.stop + STRIP_CELLS), slice(max(0, cols.start - STRIP_CELLS), cols.stop + STRIP_CELLS))
        near = ndimage.binary_dilation(land.country[box] == i, iterations=STRIP_CELLS)
        for j in np.unique(land.country[box][near]):
            if j not in (0, i):
                r, c = np.nonzero(near & (land.country[box] == j))
                sides[int(j), i] = (r + box[0].start, c + box[1].start)      # j's side of its border with i
    strips = []
    for (i, j), side_i in sides.items():
        if i > j or (j, i) not in sides:
            continue
        side_j = sides[j, i]
        if min(len(side_i[0]), len(side_j[0])) < FEWEST_CELLS:
            continue
        share_i, share_j = (mean_over(searched, land.area, side) for side in (side_i, side_j))
        if abs(share_i - share_j) >= SEARCH_DIFFERS:
            pair = (f"{land.codes[i]} against {land.codes[j]}", side_i, side_j)
            strips.append(pair if share_i > share_j else (f"{land.codes[j]} against {land.codes[i]}", side_j, side_i))
    return strips


def across_borders(relative, strips, area):
    """For each border, the searched side's mean over the other side's, on like ground."""
    return {name: mean_over(relative, area, more) / max(1e-9, mean_over(relative, area, less)) for name, more, less in strips}


def measure(richness, geology, searched, strips, land):
    """The three comparisons, each 1 when searching makes no difference. Borders: the middle one of them all."""
    relative = against_like_ground(np.nan_to_num(richness), np.nan_to_num(geology), land.area)
    borders = across_borders(relative, strips, land.area)
    return {"searched": searched_over_unsearched(relative, searched, land.area), "regions": by_region(relative, land),
            "borders": borders, "middle_border": float(np.median(list(borders.values()))) if borders else 1.0}


def verdict(result):
    def apart(value):
        return abs(value - 1) > APART_AT_MOST
    failed = ["searched land"] if apart(result["searched"]) else []
    failed += [name for name, value in result["regions"].items() if apart(value)]
    failed += ["borders"] if apart(result["middle_border"]) else []
    return "fails: " + ", ".join(failed) if failed else "pass"


def main():
    ask = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ask.add_argument("--richness", default="ore-game-", help="atlas layers to check, before the metal's name")
    ask.add_argument("--geology", default="ore-host-", help="atlas layers of the geology alone")
    add_data_folders(ask)
    a = ask.parse_args()
    land = read_land(a.raw / COUNTRIES_IN)
    searched = np.max([read_atlas_layer(a.atlas, "ore-records-" + m) for m in METALS], axis=0) > 0
    print(f"searched: {mean_over(searched, land.area, land.area > 0):.0%} of land (a record of any of {len(METALS)} metals near)")
    strips, all_pass = border_strips(searched, land), True
    for metal in METALS:
        result = measure(read_atlas_layer(a.atlas, a.richness + metal), read_atlas_layer(a.atlas, a.geology + metal), searched, strips, land)
        word = verdict(result)
        all_pass &= word == "pass"
        regions = ", ".join(f"{n} {v:.2f}" for n, v in result["regions"].items())
        print(f"{metal}\n    searched over unsearched {result['searched']:.2f}; {regions}\n"
              f"    {len(result['borders'])} borders, the middle one {result['middle_border']:.2f}\n    {word}")
    return 0 if all_pass else 1


if __name__ == "__main__":
    sys.exit(main())
