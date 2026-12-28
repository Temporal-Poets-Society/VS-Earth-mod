"""Puts spread-out ore back and sees basin_spread and rich_land find it. A made-up world of one square continent."""
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).parent))
import basin_spread as b
import rich_land as r
from land_grid import COLS, ROWS, Land

failed = 0


def check(what, ok, seen=""):
    global failed
    failed += not ok
    print(("ok   " if ok else "FAIL ") + what + (f" ({seen})" if seen != "" else ""))


# Land from 45 N to 45 S and 90 W to 90 E.
country = np.zeros((ROWS, COLS), int)
country[450:1350, 900:2700] = 1
land = Land(country, [None, "AAA"], {"AAA": "Africa"})


def box(west, south, size, name):
    corners = [[west, south], [west + size, south], [west + size, south + size], [west, south + size], [west, south]]
    return {"name": name, "geometry": {"type": "Polygon", "coordinates": [corners]}}


def area_map(areas, inside=20.0):
    return np.where(b.outline_cells(areas), inside, 1.0)


basin, second, tiny = box(0, 10, 2, "Basin"), box(2, 10, 1, "Its neighbour"), box(40, 30, .2, "Tiny")
kept = b.measure(area_map([basin, second, tiny]), [basin, second, tiny], land)
check("touching areas are one basin, named after the larger", set(kept["basins"]) == {"Basin", "Tiny"}, sorted(kept["basins"]))
check("ore kept to its basin passes", b.verdict(kept["basins"]["Basin"]) == "pass", f"{kept['basins']['Basin']['spread']:.2f}")
check("a basin of a few cells is listed, not judged", b.verdict(kept["basins"]["Tiny"]) == "too small to judge")

spread = b.measure(area_map([box(-1, 9, 4, "wide")]), [basin], land)["basins"]["Basin"]
check("FAULT the Ruhr: ore raised over four times the basin fails", "spreads" in b.verdict(spread), f"{spread['spread']:.2f}")
flat = b.measure(np.ones((ROWS, COLS)), [basin], land)["basins"]["Basin"]
check("FAULT an even map, which shows no basin, does not pass by spreading nothing", "not shown" in b.verdict(flat))
far = b.measure(area_map([basin, box(60, -30, 5, "far")]), [basin], land)["basins"]["Basin"]
check("raised ground far from any basin is not that basin's spread", b.verdict(far) == "pass")

mines = [{"name": f"M{i}", "lat": 30 - 6.0 * i, "lon": 0.05, "mt": 100 - i} for i in range(10)]
beside = {"name": "beside M0", "lat": 30.5, "lon": 0.05, "mt": 99.5}
check("ten districts, well apart: a large mine beside a larger one is not a second", [d["name"] for d in r.great_districts(mines + [beside])] == [m["name"] for m in mines])
belt = np.where(np.abs(np.arange(COLS) - 1800) < 10, 20.0, 1.0)[None, :] * np.ones((ROWS, 1))
check("a belt that holds its districts passes", r.verdict(r.measure(belt, mines, land)) == "pass")
gap = belt.copy()
gap[620:680] = 1
check("FAULT a missed district fails and is named", "misses M" in r.verdict(r.measure(gap, mines, land)), r.verdict(r.measure(gap, mines, land)))
half = np.where(np.arange(COLS) < 1500, 20.0, 1.0)[None, :] * np.ones((ROWS, 1))
wide = r.measure(half, mines, land)
check("FAULT rich land over a third of the world fails", "rich land is" in r.verdict(wide), f"{wide['share']:.2f}")
print(f"{'FAILED' if failed else 'passed'}: {failed} failed")
sys.exit(1 if failed else 0)
