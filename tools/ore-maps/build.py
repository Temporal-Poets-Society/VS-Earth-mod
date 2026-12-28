"""Draws the three levels of every ore and of coal. The rules and how to run it are in README.md beside this file.

Writes work/ore-maps/forecast-levels.npz, which the checks read, and ore-levels.npz, the same with the recorded deposits drawn in.
"""
import argparse, sys
from multiprocessing import Pool

import numpy as np

from coal_levels import CoalLevels
from known_places import load_coalfields, load_places
from land_cells import LandCells
from layers import OUT, Layers
from ore_levels import KNOWN, LIKELY, POSSIBLE, OreLevels
from ores import NO_ROCK_TELLS, ORES
from read_published_maps import load_outlines
from read_rock_kinds import RockKinds
from recorded_deposits import RecordedGround, catalogue_deposits, listed_deposits, listed_mines

sys.stdout.reconfigure(encoding="utf8")

FORECAST, FINAL = OUT / "forecast-levels.npz", OUT / "ore-levels.npz"
WORKERS = 3                        # each holds the rules of all ores, some GB; no map needs another one


def load_rules():
    """The ores' rules with everything they read."""
    layers = Layers()
    return OreLevels(layers, LandCells(layers), RockKinds(), load_outlines(), load_places())


def coal_rules(rules):
    return CoalLevels(rules.layers, rules.land, rules.seams, rules.likely, rules.belts, load_coalfields())


def every_recorded():
    return [*catalogue_deposits(), *listed_deposits(), *listed_mines()]


def line(name, levels, land):
    return f"{name}: possible {land.share(levels == POSSIBLE):.1%}, likely {land.share(levels == LIKELY):.1%}, known {land.share(levels == KNOWN):.1%} of land"


def start_worker():
    global rules_here
    rules_here = load_rules()


def drawn(ore):
    """(ore, its levels) by the rules this worker holds."""
    return ore, coal_rules(rules_here).levels() if ore == "coal" else rules_here.of(ore)


def main():
    ask = argparse.ArgumentParser(description=__doc__)
    ask.add_argument("ores", nargs="*", help="only these; the others are kept from the last build")
    only = ask.parse_args().ores
    unknown = [ore for ore in only if ore not in ORES and ore != "coal"]
    if unknown:
        ask.error(f"no map of {', '.join(unknown)}" + (": no rock tells of it (ores.py)" if set(unknown) <= set(NO_ROCK_TELLS) else ""))
    if only and not FORECAST.exists():
        ask.error("single ores are drawn into the last build, and there is none: build all first")
    rules = load_rules()
    maps = dict(np.load(FORECAST)) if only else {}
    with Pool(WORKERS, start_worker) as pool:
        for ore, levels in pool.imap(drawn, only or [*ORES, "coal"]):
            maps[ore] = levels
            print(line(ore, levels, rules.land), flush=True)
    np.savez_compressed(FORECAST, **maps)
    np.savez_compressed(FINAL, **RecordedGround(rules.land, maps, rules.places).drawn_in(every_recorded(), KNOWN))


if __name__ == "__main__":
    main()
