"""Reads the published outlines of ore belts and coal basins once, and writes the land cells they cover to published-outlines.npz.

Sources and licences: sources.json. Deposit lists that came with a belt drawn in here do not test that ore (recorded_deposits.py).
"""
import re, sys

import numpy as np
import pyogrio
import pyproj
import shapely

from land_cells import LandCells
from layers import OUT, RESEARCH, Layers

sys.stdout.reconfigure(encoding="utf8")

PUBLISHED = RESEARCH / "ore-published-maps-2026-12-14"
OUTLINES = OUT / "published-outlines.npz"
GABON_FAVOURABLE = .7              # Gabon's survey rated its ground from 0.3 to 1
# What the deposit types of North-east Asia's belts mean for our ores.
BELT_WORDS = {"porphyry": r"(?i:porphyry) (Cu|Mo)", "volcanic": r"massive sulfide", "sediment": r"sediment-hosted Cu|Cu-sandstone|stratiform Cu", "vein": r"Cu .{0,18}(skarn|vein)|Polymetallic", "nativecopper": r"basaltic native Cu|Basalt.{0,12}Cu",
              "magnetite": r"Fe skarn|Fe \(.{0,20}skarn|iron formation|BIF|mafic-ultramafic.{0,12}Fe|Fe-Ti", "hematite": r"iron formation|BIF|siderite|sedimentary.{0,10}Fe|hematite", "cassiterite": r"\bSn\b|Cassiterite", "wolframite": r"\bW\b", "bismuthinite": r"\bBi\b",
              "galena": r"\bPb\b|Polymetallic", "sphalerite": r"\bZn\b|Polymetallic", "silver": r"\bAg\b.{0,16}(vein|epithermal)|Ag-Sb|Polymetallic", "gold": r"\bAu\b.{0,40}(vein|shear|shale|epithermal|skarn|metasom)|Homestake|Granitoid-related Au|Au in",
              "rhodochrosite": r"\bMn\b", "chromite": r"(?i:chromit)", "pentlandite": r"Cu-Ni|Ni-Cu", "cinnabar": r"\bHg\b", "bauxite": r"(?i:bauxite)", "gypsum": r"(?i:gypsum)", "halite": r"halite|rock salt", "sylvite": r"sylvite|potash", "phosphorite": r"(?i:phosphat|phosphorite)",
              "fluorite": r"fluor(ite|spar)", "graphite": r"(?i:graphite)", "diamond": r"(?i:diamond)", "platinum": r"PGE|platin", "borax": r"borate|\bB\b", "emerald": r"(?i:emerald)", "beryl": r"muscovite pegmatite|\bBe\b"}
GABON = {"Gold (vein)": "gold", "Gold (alluvial)": "placergold", "Iron": "magnetite", "Platinum": "platinum", "Diamonds": "diamond", "Manganese": "rhodochrosite"}


def read_outlines(path, layer=None):
    """(shapes in degrees, facts by field)"""
    meta, _, shapes, values = pyogrio.raw.read(path, layer=layer, force_2d=True)
    shapes = shapely.make_valid(shapely.from_wkb(shapes))
    if meta["crs"] and not pyproj.CRS(meta["crs"]).is_geographic:
        turn = pyproj.Transformer.from_crs(meta["crs"], 4326, always_xy=True)
        shapes = shapely.transform(shapes, lambda points: np.stack(turn.transform(points[:, 0], points[:, 1]), 1))
    return shapes, dict(zip(meta["fields"], values))


def read_layer(folder, layer):
    """A layer by its name, from whichever geodatabase of a source holds it."""
    for database in (PUBLISHED / folder).rglob("*.gdb"):
        if database.is_dir() and any(name == layer for name, _ in pyogrio.list_layers(database)):
            return read_outlines(database, layer)
    raise FileNotFoundError(f"{folder} has no layer {layer}")


def polygons(shape):
    if shape.geom_type == "Polygon":
        return [shape]
    return [p for part in getattr(shape, "geoms", []) if part.geom_type in ("Polygon", "MultiPolygon") for p in polygons(part)]


def covered(layers, shapes):
    """A grid of the cells these shapes cover."""
    return layers.outlined(shapely.geometry.mapping(p) for shape in shapes if shape is not None for p in polygons(shape))


def belts(layers):
    """{ore: grid of its published belts}, and the arcs outlined for porphyry copper."""
    found = {}

    def add(ore, cells):
        found[ore] = found[ore] | cells if ore in found else cells
    shapes, facts = read_outlines(next((PUBLISHED / "northeast-asia").rglob("minerals/seach_mb.shp")))
    each = [covered(layers, [shape]) for shape in shapes]
    for ore, words in BELT_WORDS.items():
        for cells, text in zip(each, facts["Mineral_De"]):
            if text and re.search(words, text):
                add(ore, cells)
    add("sediment", covered(layers, read_layer("copper", "sedCu_tracts")[0]))
    add("porphyry arcs", covered(layers, read_layer("copper", "pCu_tracts")[0]))
    add("gold", covered(layers, read_outlines(next((PUBLISHED / "brazil-gold/shapes").glob("*.shp")))[0]))
    for folder, region in (("usgs-africa", "AFR"), ("usgs-china", "CHN"), ("usgs-southwest-asia", "SWA")):
        potash = covered(layers, read_layer(folder, f"{region}_Mineral_Resources_Potash")[0])
        add("sylvite", potash)
        add("halite", potash)
    add("platinum", covered(layers, read_layer("usgs-africa", "AFR_Mineral_Resources_PGE")[0]))
    shapes, facts = read_layer("usgs-africa", "AFR_Mineral_Resources_Gabon")
    favourable = np.array([float(rating or 0) >= GABON_FAVOURABLE for rating in facts["DsgAttr02"]])
    for words, ore in GABON.items():
        named = np.array([what.startswith(words) for what in facts["DsgAttr01"]]) & favourable
        if named.any():
            add(ore, covered(layers, shapes[named]))
    return found


def coal_outlines(layers):
    """{"coal fields": single fields a survey drew, "coal basins": wider ground a survey says holds coal}"""
    fields, basins = [], []
    for folder, layer in (("usgs-southwest-asia", "SWA_Mineral_Resources_Coal"), ("usgs-indo-pacific", "INDOPAC_Mineral_Resources_Coal")):
        shapes, facts = read_layer(folder, layer)
        for kind in sorted(set(facts["FeatureTyp"])):
            (fields if kind in ("Coal Area", "Coalfield", "Coal area", "Coal field") else basins).append(covered(layers, shapes[facts["FeatureTyp"] == kind]))
    shapes, facts = read_layer("usgs-china", "CHN_Mineral_Resources_Coal")
    basins += [covered(layers, shapes[facts["InfSource1"] == source]) for source in sorted(set(facts["InfSource1"]))]
    basins.append(covered(layers, read_layer("usgs-latin-america", "COAL_AREAS")[0]))
    database = next((PUBLISHED / "australia-coal-basins").rglob("*.gdb"))
    basins += [covered(layers, read_outlines(database, layer)[0]) for layer, _ in pyogrio.list_layers(database)]
    return {"coal fields": np.any(fields, 0), "coal basins": np.any(basins, 0)}


def load_outlines():
    """{ore, "porphyry arcs", "coal fields" or "coal basins": the land cells covered}"""
    return dict(np.load(OUTLINES))


def main():
    layers = Layers()
    land = LandCells(layers)
    outlines = {name: land.of(cells) for name, cells in {**belts(layers), **coal_outlines(layers)}.items()}
    np.savez_compressed(OUTLINES, **outlines)
    print("\n".join(f"{name}: {land.share(cells):.1%} of land" for name, cells in outlines.items()))


if __name__ == "__main__":
    main()
