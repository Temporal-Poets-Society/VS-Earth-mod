"""The grid the map checks share: countries and land on 0.1 degree cells, atlas layers brought to it, and the known deposits."""
import io, json, zipfile
from pathlib import Path

import numpy as np
import shapefile
from PIL import Image, ImageDraw

Image.MAX_IMAGE_PIXELS = None

ROOT = Path(__file__).resolve().parents[2]
CATALOGUES = ROOT / "assets/earth/config/ore-deposits-v1"
COUNTRIES_IN = "ore/coal-evaporites/ne_10m_admin_0_countries.zip"
SUITE = Path(r"C:\VS mods")

ROWS, COLS = 1800, 3600            # 0.1 degree cells, north-west corner first


class Land:
    """Which country each cell is in, and how much land a cell holds."""

    def __init__(self, country, codes, continent):
        self.country, self.codes, self.continent = country, codes, continent
        latitude = 90 - (np.arange(ROWS) + 0.5) / 10
        self.area = np.cos(np.radians(latitude))[:, None] * (country > 0)


def read_land(countries_zip, without=("ATA", "GRL")):
    """Natural Earth's countries on the grid. These checks leave out Antarctica and Greenland, which are mostly ice; the ore maps do not leave
    them out (tools/ore-maps/layers.py)."""
    z = zipfile.ZipFile(countries_zip)
    stem = next(n for n in z.namelist() if n.endswith(".shp"))[:-4]
    parts = {k: io.BytesIO(z.read(stem + "." + k)) for k in ("shp", "dbf", "shx")}
    reader = shapefile.Reader(**parts, encoding="utf8", encodingErrors="replace")
    image, codes, continent = Image.new("I", (COLS, ROWS), 0), [None], {}
    draw = ImageDraw.Draw(image)
    for item in reader.iterShapeRecords():
        code = item.record["ADM0_A3"]
        if code in without:
            continue
        codes.append(code)
        continent[code] = "Russia" if code == "RUS" else item.record["CONTINENT"]   # else Siberia would count as Europe
        points, starts = item.shape.points, list(item.shape.parts) + [len(item.shape.points)]
        for first, last in zip(starts, starts[1:]):
            ring = points[first:last]
            is_hole = sum(x0 * y1 - x1 * y0 for (x0, y0), (x1, y1) in zip(ring, ring[1:])) > 0
            if not is_hole:
                draw.polygon([((x + 180) * 10, (90 - y) * 10) for x, y in ring], fill=len(codes) - 1)
    return Land(np.asarray(image), codes, continent)


def read_catalogue(part="deposits"):
    return [d for f in sorted(CATALOGUES.glob("*.json")) for d in json.loads(f.read_text(encoding="utf8"))[part]]


def read_areas():
    """The mapped basins and layers: coal, salt, potash and the like."""
    return read_catalogue("areas")


def read_atlas_layer(atlas, name):
    """An atlas layer as numbers, brought to this grid by the mean of its cells."""
    table = json.loads((atlas / f"{name}.json").read_text(encoding="utf8"))["table"]
    values = np.array([v if isinstance(v, (int, float)) else 0.0 for v in table])
    layer = values[np.asarray(Image.open(atlas / f"{name}.v.png"))]
    return layer.reshape(ROWS, layer.shape[0] // ROWS, COLS, layer.shape[1] // COLS).mean(axis=(1, 3))


def add_data_folders(ask):
    """The two folders every map check reads."""
    ask.add_argument("--raw", type=Path, default=SUITE / "data/earth-raw", help="Earth's source data")
    ask.add_argument("--atlas", type=Path, default=SUITE / "devtools/EarthAtlas/layers", help="the atlas's layers")
