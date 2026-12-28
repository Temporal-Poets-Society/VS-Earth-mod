"""Reads every land cell's rocks once: which kinds (source, family of rock, era) fill it, from the national maps and, for all land, the world maps.

A unit's main rock is the one its description names first. Rare rocks it names later are kept apart as source "part", old crust below sand as "covered".
Writes rock-kinds.npz, a sparse table (land cell by kind) with the share of the cell each kind fills.
"""
import collections, json, re, sys

import numpy as np
import scipy.sparse as sp
from scipy.ndimage import distance_transform_edt

from land_cells import LandCells
from layers import ATLAS, COLS, OUT, ROWS, Layers, numbers_of

sys.stdout.reconfigure(encoding="utf8")

ROCK_KINDS = OUT / "rock-kinds.npz"
LEAST_SHARE = .1                   # a world map's rock that fills less of a cell than this is not counted

ERAS = {"Archean": (4600, 2500), "older Proterozoic": (2500, 1000), "Neoproterozoic": (1000, 539), "Paleozoic": (539, 252), "Mesozoic": (252, 66), "Cenozoic": (66, 0)}
WORLD_ERA = {"Cenozoic": "Cenozoic", "Mesozoic-Cenozoic": "Cenozoic", "Mesozoic": "Mesozoic", "Paleozoic-Mesozoic": "Mesozoic", "Paleozoic": "Paleozoic",
             "Phanerozoic (undivided)": "Paleozoic", "Neoproterozoic": "Neoproterozoic", "Precambrian-Phanerozoic": "Neoproterozoic", "Mesoproterozoic-Neoproterozoic": "older Proterozoic",
             "Mesoproterozoic": "older Proterozoic", "Paleoproterozoic-Mesoproterozoic": "older Proterozoic", "Paleoproterozoic": "older Proterozoic",
             "Proterozoic (undivided)": "older Proterozoic", "Archean-Paleoproterozoic": "Archean", "Archean": "Archean", "Eoarchean": "Archean", "Precambrian (undivided)": "older Proterozoic"}
WORLD_FAMILY = {"Unconsolidated": "loose", "Basic volcanic": "basalt", "Siliciclastic": "sandstone-shale", "Basic plutonic": "gabbro-diorite", "Mixed sed": "mixed",
                "Carbonate": "limestone", "Acid volcanic": "rhyolite-tuff", "Metamorphic": "metamorphic", "Acid plutonic": "granite", "Intermediate volcanic": "andesite",
                "Pyroclastics": "rhyolite-tuff", "Intermediate plutonic": "gabbro-diorite", "Evaporites": "evaporite"}
WORDS = [("iron-formation", r"iron[- ]?(formation|stone)|\bBIF\b|banded iron|itabirit|jaspilit|taconit|ferrífer|formac[oõ]es ferr"),
         ("ocean-floor", r"ophiolit|serpentin|peridotit|harzburgit|dunit|lherzolit|ultramafi|ultrabasic|ultramáfic|ultrabásic|pyroxenit"),
         ("greenstone", r"greenstone|komatiit|rochas? verdes|roches vertes|metabasalt|metavolcan"),
         ("evaporite", r"evaporit|gyps|anhydrit|halit|rock salt|\bsalt\b|potash|yeso|\bsel\b"),
         ("marble", r"marble|marmor|mármol|marbre"),
         ("gneiss", r"gneiss|migmatit|granulit|gnais|charnockit"),
         ("schist-slate", r"schist|slate|phyllit|micaschist|esquisto|filito|pizarra|quartzit|metased"),
         ("chalk", r"chalk|craie|kreide|creta\b"),
         ("limestone", r"limestone|dolomit|dolostone|carbonate|caliza|calcaire|calcário|kalk|marl"),
         ("granite", r"granit|granodior|monzogran|leucogran|pegmatit|aplit|syenit|monzonit"),
         ("gabbro-diorite", r"gabbro|diorit|tonalit|norit|anorthosit|diabase|dolerit|mafic intrus"),
         ("basalt", r"basalt|mafic volc|spilit|tholei"),
         ("rhyolite-tuff", r"rhyolit|tuff|ignimbrit|dacit|felsic volc|pyroclast|acid volc|obsidian"),
         ("andesite", r"andesit|trachy|volcan|lava"),
         ("sandstone-shale", r"sandstone|shale|siltstone|claystone|mudstone|conglomer|molasse|flysch|clastic|arenit|arenisca|grès|lutit|argil"),
         ("loose", r"\bsand\b|gravel|clay|silt|alluvi|diamict|till\b|loess|dune|peat|lacustr|unconsolidated|surficial|terrace dep|fan or talus|valley floor|loose")]
WORDS = [(family, re.compile(words, re.I)) for family, words in WORDS]
BY_CLASS = {"carbonate": "limestone", "siliciclastic": "sandstone-shale", "plutonic": "granite", "volcanic": "andesite", "metamorphic": "schist-slate", "metasedimentary": "schist-slate",
            "evaporite": "evaporite", "metaigneous": "gneiss", "metavolcanic": "greenstone", "sedimentary": "mixed", "regolith": "loose"}
# What the world's regional rock map says of rare rocks: family, how its classes start.
REGIONAL = [("ocean-floor", ("Basalt: ophiolite",)), ("greenstone", ("Basalt with schist",)), ("marble", ("White marble",)), ("chalk", ("Chalk",)),
            ("layered-intrusion", ("Basalt (gabbro): layered",)), ("flood-basalt", ("Basalt: flood",)),
            ("evaporite", ("Claystone (mudstone) with gypsum", "Claystone (mudstone): evap", "Limestone with gypsum"))]
# Ores that form in the soil itself, so the soil map tells of them what no rock map does.
SOILS = {"wet-ground": ("Histosols", "Gleysols", "Stagnosols", "Planosols", "Podzols", "Albeluvisols"),          # standing water drops its iron: bog ore
         "tropical-ground": ("Ferralsols", "Plinthosols", "Nitisols", "Acrisols", "Lixisols"),                    # rain of ages leaves only alumina, iron and clay
         "salt-ground": ("Solonchaks", "Solonetz", "Gypsisols")}                                                  # water dries up and leaves its salt
OLD_CRUST_ERAS = ("Archean", "older Proterozoic", "Neoproterozoic")
RARE = ("ocean-floor", "iron-formation", "evaporite", "marble", "greenstone", "chalk")
OLD_MILLION_YEARS = 1000           # dark rock from the mantle older than this is no ocean floor, but the melt of a hotter Earth
LITTLE_OF_IT = re.compile(r"minor ?\{[^}]*\}|\b(minor|local|locally|some|rare|subordinate)\b[^,;|.]*", re.I)
OPHIOLITE = re.compile(r"ophiolite (complex|m[eé]lange)", re.I)


class RockKinds:
    """The table, read back. share: land cell by kind; kinds: (source, family, era) of each column."""

    def __init__(self):
        table = np.load(ROCK_KINDS)
        self.share = sp.csr_matrix((table["data"], table["indices"], table["indptr"]), table["shape"])
        self.kinds = [tuple(str(word) for word in kind) for kind in table["kinds"]]


def era_of(oldest, youngest):
    """The era most of this age lies in."""
    if oldest is None:
        return None
    shared = {era: min(oldest, start) - max(youngest or 0, end) for era, (start, end) in ERAS.items()}
    best = max(shared, key=shared.get)
    return best if shared[best] >= 0 else None


def families_of(unit):
    """(main family, rare families it also names) of a unit on a national map."""
    text = LITTLE_OF_IT.sub(" ", "|".join(unit["text"].split("|")[:3]))          # later fields name the region and the source
    first = {family: found.start() for family, words in WORDS if (found := words.search(text))}
    if not first:
        return BY_CLASS.get(unit["type"]), []
    main = "ocean-floor" if OPHIOLITE.search(text) else min(first, key=first.get)

    def by_age(family):
        return "old-ultramafic" if family == "ocean-floor" and (unit["youngest"] or 0) > OLD_MILLION_YEARS else family
    return by_age(main), [by_age(family) for family in first if family in RARE and family != main]


class Table:
    """Gathers (land cell, kind, share)."""

    def __init__(self):
        self.kinds, self.parts = {}, []

    def kind(self, *names):
        return self.kinds.setdefault(names, len(self.kinds))

    def add(self, cells, kinds, shares):
        self.parts.append((cells, np.broadcast_to(kinds, len(cells)).copy(), shares))


def add_national_maps(table, layers, land):
    cell, unit, facts = layers.national_units
    number = np.full(ROWS * COLS, -1)
    number[land.cell] = np.arange(len(land))
    main, rare = np.full(max(facts) + 1, -1), collections.defaultdict(list)
    for code, words in facts.items():
        (family, others), era = families_of(words), era_of(words["oldest"], words["youngest"])
        if family and era and not (family == "loose" and era != "Cenozoic"):
            main[code] = table.kind("map", family, era)
        for other in others if era else ():
            rare[table.kind("part", other, era)].append(code)
    units_in = np.bincount(cell, minlength=ROWS * COLS)
    on_land = number[cell] >= 0
    named = on_land & (main[unit] >= 0)
    table.add(number[cell[named]], main[unit[named]], 1 / units_in[cell[named]])
    for kind, codes in rare.items():
        named = on_land & np.isin(unit, codes)
        table.add(number[cell[named]], kind, 1 / units_in[cell[named]])


class WorldMap:
    """One class map of the atlas, as shares of each land cell."""

    def __init__(self, name, land):
        self.labels = [c["label"] for c in json.loads((ATLAS / f"{name}.json").read_text(encoding="utf8"))["classes"]]
        image = numbers_of(name)
        finer = image.shape[0] // ROWS
        self.image, self.land = image.reshape(ROWS, finer, COLS, finer), land

    def share(self, belongs):
        """How much of each land cell lies in the classes whose label belongs."""
        numbers = [i + 1 for i, label in enumerate(self.labels) if belongs(label)]
        return self.land.of(np.isin(self.image, numbers).mean((1, 3), dtype=np.float32))


def add_world_maps(table, layers, land):
    """The world rock map with the commonest era of each cell, and the rare rocks of the regional map."""
    eras = WorldMap("rock-era", land)
    by_era = np.stack([eras.share(lambda label: WORLD_ERA[label] == era) for era in ERAS])
    era_here = np.where(by_era.max(0) > 0, by_era.argmax(0), -1)

    def add(family, share, source="world"):
        for i, era in enumerate(ERAS):
            cells = np.flatnonzero((share > LEAST_SHARE) & (era_here == i))
            table.add(cells, table.kind(source, family, era), share[cells])
    rocks = WorldMap("rock-litho-30s", land)
    for family in sorted(set(WORLD_FAMILY.values())):
        starts = tuple(start for start, f in WORLD_FAMILY.items() if f == family)
        add(family, rocks.share(lambda label: label.startswith(starts)))
    add_old_crust_below_sand(add, rocks.share(lambda label: label.startswith("Unconsolidated")), era_here)
    dark = rocks.share(lambda label: label.startswith(("Basic plutonic", "Basic volcanic", "Metamorphic")))
    add("ocean-floor", dark * land.of(layers.world("rock-provinces", "Ophiolite")))          # the map marks whole belts with pieces of ocean floor; only their dark rock can be one
    for family, starts in REGIONAL:
        add(family, land.of(layers.world("rock-regional", *starts)).astype(np.float32))
    add_rock_below_ice(table, layers, land, rocks, era_here)
    return rocks.share(lambda label: label.startswith("Unconsolidated"))


def add_old_crust_below_sand(add, sand, era_here):
    """The age map tells of the bedrock. Where it is Precambrian and the world rock map shows sand, the sand is a thin cover on old crust, which is folded and baked
    rock: it counts beside the sand. National maps that show bedrock there show Precambrian rock, and ores are named there two thirds as often as on bare old
    crust (CHECKS.md): so it is a source of its own, with its own worth, and does not thin out what bare crust has shown."""
    old = np.isin(era_here, [i for i, era in enumerate(ERAS) if era in OLD_CRUST_ERAS])
    add("metamorphic", np.where(old, sand, 0), "covered")


def add_rock_below_ice(table, layers, land, rocks, era_here):
    """Where the world map shows no rock, mostly near the edge of the ice, the rock the game has there: that of the nearest bare ground, with its era."""
    grid = land.on_grid(era_here, -1)
    row, col = distance_transform_edt(grid < 0, return_distances=False, return_indices=True)
    era, below = land.of(grid[row, col]), land.of(layers.rock_class)
    covered = rocks.share(lambda label: label.startswith(tuple(WORLD_FAMILY))) <= LEAST_SHARE
    for label in rocks.labels:
        family = next((family for start, family in WORLD_FAMILY.items() if label.startswith(start)), None)
        for i, name in enumerate(ERAS) if family else ():
            cells = np.flatnonzero(covered & (below == label[-3:-1]) & (era == i))
            table.add(cells, table.kind("world", family, name), np.ones(len(cells), np.float32))


def add_soils(table, land):
    soils = WorldMap("soil-groups", land)
    for name, groups in SOILS.items():
        share = soils.share(lambda label: label in groups)
        cells = np.flatnonzero(share > LEAST_SHARE)
        table.add(cells, table.kind("world", name, "Cenozoic"), share[cells])


def soften_young_beds(table, loose_share):
    """Young beds under a plain of loose ground are soft: no veins, whatever one map calls them."""
    soft = [table.kinds[k] for k in (("map", "sandstone-shale", "Cenozoic"), ("map", "mixed", "Cenozoic")) if k in table.kinds]
    loose = table.kind("map", "loose", "Cenozoic")
    for cells, kinds, _ in table.parts:
        kinds[np.isin(kinds, soft) & (loose_share[cells] > .5)] = loose


def main():
    layers, table = Layers(), Table()
    land = LandCells(layers)
    add_national_maps(table, layers, land)
    loose_share = add_world_maps(table, layers, land)
    add_soils(table, land)
    soften_young_beds(table, loose_share)
    cells, kinds, shares = (np.concatenate(column) for column in zip(*table.parts))
    share = sp.coo_matrix((shares.astype(np.float32), (cells, kinds)), (len(land), len(table.kinds))).tocsr()
    np.savez(ROCK_KINDS, data=share.data, indices=share.indices, indptr=share.indptr, shape=share.shape, kinds=np.array(list(table.kinds)))
    print(f"{len(table.kinds)} kinds of rock, {share.nnz} shares of land cells")


if __name__ == "__main__":
    main()
