"""The source maps on cells of 0.1 degree: the atlas's world maps, the rock units of national maps, and outlines."""
import io, json, math, sys, zipfile
from functools import cached_property
from pathlib import Path

import numpy as np
import shapefile
from PIL import Image, ImageDraw
from scipy.ndimage import distance_transform_edt

TOOLS = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(TOOLS / "ore-checks"), str(TOOLS / "ground")]
from land_grid import COLS, COUNTRIES_IN, ROWS, SUITE, Land, read_catalogue, read_land
from maps_left_out import refuse

RAW, ATLAS, RESEARCH = SUITE / "data/earth-raw", SUITE / "devtools/EarthAtlas/layers", SUITE / "data/earth-research"
OUT = SUITE / "work/ore-maps-open"      # work/ore-maps has the maps of before EA-0437
OPEN_ROCK = OUT / "rock-30s-open.egts"  # the rock set without the maps of tools/ground/maps_left_out.py
REDRAWN, OPEN_LAYERS = ("rock-litho-30s", "rock-regional"), OUT / "layers"          # the atlas's layers that have such maps in them; read_open_rock.py draws them again
NATIONAL_UNITS = OUT / "national-units.npz"
CELL_KM = 11.13
EARTH_LAND = OUT / "earth-land.npz"
ICE_LANDS = ("ATA", "GRL")          # what the country map outlines of them is mostly ice


def numbers_of(layer):
    """A class map of the atlas as numbers: 0 for none, then its classes in order."""
    return np.asarray(Image.open((OPEN_LAYERS if layer in REDRAWN else ATLAS) / f"{layer}.v.png"))


def read_shapes(archive, name):
    """(GeoJSON geometry, facts) of each shape in a zipped shapefile."""
    with zipfile.ZipFile(archive) as files:
        part = {end: io.BytesIO(files.read(next(n for n in files.namelist() if n.endswith(name + end)))) for end in (".shp", ".dbf", ".shx")}
    reader = shapefile.Reader(shp=part[".shp"], dbf=part[".dbf"], shx=part[".shx"], encoding="latin1")
    return [(item.shape.__geo_interface__, item.record.as_dict()) for item in reader.shapeRecords()]


class Layers:
    @cached_property
    def _earth(self):
        """Earth's own land, and the rock the game knows there (read_earth_land.py)."""
        return np.load(EARTH_LAND)

    @cached_property
    def land(self):
        """The land whose rock is known: the countries, and all of Earth's own land beyond them, small islands, shores, Greenland and Antarctica,
        where the game has rock. Land beyond the countries' outlines counts to the nearest country."""
        countries, nearest = self._countries
        known = (countries.country > 0) & ~self.near_country(ICE_LANDS) | self._earth["land"] & (self._earth["code"] > 0)
        return Land(np.where(known, nearest, 0), countries.codes, countries.continent)

    @cached_property
    def _countries(self):
        """(the countries' outlines, the country nearest to each cell)"""
        countries = read_land(RAW / COUNTRIES_IN, without=())
        row, col = distance_transform_edt(countries.country == 0, return_distances=False, return_indices=True)
        return countries, countries.country[row, col]

    def near_country(self, names):
        """Cells in these countries, or nearer to them than to any other."""
        countries, nearest = self._countries
        return np.isin(nearest, [countries.codes.index(name) for name in names])

    @cached_property
    def unmapped(self):
        """Earth's land whose rock nobody has mapped: most of it under the ice of Greenland and Antarctica."""
        return self._earth["land"] & (self.land.area == 0)

    @cached_property
    def rock_class(self):
        """The class of the game's rock in each cell, as GLiM's two letters; empty where it has none."""
        return np.array([code[:2] for code in self._earth["codes"]])[self._earth["code"]]

    def world(self, layer, *classes):
        """Cells where a world map of the atlas has a class whose name starts with one of these."""
        labels = [c["label"] for c in json.loads((ATLAS / f"{layer}.json").read_text(encoding="utf8"))["classes"]]
        numbers = [i + 1 for i, label in enumerate(labels) if label.startswith(classes)]
        missing = [c for c in classes if not any(label.startswith(c) for label in labels)]
        if missing:
            raise ValueError(f"{layer} has no class {missing}")
        fine = np.isin(numbers_of(layer), numbers)
        return fine.reshape(ROWS, fine.shape[0] // ROWS, COLS, fine.shape[1] // COLS).any((1, 3))

    @cached_property
    def national_units(self):
        """(cell, unit) of each pair, and {unit: its words and ages}"""
        pairs = np.load(NATIONAL_UNITS)
        words = json.loads(NATIONAL_UNITS.with_suffix(".json").read_text(encoding="utf8"))
        refuse({unit["source"] for unit in words.values() if isinstance(unit["source"], int)}, NATIONAL_UNITS.name)          # Macrostrat's have numbers, others names
        return pairs["cell"], pairs["unit"], {int(k): v for k, v in words.items()}

    def at(self, positions):
        """The cells of these (latitude, longitude) positions, on land."""
        result = np.zeros((ROWS, COLS), bool)
        for lat, lon in positions:
            result[cell_of(lat, lon)] = True
        return result & (self.land.area > 0)

    def outlined(self, shapes):
        """Cells at least half covered by the outlines together, and for an outline too small for that, the cell it fills most.
        shapes: GeoJSON geometries."""
        covered, small = np.zeros((ROWS, COLS), np.float32), np.zeros((ROWS, COLS), bool)
        for shape in shapes:
            for polygon in shape["coordinates"] if shape["type"] == "MultiPolygon" else [shape["coordinates"]]:
                rows, cols, share = share_covered(polygon)
                covered[rows, cols] += share
                if share.max() < .5:
                    row, col = np.unravel_index(share.argmax(), share.shape)
                    small[rows[row, 0], cols[0, col]] = True
        return ((covered >= .5) | small) & (self.land.area > 0)


def share_covered(rings):
    """(rows, columns, share of each cell covered) of one outline, its holes left out, drawn five times finer than the cells.
    An outline across the date line goes on at the other edge of the map."""
    fine = 5
    rings = [[(p[0], p[1]) for p in ring] for ring in rings if len(ring) >= 3]
    if not rings:
        return np.zeros((1, 1), int), np.zeros((1, 1), int), np.zeros((1, 1))
    if max(x for x, _ in rings[0]) - min(x for x, _ in rings[0]) > 180:
        rings = [[(x + 360 if x < 0 else x, y) for x, y in ring] for ring in rings]
    west, east = (int(math.floor((f(x for x, _ in rings[0]) + 180) * 10)) for f in (min, max))
    north, south = (int(math.floor((90 - f(y for _, y in rings[0])) * 10)) for f in (max, min))
    image = Image.new("1", ((east - west + 1) * fine, (south - north + 1) * fine))
    draw = ImageDraw.Draw(image)
    for number, ring in enumerate(rings):
        draw.polygon([(((x + 180) * 10 - west) * fine, ((90 - y) * 10 - north) * fine) for x, y in ring], fill=number == 0)
    share = np.asarray(image).reshape(south - north + 1, fine, east - west + 1, fine).mean((1, 3))
    rows, cols = np.meshgrid(np.clip(np.arange(north, south + 1), 0, ROWS - 1), np.arange(west, east + 1) % COLS, indexing="ij")
    return rows, cols, share


def cell_of(lat, lon):
    return min(ROWS - 1, max(0, int((90 - lat) * 10))), int((lon + 180) * 10) % COLS


def half_width(row, down, kilometres):
    """Cells east and west within a distance, in a row this many rows away. East-west distances shrink with latitude."""
    left = kilometres ** 2 - (down * CELL_KM) ** 2
    return -1 if left < 0 else int(math.sqrt(left) / CELL_KM / max(.02, math.cos(math.radians(90 - (row + .5) / 10))))


def without_gaps(cells, kilometres):
    """The cells, and the ground between them where they lie less than twice this distance apart."""
    return ~within(~within(cells, kilometres), kilometres) | cells


def count_within(numbers, kilometres):
    """Sum of the cells' numbers within a distance of each cell."""
    result, reach = np.zeros((ROWS, COLS)), int(kilometres / CELL_KM)
    total = np.concatenate([np.zeros((ROWS, 1)), np.cumsum(np.concatenate([numbers] * 3, 1, dtype=float), 1)], 1)
    filled = numbers.any(1)
    for row in range(ROWS):
        for r in range(max(0, row - reach), min(ROWS, row + reach + 1)):
            if filled[r]:
                across = min(COLS // 2, half_width(row, r - row, kilometres))
                result[row] += total[r, COLS + across + 1:2 * COLS + across + 1] - total[r, COLS - across:2 * COLS - across]
    return result


def within(cells, kilometres):
    """Cells with one of the given cells this near."""
    return count_within(cells.astype(np.int64), kilometres) > 0
