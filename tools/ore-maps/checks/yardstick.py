"""What the checks measure with: the recorded deposits that can test a map, and the chance of finding one by luck."""
import collections, sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from build import load_rules
from known_places import load_coalfields
from land_cells import kilometres_between
from layers import CELL_KM
from recorded_deposits import SPEAKS_FOR, catalogue_deposits, listed_deposits, listed_mines, on_earth, place, tests_a_map

sys.stdout.reconfigure(encoding="utf8")

FAR_KM = 50                        # a deposit this far from every named place tests the forecast, not the memory
ON_LAND_KM = 25                    # a place belongs to the country that holds most of the land this near
LARGE_KM2 = 2e6                    # larger countries are cut into parts
PART_LAT, PART_LON = 10, 15        # degrees
POINTS = 1000                      # random points for the chance of each part
MOST_ODDS_FOUND = .02              # a map that misses nothing is counted as missing this much, or its odds had no end

ORES_OF = {**SPEAKS_FOR, "coal": ("coal",)}


def far_from(deposits, places, kilometres=FAR_KM):
    if not places or not deposits:
        return np.ones(len(deposits), bool)
    return kilometres_between(deposits, places).min(1) > kilometres


def odds(found, chance):
    """How many times likelier than by chance the found share is."""
    return found * (1 - chance) / max(1 - found, MOST_ODDS_FOUND) / max(chance, 1e-3)


class Yardstick:
    def __init__(self):
        self.rules = load_rules()
        self.land, self.places = self.rules.land, {**self.rules.places, "coal": load_coalfields()}
        self.area_km2 = self.land.area * CELL_KM ** 2
        self.country_km2 = np.bincount(self.land.country, self.area_km2, minlength=len(self.land.codes))
        large = self.country_km2[self.land.country] > LARGE_KM2
        block = (self.land.lat // PART_LAT + 9) * 100 + (self.land.lon // PART_LON + 12)
        self.part = self.land.country.astype(np.int64) * 10000 + np.where(large, block, 0).astype(np.int64)
        self._chances = {}

    def part_of(self, position):
        """The part of a country a place lies in, None at sea."""
        near = self.land.touched(position, ON_LAND_KM)
        if not len(near):
            return None
        country = int(np.bincount(self.land.country[near]).argmax())
        large = self.country_km2[country] > LARGE_KM2
        return country * 10000 + (int((position["lat"] // PART_LAT + 9) * 100 + position["lon"] // PART_LON + 12) if large else 0)

    def part_name(self, part):
        block, code = part % 10000, self.land.codes[part // 10000]
        return f"{code}({(block // 100 - 9) * PART_LAT + PART_LAT // 2},{(block % 100 - 12) * PART_LON + PART_LON // 2})" if block else code

    def chance_in(self, part, marked):
        """How often a random point of this part lies near marked ground."""
        key = part, np.packbits(marked).tobytes()          # by content: a freed array's id is given to the next one
        if key not in self._chances:
            cells = np.flatnonzero(self.part == part)
            points = np.random.default_rng(part).choice(cells, min(POINTS, len(cells)), p=self.land.area[cells] / self.land.area[cells].sum())
            self._chances[key] = self.land.near_marked(marked, [{"lat": self.land.lat[i], "lon": self.land.lon[i]} for i in points]).mean()
        return self._chances[key]

    def far_tests(self, deposits, ores):
        """(position, part) of the deposits far from every place named for these ores."""
        far = far_from(deposits, [p for ore in ores for p in self.places.get(ore, [])])
        found = [(d, self.part_of(d)) for d, is_far in zip(deposits, far) if is_far]
        return [(d, part) for d, part in found if part is not None]

    def score(self, marked, far):
        """(which far deposits are found near marked ground, the chance of each)"""
        return self.land.near_marked(marked, [d for d, _ in far]), np.array([self.chance_in(part, marked) for _, part in far])


def by_metal(deposits):
    tests = collections.defaultdict(list)
    for d in on_earth(deposits):
        tests[d.metal].append(place(d))
    return tests


def open_tests():
    """The open half of the mines first, then the deposits of every list that was not published with a belt drawn in."""
    return by_metal([*listed_mines(closed_half=False), *filter(tests_a_map, [*catalogue_deposits(), *listed_deposits()])])