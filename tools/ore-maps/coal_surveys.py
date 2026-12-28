"""Coalfields and coal basins as surveys outline them. Survey outlines that need no reading of their own are in read_published_maps.py."""
import csv, json

import numpy as np

from layers import RAW, RESEARCH, read_shapes, without_gaps

SURVEYS = RESEARCH / "remaining-ores-2026-09-29/corrections/coal/normalized/coal-polygons.geojson"
# Coal basins of the former Soviet Union, from its survey map of 1976 at 1:7,500,000: outlines, and what is known of each.
SOVIET_OUTLINES, SOVIET_FACTS = RAW / "ore/coal-usgs/fsu-basins.gen", RAW / "ore/coal-usgs/fsu-basins.csv"
# 266 smaller fields of the former Soviet Union, positions only: each marks its own cell.
SOVIET_FIELDS = RAW / "ore/coal-evaporites/fsu-coal_dep.csv"
AFRICA = RAW / "ore/coal-usgs/Africa_coal.zip"
MONGOLIA = RAW / "ore/coal-usgs/ofr20151144_mongolia-coal-areas-basins-provinces.zip"

PARCEL_GAP_KM = 12                 # Poland's and China's surveys draw mining parcels, not fields: gaps up to twice this are coal too
BASIN_GAP_KM = 25                  # strips without a number inside a surveyed Soviet basin hold its coal too


def read_soviet_basins():
    """(GeoJSON geometry, True when the survey counted reserves there, False when coal was only estimated) of each outline with coal."""
    with open(SOVIET_FACTS, encoding="latin1") as file:
        coal_code = {row[3]: int(row[15]) for row in csv.reader(file, quotechar="'")}
    outlines, ring = [], None                              # (id, rings): the outer ring first, then its holes
    for words in map(str.split, SOVIET_OUTLINES.read_text().splitlines()):
        if words[0] == "END":
            ring = None
        elif ring is None:
            ring = []
            if words[0] == "-99999":                       # a hole of the outline before it
                outlines[-1][1].append(ring)
            else:
                outlines.append((words[0], [ring]))
        else:
            ring.append((float(words[0]), float(words[1])))
    # Codes 1-21: for each rank of coal in turn its reserves, its resources, its potential resources. 0: no coal stated.
    return [({"type": "Polygon", "coordinates": rings}, coal_code[basin] % 3 == 1) for basin, rings in outlines if coal_code[basin] > 0]


def is_wide(outline):
    """A generalized area, or one whose coal lies deep, is no field."""
    return outline["feature_kind"] == "generalized_coal_bearing_area" or bool(outline["depth_min_m"])


def fields_and_basins(layers, outlines):
    """Two grids: single fields a survey drew, and all ground a survey says holds coal. outlines: what read_published_maps.py wrote, as grids."""
    land, soviet = layers.land.area > 0, read_soviet_basins()
    surveyed = json.loads(SURVEYS.read_text(encoding="utf8"))["features"]
    fields = without_gaps(layers.outlined(f["geometry"] for f in surveyed if not is_wide(f["properties"])), PARCEL_GAP_KM) & land
    with open(SOVIET_FIELDS, encoding="utf8") as file:
        fields |= layers.at((float(row[8]), float(row[7])) for row in csv.reader(file))
    fields |= layers.outlined(shape for shape, has_reserves in soviet if has_reserves) | outlines["coal fields"]
    basins = [outlines["coal basins"],
              layers.outlined(f["geometry"] for f in surveyed if is_wide(f["properties"])),
              layers.outlined(shape for shape, _ in read_shapes(AFRICA, "Africa_coal")),
              without_gaps(layers.outlined(shape for shape, _ in soviet), BASIN_GAP_KM),
              layers.outlined(shape for shape, facts in read_shapes(MONGOLIA, "MongoliaCoalAreasBasinsProvinces") if facts["NAME"].endswith(("Basin", "Area")))]
    return fields & land, np.any([fields, *basins], 0) & land
