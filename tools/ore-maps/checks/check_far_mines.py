"""The last test: do the maps find mines they were never told of? Usage: check_far_mines.py [closed]
The closed half of the mines was opened once, on 15 December 2026 (CHECKS.md). Read again after a change, it only tells whether the change did harm."""
import sys

import numpy as np

from yardstick import ORES_OF, Yardstick, by_metal, odds
from build import FORECAST
from ore_levels import LIKELY, POSSIBLE
from ores import NOT_FORETOLD
from recorded_deposits import listed_mines

ENOUGH = 10                        # far mines before a metal gets odds of its own


def main():
    closed = "closed" in sys.argv
    yardstick, maps = Yardstick(), dict(np.load(FORECAST))
    tests, near_it, barren, hits, chances = by_metal(listed_mines(closed_half=closed)), [], [], [], []
    print("closed" if closed else "open", "half,", sum(map(len, tests.values())), "mines")
    for metal, ores in ORES_OF.items():
        ores = [ore for ore in ores if ore in maps]
        if not ores or not tests[metal]:
            continue
        levels = np.max([maps[ore] for ore in ores], 0)
        near, none = yardstick.land.near_marked(levels >= LIKELY, tests[metal], 25), ~yardstick.land.near_marked(levels >= POSSIBLE, tests[metal])
        line = f"{metal}: {len(near)} mines, on known or likely ground {near.mean():.0%}, where it 'cannot be' {none.mean():.0%}"
        near_it += list(near); barren += list(none)
        far = yardstick.far_tests(tests[metal], ores)
        if far:
            found, chance = yardstick.score(levels >= LIKELY, far)
            line += f" | {len(far)} far: found {found.mean():.0%}, chance {chance.mean():.0%}" + (f", odds {odds(found.mean(), chance.mean()):.1f}" if len(far) >= ENOUGH else "")
            if metal != "coal" and not set(ores) <= set(NOT_FORETOLD):          # only maps that foretell
                hits += list(found); chances += list(chance)
        print(line, flush=True)
    found, chance = np.array(hits, float), np.array(chances)
    errors = (found.sum() - chance.sum()) / np.sqrt((chance * (1 - chance)).sum())
    print(f"ALL: {len(near_it)} mines, on known or likely ground {np.mean(near_it):.0%}, where it 'cannot be' {np.mean(barren):.1%} | far mines of forecast ores "
          f"{len(found)}: found {found.mean():.0%}, chance {chance.mean():.0%}, odds {odds(found.mean(), chance.mean()):.1f}, {errors:.1f} errors above chance")


if __name__ == "__main__":
    main()