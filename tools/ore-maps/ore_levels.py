"""The three levels of every ore: possible rock, likely ground, known places. One rule, one method."""
from collections import namedtuple
from functools import cached_property

import numpy as np

import ores
from guessed_belts import belts_by_ore
from known_places import BELT_KM, is_known, known_radius, trust
from land_cells import TOUCH_KM
from layers import within
from likely_ground import CROWD_MOST, LikelyGround
from lift import Lift
from map_seams import MapSeams

CANNOT, POSSIBLE, LIKELY, KNOWN = range(4)

LEAST_FITTING = .1                 # rock that can hold the ore must fill more of a cell than this: less is a sliver at the edge of a map
MOST_LIKELY = .10                  # likely ground covers at most this share of the land, or finding it means nothing
PER_PLACE = .0006                  # an ore known from few places gets little likely ground: this share of the land for each
RATIO = 40                         # and at most this many times its known ground, so that a rare ore is not spread as wide as iron (CHECKS.md)
BELT_LEAST = 1                     # inside a published belt, rock no poorer than chance is likely
WIDE_LEAST = 2.5                   # in an area named too wide to be one place, only rock this many times richer than chance
WIDE_MOST_KM = 300                 # of a wider area only this much round its middle
NAMED = 2                          # how much more a spot counts when somebody named it
CORE_KM = 12 + TOUCH_KM            # round a named place all rock that can hold the ore counts as named, this far
POSSIBLE_KM = 60                   # round a known place the ground can hold the ore, whatever a map says, as wide as named but at most this
BEDS_MOST = .6                     # share of a region that may be likely for an ore that lies in beds: they go on under whole regions

# The kinds of rock that can hold an ore, and for each the land cells where it counts.
Ground = namedtuple("Ground", "kinds where")


def together(seams, possible, likely, known):
    """The levels as one map. Possible rock is made wavy first, since likely ground ends where it ends."""
    possible = seams.wavy_where_straight(possible) | known
    likely = seams.wavy_where_straight(likely & possible | known) & possible | known
    likely &= ~seams.fenced_by_maps(likely, known)
    return np.select([known, likely, possible], [KNOWN, LIKELY, POSSIBLE], CANNOT).astype(np.uint8)


class OreLevels:
    def __init__(self, layers, land, rocks, belts, places):
        """belts: {ore: cells of its published belts}; places: {ore: its named places}."""
        self.layers, self.land, self.rocks, self.belts, self.places = layers, land, rocks, belts, places
        self.lift = Lift(land, rocks, [p for of_ore in places.values() for p in of_ore if trust(p)])
        self.seams = MapSeams(land)
        self.likely = LikelyGround(land, self.lift, self.seams)
        self.guessed = belts_by_ore(land, self.likely.swelling)

    # ---------- what is known

    def places_of(self, ore):
        """(the ore's own places, those and the half-counted ones of the ores it is found with)"""
        own = [p for p in self.places.get(ore, []) if trust(p) and len(self.land.touched(p))]
        lent = [{**p, "models": ["lent"], "sure": 1} for friend in ores.FRIENDS.get(ore, ()) for p in self.places[friend]
                if is_known(p) and len(self.land.touched(p))]
        return own, own + lent

    def known_ground(self, own):
        return self.land.circles([p for p in own if is_known(p)], known_radius)

    # ---------- level 1: rock that can hold it

    @cached_property
    def _was_under_ice(self):
        return self.land.of(self.layers.world("ground-glaciation", "Ice at the Last"))

    @cached_property
    def _old_crust(self):
        return self.land.of(self.layers.world("rock-last-orogen", *ores.OLD_CRUST_LAST_BROKEN))

    def _grown(self, marked, kilometres):
        """The marked land and everything this near it."""
        return self.land.of(within(self.land.on_grid(marked, False), kilometres))

    def fitting_rock(self, ore):
        """The kinds of rock that can hold the ore, and where each counts."""
        kinds = np.array([i for i, (_, family, era) in enumerate(self.rocks.kinds) if ores.holds(ore, family, era)])
        anywhere = np.ones(len(self.land), bool)
        if ore in ores.NOT_UNDER_ICE:
            anywhere &= ~self._was_under_ice
        if ore in ores.OLD_CRUST:
            anywhere &= self._old_crust
        loose, below_its_rock = np.array([self.rocks.kinds[i][1] == "loose" for i in kinds]), anywhere
        if ore in ores.WASHED_OUT:
            its_rock = np.asarray(self.rocks.share[:, kinds[~loose]].sum(1)).ravel() > LEAST_FITTING
            below_its_rock = anywhere & self._grown(its_rock, ores.WASHED_KM)
        return Ground(kinds, [below_its_rock if is_loose else anywhere for is_loose in loose])

    def possible_ground(self, ore, ground):
        """(rock that can hold the ore, the same with the ground near it for ores of small bodies, since no map shows them all)"""
        can = sum(self.rocks.share[:, [kind]].toarray().ravel() * where for kind, where in zip(*ground)) > LEAST_FITTING
        if ore == "porphyry":                              # its survey outlined every arc that could hold it
            can &= self.belts["porphyry arcs"]
        if ore not in ores.SMALL_BODIES:
            return can, can
        near = self._grown(can, ores.SMALL_BODIES_KM)
        if ore in ores.NOT_UNDER_ICE:
            near &= ~self._was_under_ice
        return can, can | near

    # ---------- level 2: likely ground

    def land_share(self, own):
        """How much of the land can be likely: a rare ore, known from little ground, gets little."""
        return min(MOST_LIKELY, PER_PLACE * sum(map(trust, own)), RATIO * self.land.share(self.known_ground(own)))

    def _round_places(self, own, lift, can):
        """Ground round each named place: the better half of its rock, so that a district takes the shape of its rock, and the core.
        On even rock only the core, since nothing tells the district's shape."""
        marked = np.zeros(len(self.land), bool)
        for p in own:
            if p["radius"] <= BELT_KM:
                round_it, core = self.land.within(p, p["radius"]), self.land.within(p, CORE_KM)
                round_it = round_it[can[round_it]]
                if len(round_it):
                    marked[round_it[lift[round_it] > np.median(lift[round_it])]] = True
                marked[core[can[core]]] = True
        return marked

    def _in_wide_areas(self, own, lift, only_better_half):
        """The best rock of areas named too wide to be one place. With no forecast to shape them only the better half of it, or a plain disc is left."""
        marked = np.zeros(len(self.land), bool)
        for p in own:
            if p["radius"] > BELT_KM:
                inside = self.land.within(p, min(p["radius"], WIDE_MOST_KM))
                inside = inside[lift[inside] >= WIDE_LEAST]
                if len(inside) and only_better_half:
                    inside = inside[lift[inside] > np.median(lift[inside])]
                marked[inside] = True
        return marked

    def named_ground(self, ore, own, lift, can, only_better_half):
        """Ground somebody named: round places, in wide areas, and the better rock of published belts."""
        belt = self.belts.get(ore, np.zeros(len(self.land), bool)) & (lift >= BELT_LEAST)
        return self._round_places(own, lift, can) | belt | self._in_wide_areas(own, lift, only_better_half)

    def worth(self, ore, own, ground, places, can, rock_alone, region=1):
        """The lift that decides, with named ground counted double. region: what the wide region shows of the ore's rock, or 1 to leave it out."""
        lift = self.lift.of(ground, places, region)
        if ore in ores.ONLY_A_PATTERN:                     # only named areas are left, so they need a shape too
            lift = self.likely.uneven(lift)
        lift = np.where(can, lift, 0)
        named = self.named_ground(ore, own, lift, can, ore in ores.ONLY_A_PATTERN)
        lift = self.lift.one_place_is_no_pattern(lift, rock_alone * self.lift.on_cells(region), places)
        return np.where(named, np.maximum(lift, 1) * NAMED, lift)

    def likely_from(self, ore, own, places, share):
        """Likely ground by forecast: the best rock by its worldwide worth, for tin less what the wide region speaks against."""
        if not places:
            return np.zeros(len(self.land), bool)
        ground = self.fitting_rock(ore)
        can, _ = self.possible_ground(ore, ground)
        rock_alone = self.lift.of_rock_alone(ground, places) * (ore not in ores.ONLY_A_PATTERN)
        lift = self.worth(ore, own, ground, places, can, rock_alone)
        most = BEDS_MOST if ore in ores.IN_BEDS else CROWD_MOST
        chosen = self.likely.choose(lift, rock_alone, can, share, most)
        if ore in ores.ASKS_ITS_REGION:
            in_region = self.worth(ore, own, ground, places, can, rock_alone, self.lift.what_the_region_shows(ground, places))
            chosen &= ~self.likely.doubted(lift, in_region, share, most)
        return chosen

    def likely_where_named(self, ore, own, places):
        """Likely ground of an ore whose rock foretells nothing: only where somebody named it or a belt is published. No cap: it is little."""
        if not places:
            return np.zeros(len(self.land), bool)
        ground = self.fitting_rock(ore)
        can, _ = self.possible_ground(ore, ground)
        return self.named_ground(ore, own, np.where(can, self.likely.uneven(self.lift.of(ground, places)), 0), can, True)

    def guessed_ground(self, ore, ground):
        """The part of the ore's guessed belts whose rock can hold it: by ores.py, or because the belt says so."""
        marked = np.zeros(len(self.land), bool)
        for belt in self.guessed.get(ore, ()):
            also = [i for i, (_, family, _) in enumerate(self.rocks.kinds) if family in belt.rock and i not in ground.kinds]
            holds = Ground([*ground.kinds, *also], [*ground.where, *[belt.cells] * len(also)])
            marked |= belt.cells & self.possible_ground(ore, holds)[0]
        return marked

    def of(self, ore, foretold=None):
        """The map of one ore. foretold: whether its rock foretells it; left out, ores.py says so."""
        foretold = ore not in ores.NOT_FORETOLD if foretold is None else foretold
        own, places = self.places_of(ore)
        ground = self.fitting_rock(ore)
        guessed = self.guessed_ground(ore, ground)
        possible = self.possible_ground(ore, ground)[1] | guessed
        likely = self.likely_from(ore, own, places, self.land_share(own)) if foretold else self.likely_where_named(ore, own, places)
        possible = possible | self.land.circles([p for p in own if is_known(p)], lambda p: min(p["radius"], POSSIBLE_KM))
        return together(self.seams, possible, likely | guessed, self.known_ground(own))
