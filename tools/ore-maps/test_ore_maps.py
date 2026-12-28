"""Puts mistakes in and sees the rules catch them. Runs in seconds on small made-up ground; only the checks of the Soviet basins and the mine lists read data."""
import json, sys, tempfile, types
from pathlib import Path

import numpy as np
import scipy.sparse as sp
from PIL import Image

HERE = Path(__file__).parent
sys.path[:0] = [str(HERE), str(HERE / "checks")]
import bare_islands, guessed_belts, known_places, ores
import layers as source_maps
import read_known_places as reader
import coal_beds, read_argentina, read_national_maps, read_rock_kinds
from coal_surveys import read_soviet_basins
from land_cells import LandCells, kilometres_between
from layers import COLS, ROWS, Layers, within, without_gaps
from lift import Lift
from likely_ground import LikelyGround
from map_seams import MapSeams, straight_edges
from ore_levels import CANNOT, KNOWN, LIKELY, POSSIBLE, Ground, OreLevels, together
from recorded_deposits import Deposit, RecordedGround, listed_mines, tests_a_map
from yardstick import odds

failed = 0


def check(what, ok, seen=""):
    global failed
    failed += not ok
    print(("ok   " if ok else "FAIL ") + what + (f" ({seen})" if seen != "" else ""))


def box(south, north, west, east):
    """A grid with this box marked."""
    grid = np.zeros((ROWS, COLS), bool)
    grid[int((90 - north) * 10):int((90 - south) * 10), int((west + 180) * 10):int((east + 180) * 10)] = True
    return grid


def named(lat, lon, ore="gold", radius=10, size=2, models=("claude", "codex"), sure=0, **more):
    return {"ore": ore, "country": "X", "name": f"{lat},{lon}", "lat": lat, "lon": lon, "radius": radius, "size": size, "models": list(models), "sure": sure, **more}


def world_of(south, north, west, east):
    """Land in this box alone."""
    grid, layers = box(south, north, west, east), Layers.__new__(Layers)
    layers.land = types.SimpleNamespace(area=grid.astype(float), country=np.zeros((ROWS, COLS), int), codes=["AAA"])
    return layers


# One made-up country of 20 by 20 degrees on the equator, its western half granite, its eastern half limestone; a second country north of it.
ground = box(-10, 10, 0, 20) | box(10, 20, 0, 20)
layers = Layers.__new__(Layers)
layers.land = types.SimpleNamespace(area=ground.astype(float), country=np.where(box(10, 20, 0, 20), 1, 0), codes=["AAA", "BBB"])
land = LandCells(layers)
seams = MapSeams(land)

# ---------- places on the grid
marked = np.zeros((ROWS, COLS), bool)
marked[399, 1900] = True
near = within(marked, 25)
check("25 km reaches 2 cells north at 50 degrees and 3 cells east", near[397, 1900] and not near[396, 1900] and near[399, 1903] and not near[399, 1904])
edge = np.zeros((ROWS, COLS), bool)
edge[899, 3599] = True
check("nearness crosses the edge of the world map", bool(within(edge, 25)[899, 0]))
cells = land.within({"lat": 0.05, "lon": 10.05}, 12)
check("a place reaches the cells beside its own, and no farther", len(cells) == 5, len(cells))
check("distance counts across the date line", abs(kilometres_between([{"lat": 0, "lon": 179.9}], [{"lat": 0, "lon": -179.9}])[0, 0] - 22.2) < .1)

high = LandCells(world_of(75, 84, -120, -60))
wide = high.within({"lat": 79.5, "lon": -90}, 170)
check("FAULT a wide circle in the far north keeps its sides", high.lon[wide].max() - high.lon[wide].min() > 16, f"{high.lon[wide].max() - high.lon[wide].min():.1f} degrees")
denmark, spot = LandCells(world_of(50, 60, 5, 15)), {"lat": 55.05, "lon": 10.099}
all_near = (np.hypot((denmark.lat - 55.05) * 111, (denmark.lon - 10.099) * 111 * np.cos(np.radians(55.05))) <= 16).sum()
check("FAULT no cell inside the reach is passed over", len(denmark.within(spot, 16)) == all_near, f"{len(denmark.within(spot, 16))} of {all_near}")
check("FAULT a place between the middles of cells still marks one", land.circles([{"lat": 0, "lon": 10}], lambda p: 5).sum() == 1)

square = lambda west, south, size: [(west, south), (west + size, south), (west + size, south + size), (west, south + size), (west, south)]
world = Layers.__new__(Layers)
world.land = types.SimpleNamespace(area=np.ones((ROWS, COLS)))
outlined = lambda *polygons: world.outlined({"type": "Polygon", "coordinates": rings} for rings in polygons)
drawn = outlined([square(10, 10, 10), square(13, 13, 4)])
check("an outline keeps its hole", bool(drawn[780, 1920]) and not drawn[750, 1950])
drawn = outlined([square(178, 10, 5)])
check("an outline past the date line goes on at the other edge", bool(drawn[780, 3590]) and bool(drawn[780, 20]) and not drawn[780, 40])
check("an outline does not fill cells it only touches", int(outlined([square(10.08, 10.08, .24)]).sum()) == 4)
check("an outline smaller than a cell still marks one", outlined([square(10.01, 10.01, .02)]).sum() == 1)
parcels = lambda gap: outlined([square(10, 10, .5)], [square(10.5 + gap, 10, .5)])
closed = [int((without_gaps(parcels(gap), 12) & ~parcels(gap)).sum()) for gap in (.1, 1)]
check("a narrow gap between parcels closes, open ground does not", closed[0] > 0 and closed[1] == 0, closed)

# ---------- rocks
picture = Image.new("I", (60, 60), 0)
read_national_maps.draw_polygon(picture, [square(20, 20, 20)], 7)
read_national_maps.draw_polygon(picture, [square(5, 5, 50), square(15, 15, 30)[::-1]], 9)
check("a rock unit leaves what lies in its hole", picture.getpixel((30, 30)) == 7 and picture.getpixel((8, 30)) == 9 and picture.getpixel((17, 30)) == 0)
outer, hole = [[0, 0], [9, 0], [9, 9], [0, 9]], [[3, 3], [3, 6], [6, 6], [6, 3]]
check("rings that run the other way are holes of the ring before", [len(p) for p in read_national_maps.polygons([outer, hole, outer])] == [2, 1])
unit = lambda text, youngest=100, oldest=120, kind="": {"text": text, "type": kind, "youngest": youngest, "oldest": oldest}
families = read_rock_kinds.families_of
check("the rock named first is the main one, rare ones are kept beside it", families(unit("sandstone with gypsum beds | |")) == ("sandstone-shale", ["evaporite"]))
check("a rock that is only a minor part does not count", families(unit("sandstone, minor gypsum | |"))[1] == [])
check("mantle rock older than 1000 million years is no ocean floor", families(unit("serpentinite", 1800, 2000))[0] == "old-ultramafic" and families(unit("serpentinite"))[0] == "ocean-floor")
check("the era is the one that holds most of the age", read_rock_kinds.era_of(300, 100) == "Mesozoic" and read_rock_kinds.era_of(None, None) is None)
known_families = set(read_rock_kinds.WORLD_FAMILY.values()) | {f for f, _ in read_rock_kinds.WORDS} | set(read_rock_kinds.BY_CLASS.values()) | {f for f, _ in read_rock_kinds.REGIONAL} | set(read_rock_kinds.SOILS) | {"old-ultramafic"}
unknown = {(ore, f) for ore, (_, words, _, _) in ores.ORES.items() for f in words.split() if f not in known_families}
check("FAULT every family in the ore table is one the maps can give", not unknown, unknown or "")
both_beds = [ore for ore, (_, words, _, _) in ores.ORES.items() if {"sandstone-shale", "limestone"} <= set(words.split()) and "mixed" not in words.split()]
check("FAULT an ore that both sandstone and limestone hold is held by beds of both by turns", not both_beds, both_beds or "")
check("copper beds of the Proterozoic may be baked, younger ones and other ores' rocks are as the table says",
      [ores.holds(ore, "metamorphic", era) for ore, era in (("sediment", "Neoproterozoic"), ("sediment", "Archean"), ("sediment", "Paleozoic"), ("halite", "Neoproterozoic"))] == [True, False, False, False])
added = []
read_rock_kinds.add_old_crust_below_sand(lambda family, share, source: added.append((source, family, share.tolist())), np.array([.9, .9, .9, 0]), np.array([0, 2, 5, 0]))
check("FAULT sand on Precambrian crust is a cover, sand on young beds is not", added == [("covered", "metamorphic", [.9, .9, 0, 0])], added)
lists = [ores.NOT_UNDER_ICE, ores.OLD_CRUST, ores.WASHED_OUT, ores.SMALL_BODIES, ores.IN_BEDS, ores.ONLY_A_PATTERN, ores.NOT_FORETOLD, ores.FRIENDS]
check("FAULT no rule for an ore that does not exist", all(ore in ores.ORES for rule in lists for ore in rule))

# ---------- named places
say = lambda model, lat, lon, ore="lignite", radius=20, sure=0: named(lat, lon, ore, radius, sure=sure) | {"model": model, "name": model}
joined = lambda *answers: sorted(len(g) for g in reader.bring_together(answers))
check("two models that name one field agree", joined(say("claude", 50, 10), say("codex", 50.3, 10)) == [2])
check("FAULT one model naming a field twice is no agreement", joined(say("claude", 50, 10), say("claude", 50.3, 10)) == [1, 1])
check("FAULT far fields or other ores do not agree", joined(say("claude", 50, 10), say("codex", 52, 10), say("gemini", 50, 10, "anthracite")) == [1, 1, 1])
across = reader.as_place([say("claude", 0, 179.9), say("codex", 0, -179.9)], [])
check("FAULT two answers on both sides of the date line do not meet in Africa", abs(across["lon"]) == 180, across["lon"])
two, wide = [say("claude", 50, 10), say("claude", 50.3, 10)], say("gemini", 50.1, 10, radius=45)
check("one wide answer names both places inside it", [reader.who_names([a], [*two, wide]) for a in two] == [["claude", "gemini"]] * 2)
check("two models or a source make a place known; one that doubts counts for nothing",
      [known_places.trust(named(0, 0, models=m, sure=s)) for m, s in ((("claude", "codex"), 2), (("source",), 0), (("claude",), 1), (("claude",), 2))] == [1, 1, .5, 0])
source = {"ore": "gold", "country": "X", "name": "mine", "lat": 0., "lon": 10., "radius": 10, "size": 1}
check("a written source takes the place of one model's word, and stands beside two", [len(reader.with_confirmed([named(0, 10, models=m)], [source])) for m in (("claude",), ("claude", "codex"))] == [1, 2])

# ---------- lift and likely ground
east = land.lon > 10
rocks = types.SimpleNamespace(kinds=[("map", "granite", "Paleozoic"), ("map", "limestone", "Paleozoic")], share=sp.csr_matrix(np.c_[~east, east].astype(np.float32)))
places = [named(lat, lon) for lat in (-6, -3, 0, 3) for lon in (3, 5, 7)]
lift = Lift(land, rocks, places)
both = Ground(np.array([0, 1]), [np.ones(len(land), bool)] * 2)
worth = lift.of(both, places)
check("rock with places on it is worth more than rock without", worth[~east].mean() > 5 * max(worth[east].mean(), .01), f"{worth[~east].mean():.1f} against {worth[east].mean():.2f}")
at = lambda lat, lon: np.hypot(land.lat - lat, land.lon - lon).argmin()
check("the worth falls away from the places", worth[at(0, 5)] > worth[at(18, 5)])
one = [named(0, 5)]
alone = lift.one_place_is_no_pattern(lift.of(both, one), lift.of_rock_alone(both, one), one)
check("FAULT one place alone does not make its whole surroundings rich", alone[at(0, 5)] < lift.of(both, one)[at(0, 5)])
long = LandCells(world_of(-5, 5, 0, 90))
granite = types.SimpleNamespace(kinds=rocks.kinds[:1], share=sp.csr_matrix(np.ones((len(long), 1), np.float32)))
gold, tin = ([named(lat, lon + d, ore) for lat in (-3, 0, 3) for d in (-2, 0, 2)] for lon, ore in ((5, "gold"), (85, "tin")))          # both ends are searched, but only one has gold; nobody looked in the middle
three = Lift(long, granite, gold + tin)
all_of_it = Ground(np.array([0]), [np.ones(len(long), bool)])
shown = three.of(all_of_it, gold, three.what_the_region_shows(all_of_it, gold))
where = lambda lon: np.hypot(long.lat, long.lon - lon).argmin()
check("FAULT rock that a searched region has without the ore is worth less there than where nobody looked", shown[where(85)] < .7 * shown[where(45)], f"{shown[where(85)]:.2f} against {shown[where(45)]:.2f}")
region_of = lambda with_gold, with_tin: Lift(long, granite, with_gold + with_tin).what_the_region_shows(all_of_it, with_gold)
at_lon = lambda lift_of, region, lon: lift_of.on_cells(region)[where(lon)]
check("FAULT land that few have searched is not spoken against", at_lon(three, region_of(gold, tin), 85) < .7 and at_lon(three, region_of(gold, tin), 45) > .99)
few = [{**p, "ore": "gold"} for p in tin]                  # the far end has nine places of gold where its rock promises more
check("FAULT a region that plainly has the ore is not spoken against", at_lon(three, region_of(gold * 3 + few, tin * 2), 85) > .99)
rules = LikelyGround(land, lift, seams)
crowd = rules.no_region_is_all_hotspot(2 + np.random.default_rng(1).random(len(land)), .35)
inner = (np.abs(land.lon - 10) < 5) & (np.abs(land.lat) < 5)
check("FAULT no region is all likely, however rich", .25 < land.area[inner & (crowd > 0)].sum() / land.area[inner].sum() < .45, f"{(crowd > 0)[inner].mean():.0%}")
doubts = rules.doubted(crowd, np.where(east, crowd, crowd * .1), .2)
check("FAULT ground the region speaks against is taken away, and only that", doubts[~east].any() and not doubts[east].any())
chosen = rules.choose(worth, lift.of_rock_alone(both, places), ~east, .1)
check("likely ground keeps to its share of the land and to the rock that can hold the ore", .02 < land.share(chosen) <= .11 and not chosen[east].any(), f"{land.share(chosen):.1%}")

# ---------- seams between maps
block = land.of(box(-5, 5, 5, 15))
check("a straight edge is found", len(seams.straight(block)[1]) == 4, len(seams.straight(block)[1]))
check("FAULT a sheet's straight edge is drawn wavy", not seams.straight(seams.wavy_where_straight(block))[1])
coast = straight_edges(land.on_grid(np.ones(len(land), np.int8), -1))[1]
check("a straight coast is no seam", not coast)
south = land.country == 0
check("ground that stops at a border is found, ground across it is not", len(seams.borders.stepped(land.on_grid(south, False))) > 5 and not len(seams.borders.stepped(land.on_grid(block, False))))
fence = land.of(box(0, 10, 0, 20))
check("FAULT a patch shaped like a map sheet is dropped, unless a known place lies in it",
      seams.fenced_by_maps(fence, np.zeros(len(land), bool)).any() and not seams.fenced_by_maps(fence, fence & (land.lon < 1)).any())

# ---------- levels
levels = OreLevels(layers, land, rocks, {}, {"magnetite": [named(-2, 4, "magnetite", 20), named(2, 6, "magnetite", 200), named(-5, 15, "magnetite", 20, models=("claude",), sure=2)]})
own, _ = levels.places_of("magnetite")
check("a place one model doubts is not used", len(own) == 2)
check("a known place marks no more than its size allows", levels.known_ground(own)[at(-2, 4)] and land.share(levels.known_ground(own)) < land.share(land.circles(own, lambda p: p["radius"])))
check("a rare ore gets little likely ground", levels.land_share(own) <= 2 * .0006)
whole = together(seams, ~east, block & ~east, land.circles([own[0]], known_places.known_radius))
check("known ground is never hidden by the other levels, and all four levels are used", whole[at(-2, 4)] == KNOWN and set(whole) == {CANNOT, POSSIBLE, LIKELY, KNOWN})
maps = {ore: np.zeros(len(land), np.uint8) for ore in ("gold", "placergold", "magnetite", "hematite", "limonite", "coal")}
maps["hematite"][east] = LIKELY
deposits = [Deposit("iron", .05, 15.05, "a list"), Deposit("iron", .05, 5.05, "a list"), Deposit("gold", .05, 4.05, "lit-placer-general"), Deposit("coal", .05, 3.05, "a list")]
drawn = RecordedGround(land, maps, {"limonite": [named(0, 5)]}).drawn_in(deposits, KNOWN)
seen = {ore: int((levels == KNOWN).sum()) for ore, levels in drawn.items() if (levels == KNOWN).any()}
check("a recorded deposit marks its own cell: in the ore its list names, its ground fits, or the nearest named place has; coal is left out",
      seen == {"hematite": 1, "limonite": 1, "placergold": 1}, seen)
check("FAULT a deposit published with a belt drawn in does not test that ore", not tests_a_map(Deposit("gold", 0, 0, "north-east asia")) and not tests_a_map(Deposit("copper", 0, 0, "usgs CHN"))
      and tests_a_map(Deposit("copper", 0, 0, "usgs mines")))
check("odds of finding no more than chance are 1", abs(odds(.3, .3) - 1) < 1e-9 and odds(.6, .3) > 3)

# ---------- guessed belts
belts = guessed_belts.read_belts()
check("every guessed belt names ores of the table, families the maps can give, its reason and who writes of it",
      all(set(b["ores"]) <= set(ores.ORES) and set(b["rock"].split()) <= known_families and len(b["reason"]) > 60 and len(b["source"]) > 40 and len(b["line"]) > 1 for b in belts))
levels.guessed = {"halite": [guessed_belts.Belt(block, [])], "magnetite": [guessed_belts.Belt(block, [])], "obsidian": [guessed_belts.Belt(block, ["granite"])]}
levels.places |= {"halite": [], "obsidian": []}
seen = {ore: levels.of(ore, foretold=False) for ore in ("halite", "magnetite", "obsidian")}
check("a guessed belt is likely where its rock can hold the ore, by the table or by the belt's own word", (seen["halite"][block & east] == LIKELY).mean() > .8 and (seen["obsidian"][block & ~east] == LIKELY).mean() > .8)
check("FAULT it is never known, and marks no rock that cannot hold the ore, but for the wavy edge",
      (seen["halite"] < KNOWN).all() and not (seen["halite"][land.lon < 9] >= LIKELY).any() and not (seen["obsidian"][land.lon > 11] >= LIKELY).any())
strip = {"line": [[0, 2], [0, 18]], "km": 60}
wide = np.array([(guessed_belts.cells_of(land, rules.swelling, strip) & (np.abs(land.lon - lon) < .06)).sum() for lon in np.arange(3, 17) + .05])
check("FAULT its outline swells and thins, and is no ruler's strip", wide.max() > 1.5 * wide.min() > 0, f"{wide.min()} to {wide.max()} cells wide")

# ---------- bare islands
sea = np.zeros((ROWS, COLS), bool); isle, donor, granite = sea.copy(), sea.copy(), sea.copy()
isle[900:903, 2500:2503] = True; donor[950:956, 2600:2606] = True; granite[952:954, 2602:2604] = True
islands = bare_islands.Islands.__new__(bare_islands.Islands)
islands.number, islands.count = bare_islands.label(isle | donor, np.ones((3, 3)))
rock = np.where(granite, "pa", np.where(donor, "vb", "")); rock[901, 2501] = "pa"
islands.rock, islands.some_ore = rock != "", donor & ~box(-5.15, -5.05, 80, 80.2)
islands.km2, islands.is_bare = np.array([0., 900, 3600]), np.array([False, True, False])
nothing = np.full((ROWS, COLS), "", "<U2")
lender = bare_islands.lend(islands, rock, nothing)
lat, lon = 90 - (901 + .5) / 10, (2501 + .5) / 10 - 180
rows = [{"box": [lat - .3, lat + .3, lon - .06, lon + .3], "rock": "pa"}, {"box": [lat - 1, lat + 1, lon - 1, lon + 1], "rock": "vb", "parts": [{"rock": "pa", "lat": lat + .1, "lon": lon - .1, "km": 2}]}]
published = bare_islands.published_rock(rows); by_table = bare_islands.lend(islands, rock, published)
check("FAULT the first row of the table that holds a cell decides, and a part lies in its circle alone",
      (published[900:903, 2500:2503] == [["pa", "pa", "pa"], ["vb", "pa", "pa"], ["vb", "pa", "pa"]]).all(), published[900:903, 2500:2503].tolist())
check("FAULT an island whose rock is published borrows from that rock alone", (rock.ravel()[by_table[isle]] == published[isle]).all())
check("FAULT every cell of a bare island borrows, the other island none", (lender[isle] >= 0).all() and (lender[~isle] < 0).all())
check("FAULT it borrows only from land that can hold ore", islands.lenders().ravel()[lender[isle]].all())
check("FAULT a cell whose rock is mapped borrows from the same rock, as the game keeps its rock", granite.ravel()[lender[901, 2501]])
islands.km2[2] = 1e6
check("land as large as a continent does not lend to islands", not islands.lenders().any())

# ---------- Argentina's own map, in Spanish
argentine = lambda rocks, name="", ambient="", oldest="Jurásico", youngest="Jurásico": read_argentina.unit_of(
    {"litologia": rocks, "nombre": name, "ambiente": ambient, "edad_inf": oldest, "edad_sup": youngest})
spanish = {"Areniscas, pelitas, evaporitas": ("sandstone-shale", ["evaporite"]), "Arenas y limos": ("loose", []), "Gneises, mármoles": ("gneiss", ["marble"]),
           "Riolitas y tobas": ("rhyolite-tuff", []), "Diamictitas": ("sandstone-shale", []), "Filitas y cuarcitas": ("schist-slate", []), "Rocas ultramáficas": ("ocean-floor", [])}
wrong = {rocks: families(argentine(rocks)) for rocks, right in spanish.items() if families(argentine(rocks)) != right}
check("Argentina's rocks are read in Spanish, the one named first as the main one", not wrong, wrong or "")
check("and its ages as million years", (argentine("", oldest="Cámbrico", youngest="Ordovícico")["oldest"], argentine("", oldest="Cámbrico", youngest="Ordovícico")["youngest"]) == (539, 444))
beds = [bool(coal_beds.ONLAND.search(argentine("Areniscas", ambient=text)["text"])) for text in ("Continental fluvial. Cuenca de antepaís", "Plataforma siliciclástica. Cuenca de rift continental")]
check("FAULT a sea bed in a continental basin is no land bed", beds == [True, False], beds)
known_words = {f["properties"]["litologia"]: families(read_argentina.unit_of(f["properties"]))[0] for f in json.loads(read_argentina.FILE.read_text(encoding="utf8"))["features"] if f["properties"]["sigla"] not in read_argentina.NO_ROCK}
check("FAULT every rock unit of the map gives a rock (reads the survey's file)", len(known_words) > 200 and all(known_words.values()), [w for w, family in known_words.items() if not family] or len(known_words))

# ---------- maps that Earth must not use
def refused(read):
    try:
        read()
    except source_maps.refuse.__globals__["LeftOutMapRead"] as error:
        return str(error)
    return ""


with tempfile.TemporaryDirectory() as folder:
    kept = source_maps.NATIONAL_UNITS
    source_maps.NATIONAL_UNITS = Path(folder) / "units.npz"
    np.savez_compressed(source_maps.NATIONAL_UNITS, cell=np.array([5, 5]), unit=np.array([1, 2]))
    said = []
    for source in (190, 43):
        source_maps.NATIONAL_UNITS.with_suffix(".json").write_text(json.dumps({"1": {"source": read_argentina.SOURCE}, "2": {"source": source}}), encoding="utf8")
        said.append(refused(lambda: Layers().national_units))
    source_maps.NATIONAL_UNITS = kept
check("FAULT rock units with one map in them that Earth must not use are not read, and the others are", "Macrostrat 190" in said[0] and said[1] == "", said[0][:90])
check("FAULT neither is a rock set that names one, whatever way the number is written", all(refused(lambda: source_maps.refuse({text}, "a rock set")) for text in ("41", 125, "1087")) and not refused(lambda: source_maps.refuse({"133", 12}, "a rock set")))

# ---------- files
reserves = [has_reserves for _, has_reserves in read_soviet_basins()]
check("Soviet basins: counted reserves and estimates are told apart (reads the survey's files)", (len(reserves), sum(reserves)) == (579, 204))
halves = [len(listed_mines(closed_half=closed)) for closed in (False, True)]
check("FAULT the open and the closed half of the mines are not mixed up (reads the mine lists)", halves == [1202, 1338], halves)
page = (HERE / "README.md").read_text(encoding="utf8")
missing = [f.name for f in [*HERE.glob("*.py"), *(HERE / "checks").glob("*.py")] if f.name not in page]
check("every file has its line on the page", not missing, missing or "")
listed = {p["ore"] for topic in known_places.KNOWN_PLACES.glob("*.json") if topic.stem != "coal" for p in json.loads(topic.read_text(encoding="utf8"))["places"]}
check("FAULT every ore of the table has named places, and no list names an ore without a rule", listed == {*ores.ORES, *ores.NO_ROCK_TELLS}, sorted(listed ^ {*ores.ORES, *ores.NO_ROCK_TELLS}) or "")
check("every place list is under 1 MB, as Earth's folder rules ask", all(f.stat().st_size < 1e6 for f in known_places.KNOWN_PLACES.glob("*.json")))
print(f"{'FAILED' if failed else 'passed'}: {failed} failed")
sys.exit(1 if failed else 0)
