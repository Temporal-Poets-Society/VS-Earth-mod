"""Check 14: does an ore's likely ground find its own named places when they are hidden? A fifth is hidden at a time, in whole blocks,
and the map is made from the rest at the ore's usual width. Only hidden places far from every shown one count. Usage: check_hidden_places.py [ores]"""
import sys

import numpy as np

from yardstick import Yardstick, far_from, odds
from known_places import BELT_KM, is_known
from land_cells import SHORE_KM
from layers import within
from ores import ORES

FOLDS, BLOCK_DEGREES = 5, 3
ENOUGH = 20                        # fewer hidden places judge nothing
BETTER, SURE = 1.5, 2              # the odds, and the standard errors above chance, to pass
FOUND_KM = 12


def fold_of(place):
    """Neighbours are hidden together, so that none is given away by the one beside it."""
    return np.random.default_rng([int((place["lat"] + 90) // BLOCK_DEGREES), int((place["lon"] + 180) // BLOCK_DEGREES)]).integers(FOLDS)


class HiddenPlaces:
    def __init__(self, yardstick):
        self.y, self.land = yardstick, yardstick.land
        self.part = np.unique(yardstick.part, return_inverse=True)[1]
        self.part_area = np.bincount(self.part, self.land.area)

    def test(self, ore):
        """(which hidden places are found, the chance of each)"""
        rules = self.y.rules
        own, both = rules.places_of(ore)
        lent, fold, found, chance = both[len(own):], [fold_of(p) for p in own], [], []
        for f in range(FOLDS):
            shown = [p for p, its in zip(own, fold) if its != f]
            hidden = [p for p, its in zip(own, fold) if its == f and is_known(p) and p["radius"] <= BELT_KM]
            homes = [cell for p, far in zip(hidden, far_from(hidden, shown)) if far for cell in self.land.nearest(p, SHORE_KM)]
            if homes and shown:
                likely = rules.likely_from(ore, shown, shown + lent, rules.land_share(own))
                near = self.land.of(within(self.land.on_grid(likely, False), FOUND_KM))
                found += list(near[homes])
                chance += list((np.bincount(self.part, self.land.area * near) / self.part_area)[self.part[homes]])
        return np.array(found, float), np.array(chance)


def main():
    hidden = HiddenPlaces(Yardstick())
    for ore in sys.argv[1:] or ORES:
        found, chance = hidden.test(ore)
        if not len(found):
            print(f"{ore} | -    | none hidden", flush=True)
            continue
        times = odds(found.mean(), chance.mean())
        errors = (found.sum() - chance.sum()) / max(np.sqrt((chance * (1 - chance)).sum()), 1e-3)
        passed = "-   " if len(found) < ENOUGH else "ok  " if times >= BETTER and errors >= SURE else "FAIL"
        print(f"{ore} | {passed} | {len(found)} hidden, finds {found.mean():.0%}, chance {chance.mean():.0%}, odds {times:.1f}, {errors:.1f} errors above chance", flush=True)


if __name__ == "__main__":
    main()