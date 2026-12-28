"""The game's rock at each depth below ground, for every 0.1 degree cell of land.

It asks EarthAtlas's copy of the geology rules (devtools/EarthAtlas/server/providers), which reads the same rock
download the mod reads. Depths hold for a world whose sea level is 110.
"""
import sys
from pathlib import Path
import numpy as np

sys.path.insert(0, r"C:\VS mods\devtools\EarthAtlas\server\providers")
import _rg_geology4 as geology

STORED = Path(r"C:\VS mods\work\ore-types\rock-profile-per-cell.npy")
BEDS_DEEP, SEEN = 66., 110          # blocks of layered rock above the basement; blocks below ground looked at


def profile_per_cell():
    """The number of the rock profile in each cell of the world, 0 where the download has none."""
    if STORED.exists(): return np.load(STORED)
    lon, out = -180 + (np.arange(3600) + .5) / 10, np.zeros((1800, 3600), np.uint8)
    for r in range(0, 1800, 50): out[r:r + 50] = geology.profiles(lon, 90 - (np.arange(r, r + 50) + .5) / 10)
    STORED.parent.mkdir(parents=True, exist_ok=True); np.save(STORED, out)
    return out


def column(profile):
    """The block at each depth of one profile."""
    beds = profile["beds"]
    edge = np.cumsum([b["fraction"] * BEDS_DEEP for b in beds])
    blocks = [geology.block_of(b["material"]) for b in beds] + [geology.block_of(profile["basement"])]
    return [blocks[np.searchsorted(edge, d, side="right")] for d in np.arange(SEEN) + .5]


def columns():
    state = geology.state()
    return [["none"] * SEEN] + [column(state["profiles"][name]) for name in state["order"]]


def host_share(land, hosts, shallow, deep):
    """Per land cell, the share of those depths that is rock this ore may replace."""
    share = np.array([np.isin(c[int(shallow):int(np.ceil(deep))], hosts).mean() for c in columns()])
    return share[land.of(profile_per_cell())]
