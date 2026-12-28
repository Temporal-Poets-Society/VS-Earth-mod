"""Ground columns 3, phase 0: the reference set of measured columns (docs/proposals/2026-11-19-ground-columns-3.md, 6.1).

Each source's layer words are mapped to the reference classes GroundCheck compares in (tools/GroundCheck/Classes.cs):
topsoil, peat, clay, silt, sand, gravel, till, colluvium, weathered, laterite, calcrete, gypsum, salt, ash, bedrock, plus
loam (mixed fine earth, for soil textures) and unknown. Output, one line per borehole or profile:

    id,source,lat,lon,dtb,dtb_censored,layers,topsoil_m[,coarse_7_5]

layers is "top-bottom:class;..." in metres; dtb the depth to bedrock (censored 1: the hole ended in loose ground at
that depth); coarse_7_5 (optional) the percentage of coarse material (sand and gravel) in the top 7.5 m of the loose
ground, where a source gives it instead of layers. Validation data only: it stays in the raw data folder and is never
shipped.

    python -I tools/ground/build_reference.py sgu   <ground-reference folder>
    python -I tools/ground/build_reference.py wosis <ground-reference folder>
    python -I tools/ground/build_reference.py sgupeat <ground-reference folder>
    python -I tools/ground/build_reference.py usgs <ground-reference folder>
    python -I tools/ground/build_reference.py sgumap <ground-reference folder> [points]

Sources (downloaded 19 November 2026, with the author's yes):
- SGU, Brunnar (Swedish well archive): wells with soil depth to bedrock and recorded layers; CC0. OGC API
  https://api.sgu.se/oppnadata/brunnar/ogc/features/v1 (collections brunnar, brunnar-lager).
- ISRIC WoSIS snapshot December 2023 (doi:10.17027/isric-wdcsoils-20231130): soil profiles with horizons; CC BY or
  CC BY-NC per profile.
- SGU, Torvlagerföljder (peat layer sequences; downloaded 22 November 2026): 3,725 mires cored by hand, each layer's depth,
  peat type, gyttja and the mineral ground below; CC0. https://resource.sgu.se/data/oppnadata/jord/torvlagerfoljder/
  torvlagerfoljder.gpkg. Sited on mires, as the wells are on dry ground: together they judge peat from both sides.
- USGS lithologic logs of the glaciated conterminous United States (Haj, Soller, Buchwald, Kauffman, Heisig and Reddy 2018,
  doi:10.5066/F71R6PQG; the author's download, 22 November 2026): 1,565,051 standardised well logs, CC0 (US federal work),
  with depth to bedrock, whether the log reached it, and the share of coarse material in the top 7.5 m, but no layers and
  no coordinates. Each log's GridID is the feature number of its polygon in the 1 km grid of Kauffman, Yager and Reddy
  2018 (doi:10.5066/F7HH6J8X, GlacialFramework.gdb, layer SedimentAquiferCharacteristics): placed at that cell's centre
  (Col, Row on the USA Contiguous Albers grid), within about 1 km. Checked: every log of 12 states falls in its state.
- SGU, Jordarter 1:25 000-1:100 000, its INSPIRE version GE.Jordarter (downloaded 24 November 2026, with the author's
  yes): the soil map's base layer ("JG2 Grundlager", the deposit about half a metre down; thin surface layers left out)
  for all of Sweden, 21 county files of GeoSciML 4.1, CC BY 4.0. https://resource.sgu.se/service/atom/inspire/datasets/
  GE_SGU_Surficial_25-100K.xml. Random places over the map, not sited on dry ground or on mires: what the ground is where
  a place happens to be, peat included (EA-0176).
"""
import csv, os, re, sys, collections

csv.field_size_limit(10**8)

# --------------------------------------------------------------------------------------------- SGU (Sweden)

# Swedish layer words, first match wins within one token; rocks first, since "sandsten" holds "sand"
SGU_ROCK = re.compile(r"BERG|GRANIT|GNEJS|SKIFFER|SANDSTEN|KALKSTEN|LERSTEN|MÄRGELSTEN|SILTSTEN|DIABAS|DOLERIT|PORFYR|AMFIBOLIT|KVARTSIT|GABBRO|"
                      r"LEPTIT|DOLOMIT|GRÖNSTEN|PEGMATIT|SYENIT|DIORIT|HÄLLEFLINTA|MIGMATIT|FYLLIT|BASALT|KONGLOMERAT|URKALK|MARMOR|^KALK$|"
                      r"KRITA|KVARTS|GNEIS|^SST$")
SGU_SOIL = [  # (pattern, class) in priority order within a token
    (r"MATJORD|MULL|MYLLA", "topsoil"),
    (r"KAOLIN|VITTRAT|VITTRING", "weathered"),
    (r"TORV|GYTTJA|DY\b", "peat"),
    (r"MORÄN|PINNMO|MORÄNLERA|STENIG LERA", "till"),
    (r"LERA|LER\b|LERJORD", "clay"),
    (r"SILT|MJÄLA|MJÄLAR", "silt"),
    (r"SAND|\bMO\b|FINMO|GROVMO", "sand"),
    (r"GRUS|STEN|BLOCK|KLAPPER|SINGEL", "gravel"),
]

def depth(m):
    """Metres as plain decimals (never exponent notation, which GroundCheck's reader does not take)."""
    return f"{m:.2f}".rstrip("0").rstrip(".")


def sgu_class(text):
    """The class of a layer description: the first token (comma, slash or 'och' separated) that names a material;
    'jord' (soil, unspecified), fill and well words give unknown."""
    t = (text or "").upper().strip()
    if not t:
        return "unknown"
    for token in re.split(r"[,/;&+]| OCH | MED ", t):
        token = token.strip()
        if not token or token in ("JORD", "FYLLNING", "BRUNN", "GRÄVD BRUNN", "BORRAD BRUNN"):
            continue
        if SGU_ROCK.search(token):
            return "bedrock"
        for pat, cls in SGU_SOIL:
            if re.search(pat, token):
                return cls
    return "unknown"


def build_sgu(folder):
    src = os.path.join(folder, "sgu")
    layers = collections.defaultdict(list)
    words = collections.Counter()
    with open(os.path.join(src, "brunnar-lager.csv"), encoding="utf-8", newline="") as f:
        for r in csv.DictReader(f):
            try:
                top, bottom = float(r["djup_fran"]), float(r["djup_till"])
            except (TypeError, ValueError):
                continue
            if bottom <= top:
                continue
            cls = sgu_class(r["jordart_bergart"])
            words[(r["jordart_bergart"] or "").strip().upper(), cls] += 1
            layers[r["obsplatsid"]].append((top, bottom, cls))
    out, kept, skipped = [], 0, collections.Counter()
    with open(os.path.join(src, "brunnar.csv"), encoding="utf-8", newline="") as f:
        for r in csv.DictReader(f):
            m = re.match(r"POINT \(([-\d.]+) ([-\d.]+)\)", r["geom"] or "")
            if not m:
                skipped["no position"] += 1; continue
            if r["posvardering"] not in ("<100 m", "<50 m", "<20 m", "<10 m", "<25 m", "<250 m"):
                skipped["position worse than 250 m: " + (r["posvardering"] or "?")] += 1; continue
            lon, lat = float(m.group(1)), float(m.group(2))
            dtb = r["jorddjup"]
            try:
                dtb = float(dtb) if dtb not in ("", None) else None
            except ValueError:
                dtb = None
            censored = r["tecken_jorddjup"] == ">"
            ls = sorted(layers.get(r["obsplatsid"], []))
            try:
                total = float(r["totaldjup"]) if r["totaldjup"] else None
            except ValueError:
                total = None
            if not ls and dtb is not None:
                # the depth to rock is the measurement: loose ground of unknown kind above it, rock below
                ls = [(0.0, dtb, "unknown")] if dtb > 0 else []
                if not censored and total and total > dtb:
                    ls.append((dtb, total, "bedrock"))
            if dtb is None and not ls:
                skipped["neither depth to rock nor layers"] += 1; continue
            out.append(["sgu:" + r["obsplatsid"], "sgu-wells", f"{lat:.6f}", f"{lon:.6f}",
                        "" if dtb is None or dtb < 0 else depth(dtb), "1" if censored else "0",
                        ";".join(f"{depth(a)}-{depth(b)}:{c}" for a, b, c in ls if 0 <= a < b), ""])
            kept += 1
    path = os.path.join(folder, "reference-sgu.csv")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["id", "source", "lat", "lon", "dtb", "dtb_censored", "layers", "topsoil_m"])
        w.writerows(out)
    with open(os.path.join(folder, "reference-sgu-words.txt"), "w", encoding="utf-8", newline="\n") as f:
        for (word, cls), n in words.most_common(400):
            f.write(f"{n}\t{cls}\t{word}\n")
    print(f"sgu: {kept} wells written to {path}; skipped {dict(skipped.most_common(8))}")
    cls_count = collections.Counter()
    for (word, cls), n in words.items():
        cls_count[cls] += n
    print("sgu layer classes:", dict(cls_count.most_common()))


# --------------------------------------------------------------------------------------------- WoSIS (world)

def wosis_values(path, keep):
    """layer_id -> value_avg for one property table, only for layers in keep."""
    out = {}
    with open(path, encoding="utf-8", newline="") as f:
        for r in csv.DictReader(f, delimiter="\t"):
            lid = r["layer_id"]
            if lid in keep and r["value_avg"] not in ("", None):
                try:
                    out[lid] = float(r["value_avg"])
                except ValueError:
                    pass
    return out


def wosis_class(name, sand, silt, clay, cfvo, orgc):
    """A horizon's class: bedrock (R), peat (H, or O with 12 % organic carbon and more), topsoil (A), cemented carbonate
    (km), gypsum (y), salt (z), plinthite (v: laterite), weathered rock (Cr), else by texture: gravel (half stones), clay
    (35 % clay and more), sand (70 % sand, under 15 % clay), silt (half silt, under 27 % clay), loam."""
    n = (name or "").strip()
    master = n.lstrip("0123456789").upper()[:1] if n else ""
    low = n.lower()
    if master == "R":
        return "bedrock"
    if master == "H" or (master == "O" and orgc is not None and orgc >= 120):
        return "peat"
    if master == "O":
        return "topsoil"
    if master == "A":
        return "topsoil"
    if "km" in low:
        return "calcrete"
    if "y" in low[1:]:
        return "gypsum"
    if "z" in low[1:]:
        return "salt"
    if "v" in low[1:]:
        return "laterite"
    if low.startswith("cr"):
        return "weathered"
    if cfvo is not None and cfvo >= 50:
        return "gravel"
    if sand is None or clay is None:
        return "unknown"
    if silt is None:
        silt = max(0.0, 100 - sand - clay)
    if clay >= 35:
        return "clay"
    if sand >= 70 and clay < 15:
        return "sand"
    if silt >= 50 and clay < 27:
        return "silt"
    return "loam"


def build_wosis(folder):
    t = os.path.join(folder, "wosis", "tables")
    good = {"Circa 100 m", "Circa 1 m", "Circa 10 m", "100 m - 1 km", "10 m - 100 m", "1 m - 10 m", "< 1 m"}
    sites, skipped = {}, collections.Counter()
    with open(os.path.join(t, "wosis_202312_profiles.tsv"), encoding="utf-8", newline="") as f:
        for r in csv.DictReader(f, delimiter="\t"):
            u = (r["positional_uncertainty"] or "").strip()
            if u not in good:
                skipped["position: " + (u or "unknown")] += 1; continue
            try:
                sites[r["profile_id"]] = (float(r["latitude"]), float(r["longitude"]))
            except ValueError:
                skipped["no position"] += 1
    layers = collections.defaultdict(list)
    with open(os.path.join(t, "wosis_202312_layers.tsv"), encoding="utf-8", newline="") as f:
        for r in csv.DictReader(f, delimiter="\t"):
            if r["profile_id"] not in sites:
                continue
            try:
                top, bottom = float(r["upper_depth"]) / 100, float(r["lower_depth"]) / 100
            except ValueError:
                continue
            layers[r["profile_id"]].append((top, bottom, r["layer_name"], r["layer_id"], r["licence"] or ""))
    keep = {l[3] for ls in layers.values() for l in ls}
    props = {k: wosis_values(os.path.join(t, f"wosis_202312_{k}.tsv"), keep) for k in ("sand", "silt", "clay", "cfvo", "orgc")}
    out, classes, licences = [], collections.Counter(), collections.Counter()
    for pid, ls in layers.items():
        ls.sort()
        lat, lon = sites[pid]
        # organic surface layers are recorded above zero (negative depths): shift the profile so it starts at 0
        shift = -min(0.0, ls[0][0])
        parts, topsoil = [], 0.0
        for top, bottom, name, lid, lic in ls:
            top, bottom = top + shift, bottom + shift
            if bottom <= top:
                continue
            g = lambda k: props[k].get(lid)
            cls = wosis_class(name, g("sand"), g("silt"), g("clay"), g("cfvo"), g("orgc"))
            classes[cls] += 1
            if cls == "topsoil" and abs(top - topsoil) < 0.02:
                topsoil = bottom
            parts.append(f"{depth(top)}-{depth(bottom)}:{cls}")
        if not parts:
            continue
        licences["non-commercial" if "NC" in ls[0][4] else "open"] += 1
        bedrock = [p for p in parts if p.endswith(":bedrock")]
        dtb = bedrock[0].split("-")[0] if bedrock else ""
        out.append(["wosis:" + pid, "wosis", f"{lat:.6f}", f"{lon:.6f}", dtb, "0", ";".join(parts), depth(topsoil) if topsoil > 0 else ""])
    path = os.path.join(folder, "reference-wosis.csv")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["id", "source", "lat", "lon", "dtb", "dtb_censored", "layers", "topsoil_m"])
        w.writerows(out)
    print(f"wosis: {len(out)} profiles written to {path}; skipped {dict(skipped.most_common(6))}")
    print("wosis layer classes:", dict(classes.most_common()))
    print("wosis licences:", dict(licences))


# --------------------------------------------------------------------------------------------- SGU peat cores (Sweden)

def build_sgupeat(folder):
    """SGU's peat layer sequences: one column per cored mire, its layers in order. A layer with no mineral name is peat
    (its peat type) or gyttja (counted as peat, as in the wells' words); mineral layers take the wells' word table. The cores
    stop in mineral ground or at the probe's reach, so they give no depth to bedrock."""
    import pyogrio
    from pyproj import Transformer
    src = os.path.join(folder, "sgu-peat", "torvlagerfoljder.gpkg")
    meta, _, _, f = pyogrio.raw.read(src, layer="torvlager", read_geometry=False,
                                     columns=["id", "lagernr", "djup_fran", "djup_till", "bergochjord_namn"])
    c = dict(zip(meta["fields"], f))
    meta2, _, _, f2 = pyogrio.raw.read(src, layer="torvlagerfoljdslokaler", read_geometry=False, columns=["id", "n", "e"])
    sites = {i: (n, e) for i, n, e in zip(*[dict(zip(meta2["fields"], f2))[k] for k in ("id", "n", "e")])}
    layers = collections.defaultdict(list)
    classes = collections.Counter()
    for i, nr, a, b, mineral in zip(c["id"], c["lagernr"], c["djup_fran"], c["djup_till"], c["bergochjord_namn"]):
        if a is None or b is None or not (b > a >= 0):
            continue
        cls = "peat" if not mineral or "GYTTJA" in mineral.upper() else sgu_class(mineral)
        classes[cls] += 1
        layers[i].append((nr if nr is not None else 0, a, b, cls))
    t = Transformer.from_crs(3006, 4326, always_xy=True)
    out, skipped = [], collections.Counter()
    for i, ls in sorted(layers.items()):
        if i not in sites or sites[i][0] is None:
            skipped["no place"] += 1; continue
        ls.sort()
        parts = [f"{depth(a)}-{depth(b)}:{cls}" for _, a, b, cls in ls]
        lon, lat = t.transform(sites[i][1], sites[i][0])
        out.append(["sgupeat:" + str(i), "sgu-peat", f"{lat:.6f}", f"{lon:.6f}", "", "1", ";".join(parts), ""])
    path = os.path.join(folder, "reference-sgupeat.csv")
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        w = csv.writer(fh, lineterminator="\n")
        w.writerow(["id", "source", "lat", "lon", "dtb", "dtb_censored", "layers", "topsoil_m"])
        w.writerows(out)
    print(f"sgupeat: {len(out)} cores written to {path}; skipped {dict(skipped)}")
    print("sgupeat layer classes:", dict(classes.most_common()))


# --------------------------------------------------------------------------------------------- USGS logs (glaciated US)

def build_usgs(folder):
    """The USGS logs, placed at their 1 km cell's centre. Depth to bedrock where the log went through the Quaternary
    sediment (PercentLogPenetration 100, bedrock from the log); where it ended in sediment, the well's depth as a lower
    bound (censored); where the sediment is 0 m thick, no depth (bedrock at the top). coarse_7_5 where the log gives it."""
    import glob
    import numpy as np, pyogrio
    from pyproj import Transformer
    src = os.path.join(folder, "usgs")
    gdb = glob.glob(os.path.join(src, "grid", "*.gdb"))[0]
    meta, fid, _, f = pyogrio.raw.read(gdb, layer="SedimentAquiferCharacteristics", read_geometry=False, columns=["Col", "Row"], return_fids=True)
    col, row = (np.asarray(x) for x in f)
    # the grid's cells: Col and Row on a 1 km grid whose top-left corner is at (-2,141,000, 3,181,000) m (read off the polygons)
    x = -2141000 + (col + 0.5) * 1000
    y = 3181000 - (row + 0.5) * 1000
    lon, lat = Transformer.from_crs(meta["crs"], 4326, always_xy=True).transform(x, y)
    place = dict(zip((int(i) for i in fid), zip(lat, lon)))
    out, skipped, kinds = [], collections.Counter(), collections.Counter()
    with open(os.path.join(src, "extracted", "LithologicLogAttributes.txt"), encoding="utf-8", errors="replace") as fh:
        r = csv.reader(fh, delimiter="\t")
        h = next(r)
        ix = {k: h.index(k) for k in ("ID", "GridID", "WellDepth", "BedrockDepth", "BedrockDepthSource", "PercentLogPenetration", "PercentCoarse7_5")}
        for rr in r:
            g = rr[ix["GridID"]].strip()
            if not g or int(g) not in place:
                skipped["no cell"] += 1; continue
            la, lo = place[int(g)]
            well = float(rr[ix["WellDepth"]] or "nan"); rock = float(rr[ix["BedrockDepth"]] or "nan")
            pen = float(rr[ix["PercentLogPenetration"]] or "nan"); coarse = float(rr[ix["PercentCoarse7_5"]] or "nan")
            if pen >= 100 and rock > 0 and rr[ix["BedrockDepthSource"]] == "L":
                dtb, cens = depth(rock), "0"; kinds["reached rock"] += 1
            elif 0 <= pen < 100 and well > 0:
                dtb, cens = depth(well), "1"; kinds["ended in sediment"] += 1
            else:
                dtb, cens = "", "0"; kinds["no depth"] += 1
            c75 = f"{coarse:.1f}" if 0 <= coarse <= 100 else ""
            if not dtb and not c75:
                skipped["nothing to compare"] += 1; continue
            out.append(["usgs:" + rr[ix["ID"]], "usgs-logs", f"{la:.6f}", f"{lo:.6f}", dtb, cens, "", "", c75])
    path = os.path.join(folder, "reference-usgs.csv")
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        w = csv.writer(fh, lineterminator="\n")
        w.writerow(["id", "source", "lat", "lon", "dtb", "dtb_censored", "layers", "topsoil_m", "coarse_7_5"])
        w.writerows(out)
    print(f"usgs: {len(out)} logs written to {path}; {dict(kinds)}; skipped {dict(skipped)}")


# --------------------------------------------------------------------------------------------- SGU soil map (Sweden)

# the soil map's unit names that the wells' word table does not read: glaciofluvial and other sediments named by origin
SGU_MAP_WORDS = [(r"^ISÄLVSSEDIMENT$", "gravel"), (r"^SVALLSEDIMENT$", "sand"), (r"^FLYGSAND", "sand"),
                 (r"^GLACIAL FINLERA|^POSTGLACIAL FINLERA", "clay"), (r"^VATTEN$", "water"), (r"^FYLLNING$", "unknown"),
                 (r"^BLEKE", "unknown")]   # lake marl and calcareous gyttja: neither peat nor a mineral class


def sgu_map_class(name):
    t = (name or "").upper().strip()
    for pat, cls in SGU_MAP_WORDS:
        if re.search(pat, t):
            return cls
    return sgu_class(name)


def sgu_map_features(path):
    """(unit name, polygon) for each mapped feature of one county's GeoSciML file, read from inside its zip. Positions are
    latitude then longitude (EPSG 4258); the polygon is in longitude, latitude."""
    import zipfile, xml.etree.ElementTree as ET
    import shapely
    GML, GSML, XL = "{http://www.opengis.net/gml/3.2}", "{http://www.opengis.net/gsml/4.1/GeoSciML-Basic}", "{http://www.w3.org/1999/xlink}"
    units, features = {}, []

    def ring(el):
        v = [float(x) for x in el.findtext(f"{GML}LinearRing/{GML}posList").split()]
        return list(zip(v[1::2], v[0::2]))

    with zipfile.ZipFile(path) as z:
        name = next(n for n in z.namelist() if n.endswith(".gml"))
        with z.open(name) as fh:
            for ev, el in ET.iterparse(fh, events=("end",)):
                if el.tag == f"{GSML}GeologicUnit":
                    units[el.get(f"{GML}id")] = el.findtext(f"{GML}name")
                elif el.tag == f"{GSML}MappedFeature":
                    spec = el.find(f"{GSML}specification")
                    ref = spec.get(f"{XL}href") if spec is not None else None
                    if ref is None and spec is not None:
                        gu = spec.find(f"{GSML}GeologicUnit")
                        ref = "#" + gu.get(f"{GML}id") if gu is not None else None
                    polys = []
                    for patch in el.iter(f"{GML}PolygonPatch"):
                        ext = patch.find(f"{GML}exterior")
                        holes = [ring(i) for i in patch.findall(f"{GML}interior")]
                        polys.append(shapely.Polygon(ring(ext), holes))
                    if ref and polys:
                        features.append((ref.lstrip("#"), polys[0] if len(polys) == 1 else shapely.MultiPolygon(polys)))
                    el.clear()
    return [(units.get(r), g) for r, g in features]


def build_sgumap(folder, points=100000):
    """Random places, even by area, over Sweden's box; each takes the soil map's base layer at it as its top metre's
    class. Places off the map (the sea, Norway, Finland) and on water are left out. No depth to bedrock."""
    import glob, random, math
    import numpy as np, shapely
    rnd = random.Random(1318)
    s0, s1, w, e = 55.2, 69.2, 10.8, 24.3
    lat = [math.degrees(math.asin(math.sin(math.radians(s0)) + rnd.random() * (math.sin(math.radians(s1)) - math.sin(math.radians(s0))))) for _ in range(points)]
    lon = [w + rnd.random() * (e - w) for _ in range(points)]
    pts = shapely.points(np.array(lon), np.array(lat))
    cls = [None] * points
    names = collections.Counter()
    for path in sorted(glob.glob(os.path.join(folder, "sgu-map", "*_epsg4258.zip"))):
        feats = sgu_map_features(path)
        geoms = [g for _, g in feats]
        tree = shapely.STRtree(geoms)
        pi, gi = tree.query(pts, predicate="within")
        for p, g in zip(pi, gi):
            if cls[p] is None:
                cls[p] = feats[g][0] or ""
        for n, _ in feats:
            names[n] += 1
        print(f"  {os.path.basename(path)}: {len(feats)} features, {sum(c is not None for c in cls)} places so far", flush=True)
    out, kinds, unread = [], collections.Counter(), collections.Counter()
    for i in range(points):
        if cls[i] is None:
            continue
        c = sgu_map_class(cls[i])
        kinds[c] += 1
        if c == "unknown":
            unread[cls[i]] += 1
        if c in ("water", "unknown"):
            continue
        out.append([f"sgumap:{i}", "sgu-map", f"{lat[i]:.6f}", f"{lon[i]:.6f}", "", "1", f"0-1:{c}", ""])
    path = os.path.join(folder, "reference-sgumap.csv")
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        wr = csv.writer(fh, lineterminator="\n")
        wr.writerow(["id", "source", "lat", "lon", "dtb", "dtb_censored", "layers", "topsoil_m"])
        wr.writerows(out)
    print(f"sgumap: {len(out)} places written to {path}; classes {dict(kinds.most_common())}")
    print("unit names not read:", dict(unread.most_common(20)))
    print("unit names by features:", dict(names.most_common(60)))


if __name__ == "__main__":
    what, folder = sys.argv[1], sys.argv[2]
    if what == "sgumap":
        build_sgumap(folder, int(sys.argv[3]) if len(sys.argv) > 3 else 100000)
    else:
        {"sgu": build_sgu, "wosis": build_wosis, "sgupeat": build_sgupeat, "usgs": build_usgs}[what](folder)
