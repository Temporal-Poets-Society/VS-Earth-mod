"""Where salt stands in domes. Elsewhere it lies in flat beds.

Salt rises only out of thick beds under a heavy load, so domes crowd in some basins and are missing in all others. salt-domes.json names
those regions and the known places that are domes; three surveys give the outlines of 1,729 domes round the Gulf of Mexico, in northern
Germany and in Spain and Portugal. A dome may stand in those regions and near the surveyed domes, where the salt map has salt at all.
"""
import io, json, re, zipfile
from pathlib import Path
import numpy as np
from scipy.spatial import cKDTree

HERE = Path(__file__).resolve().parent
RAW = Path(r"C:\VS mods\data\earth-raw\salt-domes")
LISTED = json.loads((HERE / "salt-domes.json").read_text(encoding="utf8"))
NEAR_KM = 33                       # ground this near a surveyed dome can hold another: three cells of the salt map


def gulf_coast():
    """USGS, Salt Diapirs in the Gulf Coast: https://doi.org/10.5066/P9KH3WB4"""
    import shapefile
    zipped = zipfile.ZipFile(RAW / "usgs/files.zip")
    shapes = shapefile.Reader(**{e: io.BytesIO(zipped.read("gcdiapirg/gcdiapirg." + e)) for e in ("shp", "dbf", "shx")}, encoding="latin1")
    return [np.mean(s.points, 0) for s in shapes.iterShapes()]


def northern_germany():
    """BGR, InSpEE (INSPIRE): the salt domes, not the salt pillows, which did not break through."""
    from pyproj import Transformer
    text = zipfile.ZipFile(RAW / "bgr/InSpEE-INSPIRE.zip").read("zip/InSpEE_GeologicUnit_Salt_structure_types.gml").decode()
    kind = dict(re.findall(r"<base:localId>(GeologicUnit_[^<]+)</base:localId>.*?<ge:name>([^<]+)", text, re.S))
    to_degrees, out = Transformer.from_crs(25832, 4326, always_xy=True).transform, []
    for feature in re.findall(r"<ge:MappedFeature .*?</ge:MappedFeature>", text, re.S):
        unit = re.search(r'<ge:specification[^>]*xlink:href="#?([^"]+)"', feature)
        if not unit or kind.get(unit.group(1)) != "Salt Dome": continue
        at = np.array(re.search(r"<gml:posList>([^<]+)", feature).group(1).split(), float).reshape(-1, 2)
        out.append(to_degrees(*at.mean(0)))
    return out


def iberia():
    """IESDB: https://doi.org/10.20350/digitalCSIC/14586"""
    text = (RAW / "iesdb/layer.txt").read_text(encoding="utf8")
    points = lambda c: [c] if isinstance(c[0], (int, float)) else [p for part in c for p in points(part)]
    return [np.mean([p[:2] for p in points(f["geometry"]["coordinates"])], 0) for f in json.loads(text[text.index("{"):text.rindex("}") + 1])["features"]
            if f["properties"]["Type"] == "Evaporite diapir"]


def on_globe(lon, lat):
    lon, lat = np.radians(lon), np.radians(lat)
    return 6371 * np.stack([np.cos(lat) * np.cos(lon), np.cos(lat) * np.sin(lon), np.sin(lat)], -1)


def dome_ground(land):
    """For each land cell: may a dome stand there?"""
    surveyed = np.array([*gulf_coast(), *northern_germany(), *iberia()])
    lon, lat = land.lon, land.lat
    marked = cKDTree(on_globe(*surveyed.T)).query(on_globe(lon, lat))[0] <= NEAR_KM
    for r in LISTED["regions"]:
        marked |= (lat >= r["lat"][0]) & (lat <= r["lat"][1]) & (lon >= r["lon"][0]) & (lon <= r["lon"][1])
    return marked


def by_form(places):
    """(the flat ones, the domes) of the known salt places."""
    names = set(LISTED["places"])
    assert names <= {p["name"] for p in places}, f"no such salt place: {names - {p['name'] for p in places}}"
    return [p for p in places if p["name"] not in names], [p for p in places if p["name"] in names]
