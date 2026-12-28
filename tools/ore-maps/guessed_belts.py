"""Belts whose ore is guessed, from guessed-belts.json: where no open map draws a belt that geology speaks for. One rule, no belt has code of its own.

A guess is likely ground, never known, and only where its rock can hold the ore. It is laid over the finished forecast, so it takes no ground from
other belts, and checks 8 and 14, which judge the forecast, do not see it.
"""
from collections import namedtuple
import json

import numpy as np

from layers import TOOLS

BELTS = TOOLS / "ore-maps/guessed-belts.json"
STEP_KM = 10                       # points along the middle of a belt, this far apart, stand for its line
WIDEST = 2                         # a belt swells to at most twice its width and thins to half (likely_ground.py, UNEVEN_KM), so that it is no strip

# The land cells of a guessed belt, and the families of rock that hold the ore there beside those of ores.py.
Belt = namedtuple("Belt", "cells rock")


def read_belts():
    return json.loads(BELTS.read_text(encoding="utf8"))["belts"]


def points_along(line):
    """Places along a line of (latitude, longitude), a step apart."""
    points = []
    for (lat, lon), (to_lat, to_lon) in zip(line, line[1:]):
        steps = int(np.hypot(to_lat - lat, (to_lon - lon) * np.cos(np.radians(lat))) * 111 / STEP_KM) + 1
        points += [{"lat": lat + (to_lat - lat) * t, "lon": lon + (to_lon - lon) * t} for t in np.arange(steps) / steps]
    return points + [{"lat": line[-1][0], "lon": line[-1][1]}]


def cells_of(land, swelling, belt):
    """The land of a belt. swelling: how many times its width it is wide at each land cell, a half to WIDEST."""
    marked = np.zeros(len(land), bool)
    for width in np.linspace(.5, WIDEST, 7):
        marked |= land.circles(points_along(belt["line"]), lambda _: belt["km"] * width) & (swelling >= width)
    return marked


def belts_by_ore(land, swelling):
    """{ore: its guessed belts}"""
    found = {}
    for belt in read_belts():
        cells = cells_of(land, swelling, belt)
        for ore in belt["ores"]:
            found.setdefault(ore, []).append(Belt(cells, belt["rock"].split()))
    return found