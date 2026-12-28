"""Check 13: how often a level stops at a country's border, and how often at the same borders moved 3 degrees.
Looked at 30 and 50 km off the line: the mend works at 30, so the 50 tells whether it only pushed the edge aside."""
import collections

import numpy as np

import yardstick                                           # finds the tool's folder
from build import FORECAST
from land_cells import LandCells
from layers import Layers
from map_seams import BorderStretches
from ore_levels import LIKELY, POSSIBLE

OFF_CELLS = 3, 5
MOVED_CELLS = 30, -30


def main():
    land, maps = LandCells(Layers()), np.load(FORECAST)
    country = land.on_grid(land.country.astype(np.int64), -1)
    ores = [ore for ore in maps.files if ore != "coal"]
    for off in OFF_CELLS:
        real = BorderStretches(country, off)
        moved = [BorderStretches(np.where(country >= 0, np.roll(country, by, 1), -1), off) for by in MOVED_CELLS]
        for what, level in (("possible", POSSIBLE), ("likely", LIKELY)):
            found, chances, borders = {}, {}, collections.Counter()
            for ore in ores:
                marked = land.on_grid(maps[ore] >= level, False)
                stepped = real.stepped(marked)
                found[ore] = len(stepped) / real.judged
                chances[ore] = np.mean([len(other.stepped(marked)) / other.judged for other in moved])
                borders.update("-".join(land.codes[c] for c in real.names[i][:2]) for i in stepped)
            above = sorted(ores, key=lambda ore: chances[ore] - found[ore])[:8]
            print(f"{off * 10} km off, {what}: {np.mean(list(found.values())):.2%} of stretches, moved borders {np.mean(list(chances.values())):.2%}"
                  f" | most above chance: {', '.join(f'{ore} {found[ore] - chances[ore]:.1%}' for ore in above)}"
                  f" | borders: {', '.join(f'{name} {n}' for name, n in borders.most_common(12))}", flush=True)


if __name__ == "__main__":
    main()