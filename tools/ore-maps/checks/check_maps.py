"""Checks 1 to 10 of CHECKS.md on the forecast maps, before the recorded deposits are drawn in. Usage: check_maps.py [ores]"""
import collections, sys

import numpy as np

from yardstick import ORES_OF, Yardstick, kilometres_between, odds, open_tests
from build import FORECAST
from ore_levels import KNOWN, LIKELY, POSSIBLE
from ores import NOT_FORETOLD
from map_seams import straight_edges
from recorded_deposits import catalogue_deposits, place

GREAT = 20                         # the greatest deposits of each metal that are asked for
GREAT_FOUND, GREAT_KM = .9, 25
ODDS = 2.67                        # twice as often as a chance of one in five
ENOUGH = 20                        # fewer far deposits judge nothing
CANNOT_MOST = .05
PART_LEAST, PART_FOUND, PARTS_PASS = 3, .5, .8
FAIR_MOST = 2
FLOODED, FLOODED_KM2 = .4, 1e5
KNOWN_MOST, RAISED_MOST = .02, .12
HALVES_AGREE = .5
LONELY_KM, LONELY_MOST, LONELY_POINTS = (60, 300), 1.1, 2500


def verdict(number, passed, text):
    return f"{number} {'ok  ' if passed else 'FAIL'} {text}"


class ByMetal:
    def __init__(self, yardstick, maps):
        self.y, self.maps, self.tests = yardstick, maps, open_tests()
        self.great = collections.defaultdict(list)
        for d in catalogue_deposits():
            if d.tonnes:
                self.great[d.metal].append(d)

    def great_deposits(self, metal, levels):
        top = sorted(self.great[metal], key=lambda d: -d.tonnes)[:GREAT]
        if not top:
            return
        found, can = (self.y.land.near_marked(levels >= level, list(map(place, top)), GREAT_KM) for level in (LIKELY, POSSIBLE))
        missing = [d.name[:22] for d, hit in zip(top, found) if not hit]
        yield verdict(1, found.mean() >= GREAT_FOUND and can.all(), f"{found.mean():.0%} of {len(top)}" + (f" (missing {', '.join(missing)})" if missing else ""))

    def far_deposits(self, metal, ores, levels):
        far = self.y.far_tests(self.tests[metal], ores)
        if len(far) < ENOUGH:
            yield f"2 -    only {len(far)} far"
            return
        found, chance = (x.mean() for x in self.y.score(levels >= LIKELY, far))
        yield verdict(2, odds(found, chance) >= ODDS, f"{found:.0%} of {len(far)}, chance there {chance:.0%}: odds {odds(found, chance):.1f}")

    def cannot_hold(self, metal, levels):
        barren = ~self.y.land.near_marked(levels >= POSSIBLE, self.tests[metal])
        yield verdict(3, barren.mean() <= CANNOT_MOST, f"{barren.mean():.0%} of {len(barren)}")

    def every_country(self, metal, levels):
        parts = collections.defaultdict(list)
        for d, hit in zip(self.tests[metal], self.y.land.near_marked(levels >= LIKELY, self.tests[metal])):
            parts[self.y.part_of(d)].append(hit)
        shares = {part: np.mean(hits) for part, hits in parts.items() if part is not None and len(hits) >= PART_LEAST}
        if shares:
            bad = [f"{self.y.part_name(part)} {share:.0%}" for part, share in shares.items() if share < PART_FOUND]
            good = 1 - len(bad) / len(shares)
            yield verdict(4, good >= PARTS_PASS, f"{good:.0%} of {len(shares)} parts" + (f" (not {', '.join(bad[:9])})" if bad else ""))

    def lines(self):
        for metal, ores in ORES_OF.items():
            ores = [ore for ore in ores if ore in self.maps]
            if ores and self.tests[metal]:
                levels = np.max([self.maps[ore] for ore in ores], 0)
                yield " | ".join([metal, *self.great_deposits(metal, levels), *self.far_deposits(metal, ores, levels),
                                  *self.cannot_hold(metal, levels), *self.every_country(metal, levels)])


class ByOre:
    def __init__(self, yardstick, maps):
        self.y, self.maps, self.random = yardstick, maps, np.random.default_rng(7)

    def fair(self, levels):
        land, third = self.y.land, self.y.rules.likely.third
        least, best = (land.area[(third == t) & (levels >= LIKELY)].sum() / max(land.area[(third == t) & (levels >= POSSIBLE)].sum(), 1) for t in (0, 2))
        return verdict(5, best / max(least, 1e-4) <= FAIR_MOST, f"{best:.0%} against {least:.0%}")

    def flooded(self, levels):
        raised = np.bincount(self.y.land.country, self.y.area_km2 * (levels >= LIKELY), minlength=len(self.y.country_km2)) / np.maximum(self.y.country_km2, 1)
        bad = [f"{self.y.land.codes[c]} {raised[c]:.0%}" for c in np.argsort(-raised) if self.y.country_km2[c] > FLOODED_KM2 and raised[c] > FLOODED]
        return verdict(6, not bad, ", ".join(bad))

    def amount(self, levels):
        known, raised = self.y.land.share(levels == KNOWN), self.y.land.share(levels >= LIKELY)
        return verdict(7, known <= KNOWN_MOST and raised <= RAISED_MOST, f"{known:.1%} {raised:.1%}")

    def steady(self, ore):
        """Half of the places give one map, the other half another."""
        rules = self.y.rules
        own, both = rules.places_of(ore)
        if len(own) < 20:
            return "8 -    few places"
        mixed, lent = self.random.permutation(len(own)), both[len(own):]
        halves = ([own[i] for i in half] for half in (mixed[::2], mixed[1::2]))
        one, other = (rules.likely_from(ore, half, half + lent, rules.land_share(own)) for half in halves)
        area = self.y.land.area
        shared = area[one & other].sum() / min(area[one].sum(), area[other].sum())
        return verdict(8, shared >= HALVES_AGREE, f"{shared:.0%}")

    def lonely(self, ore, levels):
        """Of the ground 60 to 300 km from a place, the share with exactly one place that near: in likely ground, and in all that can hold the ore."""
        own, land = self.y.rules.places_of(ore)[0], self.y.land

        def share(cells):
            cells = self.random.choice(cells, LONELY_POINTS)
            away = kilometres_between([{"lat": land.lat[i], "lon": land.lon[i]} for i in cells], own)
            near = (away < LONELY_KM[1]).sum(1)
            return np.average(near[near > 0] == 1, weights=(land.area[cells] * (away.min(1) > LONELY_KM[0]))[near > 0])
        likely, usual = share(np.flatnonzero(levels == LIKELY)), share(np.flatnonzero(levels >= POSSIBLE))
        return verdict(10, likely <= LONELY_MOST * usual, f"{likely:.0%} against {usual:.0%}")

    def straight(self, levels):
        runs = [run for level in (LIKELY, POSSIBLE) for run in straight_edges(self.y.land.on_grid((levels >= level).astype(np.int8), -1))[1]]
        longest = sorted(runs, key=lambda run: -run[3])[:4]
        return verdict(9, not runs, ", ".join(f"{direction} {degree:.1f} from {start:.1f}, {km:.0f} km" for direction, degree, start, km in longest))

    def lines(self, only):
        for ore, levels in self.maps.items():
            if only and ore not in only:
                continue
            if ore in NOT_FORETOLD:                        # checks 5, 8 and 10 judge a forecast
                parts = ["named ground only", self.flooded(levels), self.amount(levels)]
            elif ore == "coal":
                parts = [self.fair(levels), self.flooded(levels), self.amount(levels)]
            else:
                parts = [self.fair(levels), self.flooded(levels), self.amount(levels), self.steady(ore), self.lonely(ore, levels)]
            yield " | ".join([ore, *parts, self.straight(levels)])


def main():
    yardstick, maps = Yardstick(), dict(np.load(FORECAST))
    print("BY METAL: 1 great deposits | 2 far deposits | 3 cannot hold it | 4 parts of countries")
    for line in ByMetal(yardstick, maps).lines():
        print(line, flush=True)
    print("\nBY ORE: 5 fairness | 6 flooded countries | 7 known, and known with likely | 8 steadiness | 10 blobs round one place | 9 straight edges")
    for line in ByOre(yardstick, maps).lines(sys.argv[1:]):
        print(line, flush=True)


if __name__ == "__main__":
    main()