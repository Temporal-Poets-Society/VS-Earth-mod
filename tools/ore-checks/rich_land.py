"""Rich land: is a deposit type's rich land a small part of the world, and are its great districts inside it?

The rules, the pass marks and how to run it are in README.md beside this file.
"""
import argparse, json, math, sys
from pathlib import Path

import numpy as np

from deposit_score import TYPES, cells_of, deposits_of_type
from land_grid import COLS, COUNTRIES_IN, ROWS, add_data_folders, read_atlas_layer, read_catalogue, read_land

sys.stdout.reconfigure(encoding="utf-8")

RAISED = 2.0                       # rich land: the rate is at least this many times the land's mean
RICH_AT_MOST = 0.20                # plan 3.3: "raised ground at most a fifth of land"
DISTRICTS = 10                     # plan 3.3: "the ten named districts inside it"
APART_KM = 300                     # two great deposits nearer than this are one district
NEAR_KM = 25                       # a district is inside when rich land lies this near
CELL_KM = 11.13


def great_districts(deposits):
    """The ten largest known deposits of the type that lie well apart. They come from the catalogue, so nobody picks them."""
    chosen = []
    for d in sorted(deposits, key=lambda d: -d["mt"]):
        if all(kilometres(d, c) > APART_KM for c in chosen):
            chosen.append(d)
        if len(chosen) == DISTRICTS:
            break
    return chosen


def kilometres(a, b):
    la, lb, lon = math.radians(a["lat"]), math.radians(b["lat"]), math.radians(a["lon"] - b["lon"])
    return 6371 * math.acos(max(-1, min(1, math.sin(la) * math.sin(lb) + math.cos(la) * math.cos(lb) * math.cos(lon))))


def rich_land(richness, area):
    return (area > 0) & (richness >= RAISED * (richness * area).sum() / area.sum())


def is_near(rich, deposit, land):
    """Whether rich land lies within NEAR_KM of a deposit."""
    for row, col, _ in cells_of([deposit], land):
        down = int(NEAR_KM / CELL_KM)
        across = int(NEAR_KM / CELL_KM / max(0.05, math.cos(math.radians(deposit["lat"]))))
        return bool(rich[max(0, row - down):min(ROWS, row + down + 1), np.arange(col - across, col + across + 1) % COLS].any())
    return False


def measure(richness, deposits, land):
    rich = rich_land(np.nan_to_num(richness), land.area)
    districts = great_districts(deposits)
    return {"share": float(land.area[rich].sum() / land.area.sum()), "districts": len(districts),
            "missed": [d["name"] for d in districts if not is_near(rich, d, land)]}


def verdict(result):
    failed = [f"rich land is {result['share']:.0%}"] if result["share"] > RICH_AT_MOST else []
    failed += ["misses " + ", ".join(result["missed"])] if result["missed"] else []
    return "fails: " + "; ".join(failed) if failed else "pass"


def main():
    ask = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ask.add_argument("--maps", type=Path, help=".npz with one 1800 x 3600 array per type id; else today's host-rock maps")
    add_data_folders(ask)
    a = ask.parse_args()
    land, deposits, all_pass = read_land(a.raw / COUNTRIES_IN), read_catalogue(), True
    maps = np.load(a.maps) if a.maps else None
    for kind in json.loads(TYPES.read_text(encoding="utf8"))["types"]:
        if maps is not None and kind["id"] not in maps:
            print(f"{kind['name']}\n    no map")
            all_pass = False
            continue
        richness = maps[kind["id"]] if maps is not None else read_atlas_layer(a.atlas, "ore-host-" + kind["host"])
        result = measure(richness, deposits_of_type(kind, deposits), land)
        all_pass &= verdict(result) == "pass"
        print(f"{kind['name']}\n    rich land {result['share']:.0%}, {result['districts'] - len(result['missed'])} of {result['districts']} great districts in it\n"
              f"    {verdict(result)}")
    return 0 if all_pass else 1


if __name__ == "__main__":
    sys.exit(main())
