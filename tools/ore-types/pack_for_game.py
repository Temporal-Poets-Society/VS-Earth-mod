"""Writes what the game reads for the ore rules, from the finished maps and lists. The rules: src/RealOres/README.md.

    ..\\..\\..\\.venv\\Scripts\\python.exe tools\\ore-types\\pack_for_game.py [levels] [directions] [places] [spots]

  earthdata/ore-levels-7.bin                the four levels of ground for every map a kind of deposit follows: for the data
                                            store, not the mod; the line it prints goes in RealOreFiles
  assets/earth/config/ore-directions-3.bin  which way the land runs
  assets/earth/config/ore-places-2.json     the known places
  assets/earth/config/ore-vanilla-spots.json  how much a vanilla spot holds, and how many ore maps vanilla draws for an ore

A map that changes after a release gets a new file name: worlds already made keep theirs.
"""
import hashlib, json, struct, sys
from pathlib import Path
import brotli
import numpy as np

import measure
from borrowed_land import BORROWED, BORROWED_BY_ISLANDS, PUBLISHED_ROCKS
from known_places import is_known, known_radius, load_coalfields
from land_cells import LandCells
from layers import COUNTRIES_IN, ICE_LANDS, OPEN_LAYERS, RAW, Layers, read_land
from ore_levels import KNOWN, LIKELY
from places_of_ores import apart, places_of_ores
from vanilla_amounts import RESOURCES, amounts

ROWS, COLS = 1800, 3600
CONFIG = measure.CONFIG
ROCK = OPEN_LAYERS / "rock-litho-30s.v.png"                 # Earth's rock map without the maps it must not use, 0.05 degrees
HEIGHTS = Path(r"C:\VS mods\data\earth-raw\etopo-30s\ETOPO_2022_v1_30s_N90W180_surface.tif")
SEEN_KM = 25                    # a guess from rock and heights this far round was off by 31 degrees or less for half of 242 mines
CLEAR = .06                     # less than this and the land has no direction: chance decides
NO_DIRECTION = 255
CATALOGUE = CONFIG / "ore-deposits-v1"
STAY = "surfacecopper", "surfacecassiterite"     # vanilla's loose surface ores stay as they are
# Earth's own deposits of an ore vanilla has: they go too, but vanilla's amount stays the measure (the ore rules page, step 3)
ALSO_GONE = {"copper": ["chalcopyrite"]}


def write_packed(folder, name, head, body):
    data = head + brotli.compress(body, quality=11, lgwin=24)
    (folder / name).write_bytes(data); print(f'new("{name}", {len(data):_}, "{hashlib.sha256(data).hexdigest()}")')


# Levels

EARTHDATA = CONFIG.parents[2] / "earthdata"


def guess(grid):
    """What a cell's left, upper and upper left neighbours say it is: a straight edge between two levels costs nothing."""
    left, up = np.zeros_like(grid), np.zeros_like(grid)
    left[:, 1:] = grid[:, :-1]; up[1:] = grid[:-1]
    corner = np.zeros_like(grid); corner[1:, 1:] = grid[:-1, :-1]
    return np.where(left == corner, up, left)


def four_in_a_byte(values):
    v = np.pad(values, (0, -len(values) % 4))
    return (v[0::4] | v[1::4] << 2 | v[2::4] << 4 | v[3::4] << 6).astype(np.uint8)


def read_levels(path):
    """(which cells are land, {map: its levels on the whole grid}) of a file written by pack_levels."""
    data = path.read_bytes(); size = struct.unpack_from("<I", data, 4)[0]
    head, body = json.loads(data[8:8 + size]), np.frombuffer(brotli.decompress(data[8 + size:]), np.uint8)
    bits = ROWS * COLS // 8; is_land = np.unpackbits(body[:bits], bitorder="little").astype(bool); each = (head["land"] + 3) // 4
    stored = body[bits * (2 if "iceLands" in head else 1):].reshape(len(head["maps"]), each)
    grids = np.zeros((len(stored), ROWS + 1, COLS + 1), np.uint8)                                   # with a row above and a column to the left, for the neighbours
    stored = np.stack([stored >> shift & 3 for shift in (0, 2, 4, 6)], 2).reshape(len(stored), -1)[:, :head["land"]]
    rows, cols = np.divmod(np.flatnonzero(is_land), COLS)
    # a cell needs the ones left of and above it: so one slanting line of cells after the other
    line = rows + cols; order = np.argsort(line, kind="stable"); ends = np.searchsorted(line[order], np.arange(ROWS + COLS))
    for start, end in zip(ends, ends[1:]):
        here = order[start:end]; r, c = rows[here] + 1, cols[here] + 1
        west, north, corner = grids[:, r, c - 1], grids[:, r - 1, c], grids[:, r - 1, c - 1]
        grids[:, r, c] = np.where(west == corner, north, west) + stored[:, here] & 3
    return is_land, dict(zip(head["maps"], grids[:, 1:, 1:]))


class AllLand:
    """The land whose rock is mapped, and the land that borrows its rock (tools/ore-maps/borrowed_land.py)."""
    def __init__(self, layers):
        self.mapped = LandCells(layers); self.lender = np.load(BORROWED)
        assert ((self.lender >= 0) == layers.unmapped).all(), "run borrowed_land.py again: the land has changed"
        self.is_land = (layers.land.area > 0) | layers.unmapped
        self.of_countries = read_land(RAW / COUNTRIES_IN, without=ICE_LANDS).country > 0          # the land of the first ore maps: no Greenland, Antarctica, small islands or shores
        self.ice_lands = layers.near_country(ICE_LANDS) & self.is_land
        unmapped = type("", (), {"land": type("", (), {"area": layers.unmapped.astype(float), "country": np.zeros((ROWS, COLS), int), "codes": [None]})})
        self.unmapped = LandCells(unmapped)

    def levels(self, of_mapped, places):
        """The levels of one map on the whole grid: its own on mapped land, and on all other land those of the land it borrows from. Nobody found anything in that copy, so known ground there is only likely; the land's own known places are known."""
        grid = self.mapped.on_grid(of_mapped.astype(np.uint8))
        grid = np.where(self.lender >= 0, np.minimum(grid.ravel()[self.lender], LIKELY), grid).astype(np.uint8)
        grid[self.unmapped.on_grid(self.unmapped.circles(places, known_radius), False)] = KNOWN
        return grid

    def every_map(self):
        """(name, levels) of each map, the bare islands still bare."""
        levels = measure.levels_of_maps(self.mapped); places = places_of_ores() | {"coal": load_coalfields()}
        assert self.is_land[self.of_countries].all(), "land of the countries is missing"
        for name in sorted({r["map"] for r in measure.recipes().values()}):
            yield name, self.levels(levels[name], [p for p in places.get(name, []) if is_known(p)])

    def with_bare_islands(self, grid, lender_of_islands, fits):
        """An island the first maps left bare borrows from another island (tools/ore-maps/bare_islands.py). What is known of its own ground stays.
        fits: where the ore is at least likely, because it forms on islands of that rock (island-rocks.json, ores)."""
        bare = lender_of_islands >= 0
        own = np.where((self.lender >= 0) & (grid < KNOWN), 0, grid)          # its shore may have borrowed from elsewhere before: rock and ore come from one lender
        lent = np.maximum(own, np.minimum(grid.ravel()[lender_of_islands], LIKELY))
        return np.where(bare, np.where(fits, np.maximum(lent, LIKELY), lent), grid).astype(np.uint8)


def pack_levels():
    land = AllLand(Layers()); of_islands, rock = (np.load(BORROWED_BY_ISLANDS)[k] for k in ("lender", "rock")); on_land = land.is_land.ravel(); names = []
    body = [np.packbits(bits.ravel(), bitorder="little").tobytes() for bits in (land.is_land, land.ice_lands)]
    ores = json.loads(PUBLISHED_ROCKS.read_text(encoding="utf8"))["ores"]
    for name, levels in land.every_map():
        fits = np.isin(rock, [r for r, its in ores.items() if name in its["likely"]])
        grid = land.with_bare_islands(levels, of_islands, fits); names.append(name)
        body.append(four_in_a_byte(((grid - guess(grid)) & 3).ravel()[on_land]).tobytes())
    assert {o for its in ores.values() for o in its["likely"]} <= set(names), "island-rocks.json names an ore without a map"
    head = json.dumps({"rows": ROWS, "cols": COLS, "land": int(on_land.sum()), "iceLands": list(ICE_LANDS), "maps": names}).encode()
    write_packed(EARTHDATA, "ore-levels-7.bin", b"EOL1" + struct.pack("<I", len(head)) + head, b"".join(body))


# Directions

def change(grid, narrow):
    """How a map changes eastward and northward: the three sums that tell its direction."""
    north, east = np.gradient(grid); north, east = -north, east / narrow
    return np.stack([east * east, north * north, east * north])


def relief_change():
    """The same for the heights, at one kilometre, summed into cells of 0.05 degrees."""
    import rasterio
    from rasterio.windows import Window
    out, step = np.zeros((3, 3600, 7200), np.float32), 600
    with rasterio.open(HEIGHTS) as file:
        for at in range(0, 21600, step):
            top, end = max(0, at - 1), min(21600, at + step + 1)
            grid = file.read(1, window=Window(0, top, 43200, end - top)).astype(np.float32)
            narrow = np.maximum(.1, np.cos(np.radians(90 - (np.arange(top, end) + .5) / 120)))[:, None]
            part = change(grid, narrow)[:, at - top:at - top + step]
            out[:, at // 6:(at + step) // 6] = part.reshape(3, step // 6, 6, 7200, 6).sum((2, 4))
    return out


def rock_change():
    from PIL import Image
    Image.MAX_IMAGE_PIXELS = None
    rock = np.asarray(Image.open(ROCK)); out = np.zeros((3, 3600, 7200), np.float32)
    narrow = np.maximum(.1, np.cos(np.radians(90 - (np.arange(3600) + .5) / 20)))[:, None]
    for kind in np.unique(rock):
        if kind: out += change((rock == kind).astype(np.float32), narrow)
    return out


def seen_round(parts):
    """Sums over the ground round each cell, the near ground more."""
    from scipy.ndimage import gaussian_filter1d
    sigma, out = SEEN_KM / 2 / 5.56, gaussian_filter1d(parts, SEEN_KM / 2 / 5.56, axis=1)
    for row in range(3600):
        narrow = max(.1, np.cos(np.radians(90 - (row + .5) / 20)))
        out[:, row] = gaussian_filter1d(out[:, row], sigma / narrow, axis=1, mode="wrap")
    return out


def runs(parts):
    """The direction a map runs, as a double angle whose length says how clear it is."""
    east, north, both = parts
    return ((east - north) + 2j * both) / np.maximum(east + north, 1e-9)


def directions():
    """Compass degrees, 0 to 180, for cells of 0.25 degrees; NaN where the land has none."""
    both = (runs(seen_round(rock_change())) + runs(seen_round(relief_change()))) / 2
    both = both[2::5, 2::5]                                             # the middle of each 0.25 degrees
    across = np.degrees(np.angle(both)) / 2                             # the way it changes most, from east to north
    return np.where(np.abs(both) >= CLEAR, (90 - (across + 90)) % 180, np.nan), np.abs(both)


def mines_with_direction():
    """Mines whose direction is on record, not estimated: place, degrees, ores."""
    for file in sorted(CATALOGUE.glob("*.json")):
        for d in json.loads(file.read_text(encoding="utf8"))["deposits"]:
            degrees, long, broad = d.get("strikeDeg"), d.get("lenKm") or 0, d.get("widKm") or 0
            if not degrees or "strikeDeg" in (d.get("est") or ()) or broad and long / broad < 1.5: continue
            yield d, degrees % 180, {o["code"] for o in d["ores"]}


def pack_directions():
    degrees, clear = directions()
    wrong = []
    for d, real, _ in mines_with_direction():
        guess = degrees[min(719, int((90 - d["lat"]) * 4)), int((d["lon"] + 180) * 4) % 1440]
        if np.isfinite(guess): wrong.append(abs((guess - real + 90) % 180 - 90))
    print(f"{len(wrong)} mines: half of the guesses are off by {np.median(wrong):.0f} degrees or less; {np.isnan(degrees).mean():.0%} of the map has no direction")
    grid = np.where(np.isnan(degrees), NO_DIRECTION, np.round(np.nan_to_num(degrees) / 180 * 240) % 240).astype(np.uint8)     # steps of 0.75 degrees
    from scipy.ndimage import binary_dilation
    near = binary_dilation(AllLand(Layers()).is_land, iterations=2); keep = near[np.ix_((np.arange(720) * 5 + 2) // 2, (np.arange(1440) * 5 + 2) // 2)]
    write_packed(CONFIG, "ore-directions-3.bin", b"EOD1" + struct.pack("<HH", 720, 1440), np.where(keep, grid, NO_DIRECTION).astype(np.uint8).tobytes())


# Known places

def pack_places():
    recipes = measure.recipes(); used = {r["map"] for r in recipes.values()} - {"coal"}
    gives = {}
    for r in recipes.values(): gives.setdefault(r["map"], set()).add(r["resource"])
    mines, recorded = list(mines_with_direction()), 0
    def entry(p, resources):
        nonlocal recorded
        row = [p["name"], round(p["lat"], 3), round(p["lon"], 3), known_radius(p), p["size"]]
        codes = {c for r in resources for c in [*RESOURCES[r], *ALSO_GONE.get(r, [])]}
        near = min(((apart(d, p), real) for d, real, ores in mines if ores & codes), default=(1e9, 0))
        if near[0] <= known_radius(p): row.append(round(near[1], 1)); recorded += 1
        return row
    places = {m: [entry(p, gives[m]) for p in found if is_known(p)] for m, found in sorted(places_of_ores().items()) if m in used}
    coal = {}
    for p in load_coalfields():
        row = entry(p, {"coal"}); coal.setdefault(p["ore"], []).append(row if is_known(p) else row[:5] + [None, 0])
    out = {"says": "The known places of the ore rules. Each: name, latitude, longitude, kilometres round the middle, size (1 small, 2 middle, 3 world class), direction in degrees if on record. "
                   "A coalfield with a last 0 only tells which coal its land holds. Made by tools/ore-types/pack_for_game.py from tools/ore-maps/known-places, where the sources are, and for sulfur from the Smithsonian list of volcanoes.",
           "places": places, "coal": coal}
    text = json.dumps(out, ensure_ascii=False, separators=(",", ":")).replace("]],", "]],\n").replace("],[", "],\n[")
    (CONFIG / "ore-places-2.json").write_text(text + "\n", encoding="utf8", newline="\n")
    print(f"ore-places-2.json: {sum(map(len, places.values())):,} places, {sum(map(len, coal.values())):,} coalfields, {recorded} with a direction on record")


# Vanilla's spots

def pack_spots():
    spots = measure.vanilla_spots(amounts()[0])
    out = {"says": "What a spot of vanilla's ore map holds: ore blocks per chunk where the map is full and the rock is right, and how many maps vanilla draws for the ore. "
                   "For ores Earth adds: Earth's deposits of today. deposits: what a world with real ores leaves out of them. Measured from the game's files (1.23.0-pre.4) by tools/ore-types/vanilla_amounts.py.",
           "spots": {k: {"maps": int(maps), "blocks": round(float(blocks), 1), "deposits": [c for c in RESOURCES[k] if c not in STAY] + ALSO_GONE.get(k, [])} for k, (maps, blocks) in spots.items()}}
    (CONFIG / "ore-vanilla-spots.json").write_text(json.dumps(out, indent=1) + "\n", encoding="utf8", newline="\n"); print(out["spots"])


if __name__ == "__main__":
    for part in sys.argv[1:] or ("levels", "directions", "places", "spots"): globals()["pack_" + part]()
