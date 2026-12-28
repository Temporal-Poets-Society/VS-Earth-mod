"""
A delta branch's course from the GLO-90 water mask, as `via` rows of a `course` in data/river-deltas-1.tsv (EA-0185).

HydroRIVERS leaves some delta branches out altogether (the Nile's Damietta branch), so RiverDeltas has no reach to give a share of
the river. This finds the cheapest way through the Copernicus GLO-90 water body mask from the split to the mouth, keeping to the
middle of the water, over land only where a barrage cuts it, and prints it simplified to TOLERANCE_M.

    EARTH_RAWDATA=<earth-raw> .venv/Scripts/python -I tools/delta_branch.py <split lat,lon> <mouth lat,lon>
"""
import math, os, sys

import numpy as np
import scipy.ndimage as ndi
from scipy.sparse.csgraph import dijkstra

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import glo90grid as gg
from river_arms import PX_M, graph
from snap_rivers_wbm import rdp
from water_atlas_cards import mosaic_wbm

TOLERANCE_M = 60.0
MARGIN = 0.1        # degrees around the split and the mouth
LAND = 60.0         # a land pixel costs this much more than the middle of the water


def main():
    (la0, lo0), (la1, lo1) = (tuple(map(float, a.split(","))) for a in sys.argv[1:3])
    south, north = round(min(la0, la1) - MARGIN, 2), round(max(la0, la1) + MARGIN, 2)
    west, east = round(min(lo0, lo1) - MARGIN, 2), round(max(lo0, lo1) + MARGIN, 2)
    mask = mosaic_wbm(south, west, north, east)
    top, left = gg.top(north) - 0.5 / 1200, gg.left(west, 1200) + 0.5 / 1200     # the first pixel's centre
    dx = PX_M * math.cos(math.radians((la0 + la1) / 2))
    water = mask > 0
    cost = np.where(water, 1 + 4 / np.maximum(ndi.distance_transform_edt(water), 1), LAND)
    index, net = graph(cost, np.ones_like(water), dx)
    start, end = (index[round((top - la) * 1200), round((lo - left) * 1200)] for la, lo in ((la0, lo0), (la1, lo1)))
    _, before = dijkstra(net, directed=False, indices=start, return_predecessors=True)
    way = [end]
    while way[-1] != start:
        way.append(before[way[-1]])
    r, c = np.divmod(np.array(way[::-1]), mask.shape[1])
    pts = np.stack([c * dx, r * PX_M], 1)
    keep = rdp(pts, TOLERANCE_M)
    km = np.hypot(*np.diff(pts, axis=0).T).sum() / 1000
    print(f"{km:.0f} km, {len(keep)} points, {int((~water[r, c]).sum())} land pixels", file=sys.stderr)
    for k in keep[1:-1]:
        print(f"via\t\t{round(top - r[k] / 1200, 4):g}\t{round(left + c[k] / 1200, 4):g}\t\t")


if __name__ == "__main__":
    main()
