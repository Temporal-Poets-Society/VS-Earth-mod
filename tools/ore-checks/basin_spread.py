"""Spread: is a basin's ore kept to the basin, and is a metal's rich land a small part of the world?

The rules, the pass marks and how to run it are in README.md beside this file.
"""
import argparse, sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

from land_grid import COLS, COUNTRIES_IN, ROWS, add_data_folders, read_areas, read_atlas_layer, read_land

sys.stdout.reconfigure(encoding="utf-8")

SPREAD_AT_MOST = 1.25              # plan 3.3: "at most 1.25 times the mapped area"
RAISED = 2.0                       # ground is raised where its rate is at least this many times the land's mean
FILLED_AT_LEAST = 0.5              # share of a basin that must be raised, or the map does not show the basin at all
SPILL_KM = 200                     # raised ground this near a basin counts as its spread
SMALLEST_KM2 = 2500                # below this a basin is too small for 0.1 degree cells: listed, not judged
CELL_KM = 11.13
ORES = {"coal": "C_coal", "salt": "NaCl", "potash": "K"}


def outline_cells(areas):
    """The cells whose middle lies in a mapped area, or that its outline crosses."""
    image = Image.new("1", (COLS, ROWS))
    draw = ImageDraw.Draw(image)
    for area in areas:
        g = area["geometry"]
        for polygon in g["coordinates"] if g["type"] == "MultiPolygon" else [g["coordinates"]]:
            draw.polygon([((x + 180) * 10, (90 - y) * 10) for x, y in polygon[0]], fill=1, outline=1)
    return np.asarray(image)


def basins_of(areas):
    """Areas whose cells touch are one basin, named after its largest member."""
    cells = outline_cells(areas)
    label, _ = ndimage.label(cells, structure=np.ones((3, 3)))
    names = {}
    for area in areas:
        own = outline_cells([area])
        if own.any():
            number = int(np.bincount(label[own]).argmax())
            if number not in names or own.sum() > names[number][0]:
                names[number] = (int(own.sum()), area["name"])
    return label, {n: name for n, (_, name) in names.items()}


def nearest_basin(label):
    """For every cell, the nearest basin's number, or 0 beyond SPILL_KM. East-west distances shrink with latitude, so land is
    taken in bands of ten degrees, each with its own."""
    near = np.zeros(label.shape, int)
    band = 100
    for top in range(0, ROWS, band):
        reach = int(SPILL_KM / CELL_KM) + 1
        rows = slice(max(0, top - reach), min(ROWS, top + band + reach))
        part = label[rows]
        if not part.any():
            continue
        across = CELL_KM * max(0.05, np.cos(np.radians(90 - (top + band / 2) / 10)))
        far, (r, c) = ndimage.distance_transform_edt(part == 0, sampling=(CELL_KM, across), return_indices=True)
        found = np.where(far <= SPILL_KM, part[r, c], 0)
        near[top:top + band] = found[top - rows.start:top - rows.start + band]
    return near


def measure(richness, areas, land):
    """Per basin: its size, the raised ground in and around it over that size, and the share of it that is raised."""
    richness = np.nan_to_num(richness)
    ground = land.area > 0
    km2 = land.area * CELL_KM ** 2
    raised = ground & (richness >= RAISED * (richness * land.area).sum() / land.area.sum())
    label, names = basins_of(areas)
    near, count = nearest_basin(label), max(names) + 1
    size = np.bincount(label[ground], weights=km2[ground], minlength=count)
    all_raised = np.bincount(near[raised], weights=km2[raised], minlength=count)
    own_raised = np.bincount(label[raised], weights=km2[raised], minlength=count)
    basins = {names[n]: {"km2": float(size[n]), "spread": float(all_raised[n] / size[n]), "filled": float(own_raised[n] / size[n])}
              for n in names if size[n] > 0}
    return {"basins": basins, "raised_share": float(land.area[raised].sum() / land.area.sum())}


def verdict(basin):
    if basin["km2"] < SMALLEST_KM2:
        return "too small to judge"
    failed = []
    if basin["spread"] > SPREAD_AT_MOST:
        failed.append("spreads out of its basin")
    if basin["filled"] < FILLED_AT_LEAST:
        failed.append("basin not shown")
    return "fails: " + ", ".join(failed) if failed else "pass"


def main():
    ask = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ask.add_argument("--richness", default="ore-game-", help="atlas layers to check, before the ore's name")
    ask.add_argument("--all", action="store_true", help="name every basin, not only the ten worst")
    add_data_folders(ask)
    a = ask.parse_args()
    land, areas, all_pass = read_land(a.raw / COUNTRIES_IN), read_areas(), True
    for ore, code in ORES.items():
        result = measure(read_atlas_layer(a.atlas, a.richness + ore), [x for x in areas if x["layer"] == code], land)
        words = {name: verdict(b) for name, b in result["basins"].items()}
        judged = [n for n in words if words[n] != "too small to judge"]
        failed = [n for n in judged if words[n] != "pass"]
        all_pass &= not failed
        print(f"{ore}: {len(judged)} basins judged, {len(failed)} fail, {len(words) - len(judged)} too small; "
              f"raised ground is {result['raised_share']:.0%} of land")
        worst = sorted(judged, key=lambda n: -result["basins"][n]["spread"])
        for name in worst if a.all else worst[:10]:
            b = result["basins"][name]
            print(f"    {name}: {b['km2']:,.0f} km2, raised ground {b['spread']:.2f} times that, {b['filled']:.0%} of the basin raised: {words[name]}")
    return 0 if all_pass else 1


if __name__ == "__main__":
    sys.exit(main())
