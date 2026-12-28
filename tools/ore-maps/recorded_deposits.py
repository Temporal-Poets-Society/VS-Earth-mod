"""Recorded deposits and mines: independent lists that test the maps, and that are drawn in as known places when the testing is done.

Every list names a metal or mineral, not our ore. Sources and licences: sources.json.
"""
import collections, re

import numpy as np

from land_cells import SHORE_KM, kilometres_between
from layers import read_catalogue
from read_published_maps import PUBLISHED, read_layer, read_outlines

HALVES_SEED = 1214                 # the mines were split by this throw into a half used while mending and one kept closed until the end

# Metal or mineral a list names: the ores of ours it speaks for.
SPEAKS_FOR = {"copper": ("porphyry", "volcanic", "sediment", "vein"), "iron": ("magnetite", "hematite", "limonite"), "gold": ("gold",), "tin": ("cassiterite",), "tungsten": ("wolframite",), "lead": ("galena",), "zinc": ("sphalerite",),
              "silver": ("silver",), "nickel": ("pentlandite", "nickellaterite"), "chromium": ("chromite",), "manganese": ("rhodochrosite",), "titanium": ("ilmenite",), "mercury": ("cinnabar",), "aluminum": ("bauxite",), "phosphate": ("phosphorite",),
              "gypsum": ("gypsum",), "halite": ("halite",), "potash": ("sylvite",), "sulfur": ("sulfur", "pyrite"), "graphite": ("graphite",), "fluorite": ("fluorite",), "beryllium": ("beryl",), "diamond": ("diamond",), "platinum": ("platinum",), "boron": ("borax",), "kaolin": ("kaolin",), "marble": ("marble",), "emerald": ("emerald",)}
# The catalogue's layers.
SYMBOL = {"Cu": "copper", "Fe": "iron", "Au": "gold", "Sn": "tin", "W": "tungsten", "Pb": "lead", "Zn": "zinc", "Ag": "silver", "Ni": "nickel", "Cr": "chromium", "Mn": "manganese", "Ti": "titanium", "Hg": "mercury", "Al": "aluminum", "P": "phosphate", "gypsum": "gypsum",
              "NaCl": "halite", "S": "sulfur", "C_graphite": "graphite", "F": "fluorite", "Be": "beryllium", "beryl": "beryllium", "diamond": "diamond", "Pt": "platinum", "PGE": "platinum", "B": "boron", "emerald": "emerald"}
ORE_OF_LAYER = {"V": "vanadinite", "Bi": "bismuthinite", "SiO2": "quartz", "olivine": "peridot", **{g: g for g in ("alum", "tourmaline", "garnet", "topaz", "lapis", "spinel")}}
# Words of the USGS lists, the first that fits.
IN_DEPOSIT_LISTS = [("phosph", "phosphate"), ("fluors", "fluorite"), ("mercury", "mercury"), ("platinum", "platinum"), ("kaolin", "kaolin"), ("marble", "marble"),
                    ("emerald", "emerald"), ("diamond", "diamond")] + [(metal, metal) for metal in SPEAKS_FOR]
IN_MINE_LISTS = [("phosph", "phosphate"), ("platinum", "platinum"), ("chrom", "chromium"), ("bauxite", "aluminum"), ("ilmenite", "titanium"), ("titan", "titanium"),
                 ("borax", "boron"), ("borate", "boron"), ("boron", "boron"), ("fluors", "fluorite"), ("fluorite", "fluorite"), ("mercury", "mercury"), ("potash", "potash"),
                 ("kaolin", "kaolin"), ("marble", "marble"), ("emerald", "emerald"), ("diamond", "diamond"), ("salt", "halite"), ("halite", "halite"), ("coal", "coal"),
                 ("lignite", "coal")] + [(metal, metal) for metal in ("copper", "gold", "tungsten", "lead", "zinc", "silver", "nickel", "manganese", "gypsum", "sulfur",
                                                                     "graphite", "beryllium", "iron", "tin")]
DEPOSIT_LISTS = [("usgs-china", "CHN"), ("usgs-southwest-asia", "SWA"), ("usgs-africa", "AFR")]
# Source, layer, field with the metal, field with the kind of facility, word the mines' kind starts with.
MINE_LISTS = [("usgs-china", "CHN_Mineral_Facilities", "DsgAttr01", "FeatureTyp", "Mines"), ("usgs-africa", "AFR_Mineral_Facilities", "DsgAttr02", "FeatureTyp", "Mines"),
              ("usgs-indo-pacific", "INDOPAC_Mineral_Facilities", "DsgAttr01", "FeatureTyp", "Mines"), ("usgs-latin-america", "MINFAC_LAC", "COMMODITY", "FACTYPE", "M")]

# Which ore of its metal a deposit is, where its list or its type says so.
ORE_OF_LIST = {"usgs-podchrome-2012": "chromite", "usgs-laterite-2011": "nickellaterite", "usgs-gcra-pcu": "porphyry", "usgs-gcra-sedcu": "sediment",
               "lit-placer-general": "placergold", "lit-klondike": "placergold"}
ORE_OF_TYPE = [("native Cu", "nativecopper"), ("porphyry Cu", "porphyry"), ("VMS", "volcanic"), ("sediment-hosted Cu", "sediment"), ("Cu vein", "vein"),
               ("Sn placer", "placertin"), ("placer", "placergold")]
MAY_BE = {"copper": ("porphyry", "volcanic", "sediment", "vein", "nativecopper"), "tin": ("cassiterite", "placertin"), "gold": ("gold", "placergold")}

Deposit = collections.namedtuple("Deposit", "metal lat lon list type name tonnes", defaults=("", "", None))


def place(deposit):
    return {"lat": deposit.lat, "lon": deposit.lon}


def first_fitting(words, text):
    return next((metal for word, metal in words if text and word in text.lower()), None)


def catalogue_deposits():
    """Earth's own catalogue; tonnes: of metal, where its size and grade are known."""
    for d in read_catalogue():
        metal = SYMBOL.get(d["layer"]) or ORE_OF_LAYER.get(d["layer"])
        if metal:
            tonnes = d["mt"] * d["grade"] if d.get("mt") and d.get("grade") else None
            yield Deposit(metal, float(d["lat"]), float(d["lon"]), d["src"], str(d.get("type") or ""), d["name"], tonnes)


def listed_deposits():
    """The deposit lists of the USGS."""
    for folder, region in DEPOSIT_LISTS:
        shapes, facts = read_layer(folder, f"{region}_Mineral_Deposits")
        for point, *names in zip(shapes, facts["DsgAttr01"], facts["DsgAttr02"]):
            for name in names:
                metal = first_fitting(IN_DEPOSIT_LISTS, name)
                if metal:
                    yield Deposit(metal, point.y, point.x, "usgs " + region)
    shapes, facts = read_outlines(next((PUBLISHED / "northeast-asia").rglob("minerals/depos.shp")))
    for shape, metals in zip(shapes, facts["Major_Meta"]):
        middle = shape.centroid
        for symbol in re.split(r"[,; ()]+", metals or ""):
            if symbol in SYMBOL:
                yield Deposit(SYMBOL[symbol], middle.y, middle.x, "north-east asia")


def listed_mines(closed_half=None):
    """The mines of the USGS lists: all, or only the half that was kept closed (True) or used while mending (False)."""
    found = set()
    for folder, layer, metal_in, kind_in, word in MINE_LISTS:
        shapes, facts = read_layer(folder, layer)
        for point, text, kind in zip(shapes, facts[metal_in], facts[kind_in]):
            metal = first_fitting(IN_MINE_LISTS, text) if point is not None and str(kind).startswith(word) else None
            if metal:
                found.add((metal, round(point.y, 4), round(point.x, 4)))
    mines = [Deposit(*mine, "usgs mines") for mine in sorted(found)]
    open_half = np.random.default_rng(HALVES_SEED).random(len(mines)) >= .5
    return [mine for mine, is_open in zip(mines, open_half) if closed_half is None or is_open != closed_half]


def on_earth(deposits):
    return [d for d in deposits if -90 < d.lat < 90 and -180 <= d.lon <= 180]


def tests_a_map(deposit):
    """Deposits listed together with a belt or tract that is drawn in say nothing of that map."""
    of_usgs = deposit.list.startswith("usgs")
    return not (deposit.list == "north-east asia" or of_usgs and deposit.metal in ("copper", "potash") and deposit.list != "usgs mines")


class RecordedGround:
    """Draws recorded deposits into finished maps."""

    def __init__(self, land, maps, places):
        self.land, self.maps, self.places = land, maps, places

    def ore_of(self, deposit):
        """The ore its list or type says; else the one of that metal its ground fits best, the nearer named place deciding between equals."""
        said = ORE_OF_LIST.get(deposit.list) or next((ore for word, ore in ORE_OF_TYPE if word in deposit.type), None)
        may_be = SPEAKS_FOR.get(deposit.metal, (deposit.metal,))
        if said in MAY_BE.get(deposit.metal, may_be):
            return said
        near = self.land.within(place(deposit), SHORE_KM)

        def fit(ore):
            level = self.maps[ore][near].max() if len(near) else 0
            return level, -kilometres_between([place(deposit)], self.places[ore]).min() if self.places.get(ore) else -np.inf
        return may_be[0] if len(may_be) == 1 else max(may_be, key=fit)

    def drawn_in(self, deposits, known):
        """The maps with the one cell of each deposit known: the lists hold thousands of small ones, and do not say how wide a district is. Coal is left out: its mines are many, and its outlines know better how wide a field is."""
        result = {ore: levels.copy() for ore, levels in self.maps.items()}
        for d in on_earth(deposits):
            if d.metal != "coal":
                result[self.ore_of(d)][self.land.nearest(place(d), SHORE_KM)] = known
        return result
