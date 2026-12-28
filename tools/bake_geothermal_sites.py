"""Bake Earth's geothermal sites (Core.Geothermal; decision 0057; the author: "Hot springs should be only in places with
hot springs") into two data files the build embeds (EA-0092: generated C# until 14 November 2026, the same values):

- data/geothermal-sites.bin: the Smithsonian Global Volcanism Program's Holocene volcanoes, GeoNames' hot springs
  (SPNT) and geysers (GYSR) that OpenStreetMap doesn't have within 1 km, and Wikidata's that neither has.
- data/geothermal-osm.bin: OpenStreetMap's natural=hot_spring and natural=geyser. It is kept apart because it
  is ODbL data (a derivative database: offered under ODbL 1.0, (c) OpenStreetMap contributors).

The format is Core.Geothermal.SiteFiles' (src/Volcanoes/Core/GeothermalSiteFiles.cs); each file carries its sources' notice.

Sources (each downloaded with the author's permission, 7 November 2026):
- GVP, Volcanoes of the World, Holocene volcano list: the GVP web feature service
  (GVP-VOTW:Smithsonian_VOTW_Holocene_Volcanoes, CSV), saved as rawdata/gvp-holocene/Smithsonian_VOTW_Holocene_Volcanoes.csv.
- GVP, Holocene eruption list, from the same service (GVP-VOTW:Smithsonian_VOTW_Holocene_Eruptions, CSV), saved as
  rawdata/gvp-eruptions/Smithsonian_VOTW_Holocene_Eruptions.csv ("download what is needed", 0057 part 2).
- OpenStreetMap through the Overpass API (rawdata/osm-geothermal/query.overpassql), saved as
  rawdata/osm-geothermal/osm-hot-springs-geysers.json.
- GeoNames allCountries (CC BY 4.0), rawdata/geonames/allCountries.zip of 30 October 2026, as for peaks.json.
- Wikidata (CC0) and Tamburello et al. 2022 (CC BY 4.0), rawdata/hot-springs-lists, downloaded with the author's permission on
  24 December 2026 (its README has the addresses).

Volcano classes (Core.Geothermal.SiteKind), from the GVP's evidence and last known eruption:
- Active: an eruption dated in the Common Era (year 0 or later). Its system was alive in 1318: an eruption after
  1318 needs one then. Only vents born after 1318 (Paricutin 1943) are wrong; the GVP lists them inside older fields.
- Holocene: dated before the Common Era, or credible Holocene evidence without a date.
- Uncertain: "Evidence Uncertain" and "Unrest / Holocene".
GeoNames' own volcanoes (VLC) are not used: they carry no ages and include long-dead ones (Hohentwiel, about 7 million
years), and the GVP list covers the Holocene ones.

For volcano bodies (geothermal rules 2, 0057 part 2) each volcano also gets its GVP number, landform (Core.Geothermal.
Landform), summit elevation and whether it was active in the game's time; for their interiors (rules 3, decision 0078)
the family of its magma from the GVP's major rock type (Core.Geothermal.Magma). The game happens an unknown time after 1318,
the author's guess 100-200 years: active then is a confirmed eruption starting 1300-1700, or one of the volcanoes erupting
at least FREQUENT times since (the record before 1700 is thin away from Europe, Japan and Indonesia; a volcano that busy
now was busy then too).

Springs: a spring or geyser tagged with a temperature below 25 C, or named as a cold-water geyser (Andernach's,
driven by gas), is left out. Duplicates within 100 m (a spring mapped as a point and an area) are merged.
Between Iraq and Tunisia (DOUBTED_LANDS) nearly every OpenStreetMap one is a home, a shop, a checkpoint or an oil well
(EA-0454). One there without a second witness (HOT_WORDS in its tags, a tag of HOT_TAGS, or a GeoNames hot spring within
1 km) stays in the list with DOUBTED set in its kind: worlds of geothermal rules 3 keep it, rules 4 leave it out.
Rules 5 ask for a witness in the other lands too, except VOUCHED_LANDS, and mark the rest UNVOUCHED. Their witnesses: those above with
MORE_WORDS, a Wikidata spring within 1 km, a spring area of Tamburello's within 5 km (its places are some 14 km off, so it
misses most; 1 point in 100 has one by chance), a spring with a witness of its own within 5 km, a Holocene volcano within 20 km,
or two more within 1 km that like it have no tag but the spring's (FIELD_TAGS): a wrong one is a named village, house or oil well, a field of
springs is mapped as a row of bare points.
Wikidata's own springs with nothing kept within 1 km are ADDED for rules 5. An onsen is hot or mineral water by law, so one counts
only with a temperature of 25 C or more; NOT_HOT are the kinds that never count.

Usage: python -I tools/bake_geothermal_sites.py [--gvp CSV] [--eruptions CSV] [--osm JSON] [--geonames ZIP] [--out DIR]
"""
import argparse, csv, io, json, math, os, re, struct, zipfile
from fractions import Fraction

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RAW = os.environ.get("EARTH_RAW", os.path.join(ROOT, "rawdata"))

# Core.Geothermal.SiteKind, in its order
KIND = {"Active": 0, "Holocene": 1, "Uncertain": 2, "HotSpring": 3, "Geyser": 4}
# Core.Geothermal.Landform, in its order (the GVP's Volcanic_Landform; its three "Minor" ones are one)
FORM = {"Composite": 0, "Shield": 1, "Caldera": 2, "Cluster": 3, "Minor": 4}
# the bit of an OpenStreetMap spring's kind that says nothing but the tag vouches for it (Core.Geothermal.Doubted)
DOUBTED = 0x80
# the bits that rules 5 read: no witness outside DOUBTED_LANDS, and a spring that only rules 5 have (Geothermal.Unvouched, .Added)
UNVOUCHED, ADDED = 0x40, 0x20
# latitudes, then longitudes: Iraq, Syria to Jordan, Egypt with Gaza, Libya, Tunisia
DOUBTED_LANDS = [(29, 37.4, 38.8, 48.6), (29.2, 36.9, 34.2, 42.4), (22, 31.7, 24.7, 34.9), (19.5, 33.2, 11.3, 25.1), (30.2, 37.4, 7.5, 11.3)]
# "spring" alone (Arabic ain) is no witness: villages are named for cold ones
HOT_WORDS = re.compile(
    r"hot spring|geyser|warm water|therm|sulph|sulf|\bspa\b|hammam|\bhamm?at\b|chaude?\b|kapl[ıi]ca|[ıi]l[ıi]ca|горяч|терм"
    r"|\b(?:ال)?(?:حمام|حمّام|حمة|حمّة|نبع|ينبوع|حار|حارة|ساخن|ساخنة|سخونة|كبريتي|كبريتية|معدنية)\b"
    r"|آب ?گرم|گەرماڤ|گەرماو|מעיינות חמים|מעיין חם|\bחמי\b|\bחמת\b", re.I)
# rules 5, in the languages of the lands they check: a name for hot springs or a spa town, never for a cold spring
MORE_WORDS = re.compile(
    r"\bterm(?:as?|es?)\b|\bterm(?:al|ál|omin|onin)|bains chauds|geoterm|geotérm|hidroterm|\bba(?:ñ|n)(?:os?|iño)\b|balneario|\bcaldas\b|aguas? calientes?|agua caliente"
    r"|hot ?-?springs?|hot water|warm springs?|onsen|\b(?:air|aek) panas|cipanas|nước nóng|banja|varme? kild|istisu|jeotermal"
    r"|温泉|溫泉|汤泉|湯泉|热泉|熱泉|泡湯|온천|น้ำพุร้อน|น้ำร้อน|λουτρ|θερμ|мин(?:ерални|ерална).*бан|топлата вода|бања|აბანო|источник терм|т[её]плый ключ|серн(?:ая|ые) ванн|گەڕاو", re.I)
# Lands (of the nearest GeoNames town) where Tamburello's list and Wikidata have the points without a witness at least 0.6 times as often as those
# with one, both less what falls together by chance: there the bare tag is as good as the rest. From Russia to Korea and in Thailand they have none.
VOUCHED_LANDS = {"US", "CA", "IS", "IT", "GR", "ES", "SK", "JP", "ID", "NZ"}
FIELD_TAGS = {"natural", "type", "area", "source"}
HOT_TAGS = {"temperature", "bath:type", "bath:open_air", "bath:sand_bath", "geyser:height"}
ERA = (1300, 1700)
FREQUENT = 5
# Core.Geothermal.Magma, in its order (geothermal rules 3, EA-0067): the GVP's Major_Rock_Type as the family of the magma
# that builds the volcano's interior. No data: by the landform (shields basaltic, the others intermediate), in the game.
MAGMA = {
    "Basalt / Picro-Basalt": 1, "Trachybasalt / Tephrite Basanite": 1, "Foidite": 1,
    "Andesite / Basaltic Andesite": 2, "Trachyandesite / Basaltic Trachyandesite": 2, "Phonolite": 2,
    "Phono-tephrite /  Tephri-phonolite": 2, "Trachyte / Trachydacite": 2,
    "Dacite": 3, "Rhyolite": 3,
}


def form(landform):
    return FORM["Minor" if landform.startswith("Minor") else landform] if landform else FORM["Minor"]


def read_era(path):
    """GVP volcano number -> active in the game's time (see the module notes)."""
    during, after = set(), {}
    with open(path, encoding="utf8", newline="") as f:
        for r in csv.DictReader(f):
            y = r["StartDateYear"].strip()
            if r["Activity_Type"].strip() != "Confirmed Eruption" or not y:
                continue
            y, n = int(float(y)), r["Volcano_Number"].strip()
            if ERA[0] <= y <= ERA[1]:
                during.add(n)
            elif y > ERA[1]:
                after[n] = after.get(n, 0) + 1
    return during | {n for n, k in after.items() if k >= FREQUENT}, len(during)


def f32(text):
    """The float32 nearest the decimal text (ties to even), as the C# compiler reads a float literal: the generated C# had
    each coordinate as "%.5f" text, so the data files keep exactly those values. Not through a double (double rounding)."""
    want = Fraction(text)
    # the float32 rounding of the double, and its float32 neighbours either side (one step of the bit pattern; a step that
    # crosses zero or leaves the finite floats is skipped): the nearest of the three is the correctly rounded one
    bits = struct.unpack("<I", struct.pack("<f", float(text)))[0]
    best = None
    for b in (bits, bits - 1, bits + 1):
        if not 0 <= b <= 0xFFFFFFFF or (b ^ bits) & 0x80000000:
            continue
        c = struct.unpack("<f", struct.pack("<I", b))[0]
        if math.isnan(c) or math.isinf(c):
            continue
        d = abs(Fraction(c) - want)
        if best is None or d < best[0] or (d == best[0] and b % 2 == 0):
            best = (d, c)
    return best[1]


def km(a, b):
    """Distance in km between (lat, lon) pairs (equirectangular; fine at these distances)."""
    dlat = (a[0] - b[0]) * 111.32
    dlon = (a[1] - b[1] + 540) % 360 - 180
    dlon *= 111.32 * math.cos(math.radians((a[0] + b[0]) / 2))
    return math.hypot(dlat, dlon)


class Grid:
    """Points in 0.1-degree cells, for near-duplicate checks."""

    def __init__(self):
        self.cells = {}

    def key(self, p):
        return (math.floor(p[0] * 10), math.floor(p[1] * 10))

    def add(self, p, kind):
        self.cells.setdefault(self.key(p), []).append((p, kind))

    def near(self, p, limit, kinds=None):
        k = self.key(p)
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                for q, kind in self.cells.get((k[0] + dy, k[1] + dx), ()):  # no wrap at 180 degrees: no dedupe across it
                    if (kinds is None or kind in kinds) and km(p, q) <= limit:
                        return True
        return False


def read_gvp(path):
    sites = []
    with open(path, encoding="utf8", newline="") as f:
        for r in csv.DictReader(f):
            lat, lon = float(r["Latitude"]), float(r["Longitude"])
            ev = r["Evidence_Category"].strip()
            year = r["Last_Eruption_Year"].strip()
            if ev in ("Evidence Uncertain", "Unrest / Holocene"):
                kind = "Uncertain"
            elif year and int(float(year)) >= 0:
                kind = "Active"
            else:
                kind = "Holocene"
            elevation = int(round(float(r["Elevation"]))) if r["Elevation"].strip() else 0
            sites.append((lat, lon, kind, r["Volcano_Name"].strip(), r["Volcano_Number"].strip(),
                          form(r["Volcanic_Landform"].strip()), elevation, MAGMA.get(r["Major_Rock_Type"].strip(), 0)))
    return sites


def temperature(tags):
    t = tags.get("temperature", "")
    m = re.match(r"\s*(-?\d+(?:[.,]\d+)?)", t)
    if not m:
        return None
    v = float(m.group(1).replace(",", "."))
    return (v - 32) * 5 / 9 if "F" in t.upper() and "C" not in t.upper() else v


def witnessed(tags, more=False):
    text = " ".join(v for k, v in tags.items() if k != "natural")
    return bool(HOT_TAGS & tags.keys() or tags.get("leisure") == "hot_spring" or HOT_WORDS.search(text)
                or more and MORE_WORDS.search(text))


def read_osm(path):
    """The springs (lat, lon, kind), and the grids of those that more than the tag vouches for, by rules 4 and by rules 5, and
    those with no other tag."""
    d = json.load(open(path, encoding="utf8"))
    out, cold, sure, surer, bare = [], 0, Grid(), Grid(), set()
    for e in d["elements"]:
        tags = e.get("tags", {})
        kind = {"hot_spring": "HotSpring", "geyser": "Geyser"}.get(tags.get("natural"))
        if kind is None:
            continue
        if "lat" in e:
            lat, lon = e["lat"], e["lon"]
        elif "center" in e:
            lat, lon = e["center"]["lat"], e["center"]["lon"]
        else:
            continue
        t = temperature(tags)
        name = (tags.get("name", "") + " " + tags.get("name:en", "")).lower()
        if (t is not None and t < 25) or "kaltwasser" in name or "cold" in name:
            cold += 1
            continue
        out.append((lat, lon, kind))
        if witnessed(tags):
            sure.add((lat, lon), kind)
        if tags.keys() <= FIELD_TAGS:
            bare.add((lat, lon, kind))
        if witnessed(tags, more=True):
            surer.add((lat, lon), kind)
    return out, sure, surer, bare, cold, d.get("osm3s", {}).get("timestamp_osm_base", "?")


def read_geonames(path):
    """Its springs, and its towns of 500 people or more as (lat, lon) with their lands."""
    out, towns, lands = [], [], []
    with zipfile.ZipFile(path) as z, z.open("allCountries.txt") as f:
        for line in io.TextIOWrapper(f, encoding="utf8"):
            p = line.rstrip("\n").split("\t")
            if len(p) > 7 and p[7] in ("SPNT", "GYSR"):
                out.append((float(p[4]), float(p[5]), "HotSpring" if p[7] == "SPNT" else "Geyser"))
            elif len(p) > 14 and p[6] == "P" and p[14].isdigit() and int(p[14]) >= 500:
                towns.append((float(p[4]), float(p[5])))
                lands.append(p[8])
    return out, towns, lands


# Wikidata's chalybeate springs (cold iron water), hydrothermal vents and black smokers (on the sea floor)
NOT_HOT = {"Q3046709", "Q867648", "Q1335848"}


def read_wikidata(springs_csv, classes_csv):
    """Wikidata's hot springs and geysers (lat, lon, kind) that are hot."""
    kinds = {}
    with open(classes_csv, encoding="utf8", newline="") as f:
        for r in csv.DictReader(f):
            kinds.setdefault(r["s"], set()).add(r["k"].rsplit("/", 1)[1])
    out = []
    with open(springs_csv, encoding="utf8", newline="") as f:
        for r in csv.DictReader(f):
            m, k = re.match(r"Point\((\S+) (\S+)\)", r["c"]), kinds.get(r["s"], set())
            t = float(r["temp"]) if r["temp"] else None
            hot = t is not None and t >= 25 or t is None and not k & (NOT_HOT | {"Q655311"})
            if m and hot:
                out.append((float(m[2]), float(m[1]), "Geyser" if "Q83471" in k else "HotSpring"))
    return out


def read_tamburello(path):
    import xlrd
    s = xlrd.open_workbook(path).sheet_by_index(0)
    return [(float(s.cell_value(r, 1)), float(s.cell_value(r, 0))) for r in range(1, s.nrows)]


def nearest(points, among):
    """For each point the distance (km) to the nearest of the others, and which it is."""
    import numpy
    from scipy.spatial import cKDTree

    def ball(p):
        a = numpy.radians(numpy.array([q[:2] for q in p], float))
        return 6371 * numpy.stack([numpy.cos(a[:, 0]) * numpy.cos(a[:, 1]), numpy.cos(a[:, 0]) * numpy.sin(a[:, 1]), numpy.sin(a[:, 0])], 1)
    return cKDTree(ball(among)).query(ball(points))


def dedupe(points, limit_km):
    g, kept = Grid(), []
    for p in sorted(points):
        if g.near(p[:2], limit_km):
            continue
        g.add(p[:2], p[2])
        kept.append(p)
    return kept


def head(magic, notice):
    n = "\n".join(notice).strip("\n").encode("utf8")
    return magic.encode("ascii") + struct.pack("<ii", 1, len(n)) + n


def springs(sites, marks={}):
    out = struct.pack("<i", len(sites))
    out += b"".join(struct.pack("<f", f32(f"{v:.5f}")) for s in sites for v in (s[0], s[1]))
    out += bytes(KIND[s[2]] | marks.get(s, 0) for s in sites)
    return out


def write(path, data):
    with open(path, "wb") as f:
        f.write(data)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--gvp", default=os.path.join(RAW, "gvp-holocene", "Smithsonian_VOTW_Holocene_Volcanoes.csv"))
    ap.add_argument("--eruptions", default=os.path.join(RAW, "gvp-eruptions", "Smithsonian_VOTW_Holocene_Eruptions.csv"))
    ap.add_argument("--osm", default=os.path.join(RAW, "osm-geothermal", "osm-hot-springs-geysers.json"))
    ap.add_argument("--geonames", default=os.path.join(RAW, "geonames", "allCountries.zip"))
    ap.add_argument("--lists", default=os.path.join(RAW, "hot-springs-lists"))
    ap.add_argument("--out", default=os.path.join(ROOT, "data"))
    a = ap.parse_args()

    volcanoes = sorted(read_gvp(a.gvp))
    era, during = read_era(a.eruptions)
    era_count = sum(1 for v in volcanoes if v[4] in era and v[2] != "Uncertain")
    osm, sure, surer, bare, cold, stamp = read_osm(a.osm)
    osm = dedupe(osm, 0.1)
    osm_grid = Grid()
    for p in osm:
        osm_grid.add(p[:2], p[2])
    geonames_all, towns, lands = read_geonames(a.geonames)
    geonames = [p for p in dedupe(geonames_all, 0.1) if not osm_grid.near(p[:2], 1.0)]
    named = Grid()
    for p in geonames_all:
        named.add(p[:2], p[2])
    doubted = {p for p in osm if any(s <= p[0] <= n and w <= p[1] <= e for s, n, w, e in DOUBTED_LANDS)
               and not sure.near(p[:2], 0.1) and not named.near(p[:2], 1.0)}
    marks = {p: DOUBTED for p in doubted}
    wikidata = dedupe(read_wikidata(os.path.join(a.lists, "wikidata-hot-springs-2026-12-24.csv"),
                                    os.path.join(a.lists, "wikidata-hot-springs-classes-2026-12-24.csv")), 1.0)
    listed = Grid()
    for p in wikidata:
        listed.add(p[:2], p[2])
    rest = [p for p in osm if p not in doubted]
    vouched = [surer.near(p[:2], 0.1) or named.near(p[:2], 1.0) or listed.near(p[:2], 1.0) for p in rest]
    field = [p for p in rest if p in bare]
    vouched = [v or p in bare and sum(km(p, q) <= 1 for q in field) >= 3 for p, v in zip(rest, vouched)]
    area = nearest(rest, read_tamburello(os.path.join(a.lists, "41467_2022_34115_MOESM2_ESM.xls")))[0]
    volcano = nearest(rest, [v for v in volcanoes if v[2] != "Uncertain"])[0]
    beside = nearest(rest, [p for p, v in zip(rest, vouched) if v])[0]
    land = [lands[i] for i in nearest(rest, towns)[1]]
    unvouched = [p for p, v, w, x, y, l in zip(rest, vouched, area, volcano, beside, land)
                 if not (v or w <= 5 or x <= 20 or y <= 5 or l in VOUCHED_LANDS)]
    marks.update((p, UNVOUCHED) for p in unvouched)
    kept = Grid()
    for p in geonames + [p for p in osm if p not in marks]:
        kept.add(p[:2], p[2])
    added = [p for p in wikidata if not kept.near(p[:2], 1.0)]

    vc = {k: sum(1 for v in volcanoes if v[2] == k) for k in ("Active", "Holocene", "Uncertain")}
    oc = {k: sum(1 for v in osm if v[2] == k) for k in ("HotSpring", "Geyser")}
    gc = {k: sum(1 for v in geonames if v[2] == k) for k in ("HotSpring", "Geyser")}

    n = len(volcanoes)
    sites = head("EGEO", [
        "Holocene volcanoes: Global Volcanism Program, Smithsonian Institution, Volcanoes of the World, Holocene volcano",
        "list (web feature service GVP-VOTW:Smithsonian_VOTW_Holocene_Volcanoes, retrieved 7 November 2026): "
        + ", ".join(f"{n} {k}" for k, n in vc.items()) + ".",
        f"Active in the game's time (GVP Holocene eruption list, same service and date): {era_count} volcanoes, a confirmed",
        f"eruption starting {ERA[0]}-{ERA[1]} or at least {FREQUENT} since.",
        "Hot springs and geysers: GeoNames allCountries (CC BY 4.0, https://download.geonames.org/export/dump/),",
        "feature codes SPNT and GYSR, those without an OpenStreetMap one within 1 km: "
        + ", ".join(f"{n} {k}" for k, n in gc.items()) + ".",
        f"Hot springs and geysers for geothermal rules 5: Wikidata (CC0, query.wikidata.org, 24 December 2026), those with no other within 1 km: {len(added)}.",
    ])
    sites += struct.pack("<i", n)
    sites += b"".join(struct.pack("<f", f32(f"{x:.5f}")) for v in volcanoes for x in (v[0], v[1]))
    sites += bytes(KIND[v[2]] for v in volcanoes)
    for v in volcanoes:
        name = v[3].encode("utf8")
        sites += struct.pack("<i", len(name)) + name
    sites += b"".join(struct.pack("<i", int(v[4])) for v in volcanoes)
    sites += bytes(int(v[5]) for v in volcanoes)
    sites += b"".join(struct.pack("<h", max(-11000, min(9000, int(v[6])))) for v in volcanoes)
    sites += bytes(1 if v[4] in era else 0 for v in volcanoes)
    sites += bytes(int(v[7]) for v in volcanoes)
    sites += springs(geonames + added, {p: ADDED for p in added})
    write(os.path.join(a.out, "geothermal-sites.bin"), sites)
    osm_file = head("EGOS", [
        "",
        "Hot springs and geysers from OpenStreetMap (natural=hot_spring, natural=geyser; Overpass API, data of " + stamp + ").",
        "(c) OpenStreetMap contributors. This list is a derivative database of OpenStreetMap and is available under the",
        "Open Database License 1.0 (https://opendatacommons.org/licenses/odbl/1-0/); see https://www.openstreetmap.org/copyright.",
        "Changed: positions (areas by their centre) and kind only; springs tagged below 25 C and cold-water geysers left out ("
        + str(cold) + "); duplicates within 100 m merged. " + ", ".join(f"{n} {k}" for k, n in oc.items()) + ".",
        f"In doubt (no second witness): {len(doubted)} between Iraq and Tunisia, {len(unvouched)} elsewhere.",
        "Witnesses: words in the tags, GeoNames, Wikidata, and Tamburello et al. 2022 (CC BY 4.0, https://doi.org/10.1038/s41467-022-34115-w).",
    ]) + springs(osm, marks)
    write(os.path.join(a.out, "geothermal-osm.bin"), osm_file)
    print("volcanoes", vc, "| active in the game's time", era_count, f"({during} with an eruption {ERA[0]}-{ERA[1]})",
          "| OSM", oc, "cold left out", cold, "in doubt", len(doubted), "and elsewhere", len(unvouched), "| Wikidata added", len(added), "of", len(wikidata), "| GeoNames kept", gc, "of", len(geonames_all))
    by = {}
    for p in unvouched:
        by[land[rest.index(p)]] = by.get(land[rest.index(p)], 0) + 1
    print("unvouched by land:", *(f"{k} {n}" for k, n in sorted(by.items(), key=lambda q: -q[1])))


if __name__ == "__main__":
    main()
