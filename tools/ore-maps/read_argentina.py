"""Argentina's own geological map 1:2,500,000 (SEGEMAR 2018, CC BY 4.0), in the form read_national_maps.py gives Macrostrat's maps.

Its words are Spanish. They are put into the words that read_rock_kinds.py and coal_beds.py know, here and for this map alone, so that no
other country's map is read in another way.
"""
import json, re, unicodedata

import numpy as np
from PIL import Image

from layers import COLS, RESEARCH, ROWS

FILE = RESEARCH / "argentina-geology-2026-12-22/unidades-geologicas-2.5M.geojson"
MAP, SOURCE = "Lizuain and Panza 2018, Mapa Geologico de la Republica Argentina 1:2.500.000, SEGEMAR", "segemar-2018"
FINE = 8                           # dots across a cell of 0.1 degree, about as fine as Macrostrat's tiles are drawn

# Million years: (start, end) of the ages the map names.
AGES = {"Holoceno": (.0117, 0), "Pleistoceno": (2.58, .0117), "Neogeno": (23, 2.58), "Paleogeno": (66, 23), "Cretacico": (145, 66), "Jurasico": (201, 145),
        "Triasico": (252, 201), "Permico": (299, 252), "Carbonifero": (359, 299), "Devonico": (419, 359), "Silurico": (444, 419), "Ordovicico": (485, 444),
        "Cambrico": (539, 485), "Paleozoico superior": (359, 252), "Proterozoico superior": (1000, 539), "Precambrico superior": (1000, 539),
        "Proterozoico medio": (1600, 1000), "Proterozoico inferior": (2500, 1600)}

# Spanish word, without its accents, and what it becomes. Each is changed where it stands, since the rock named first is the main one.
WORDS = [(r"metavolcanitas acidas", "schist of rhyolite"), (r"metarenitas?", "quartzite"), (r"metadiabasas?", "amphibolite"), (r"metamorfitas de bajo grado", "schist"),
         (r"metamorfitas", "gneiss"), (r"plutonitas", "granite"), (r"ortoanfibolitas?|anfibolitas?", "schist, amphibolite"), (r"ortogneises|gneises|metatexitas?", "gneiss"),
         (r"(proto)?milonitas?|miloniticas", "gneiss, mylonite"), (r"filitas?", "phyllite"), (r"pizarras?", "slate"), (r"orto?cuarcitas?|cuarcitas?", "quartzite"),
         (r"marmoles", "marble"), (r"calizas?|dolomias?|coquinas?", "limestone"), (r"margas?", "marl"),
         (r"monzodioritas?|gabros?|diabasas?|teschenitas?", "gabbro"), (r"trondjhemitas?", "tonalite"), (r"sienitas?", "syenite"), (r"granofiros?", "granite"),
         (r"riolit\w*", "rhyolite"), (r"adakitas?", "dacite"), (r"tobas?|tufitas?|cineritas?|chonitas?|piroclast\w*", "tuff"), (r"traquitas?|traquiticas", "trachyte"),
         (r"traquiandesitas?", "andesite"), (r"basanitas?|nefelinitas?", "basalt"),
         (r"depositos evaporiticos|sedimentos salinos|sales|yesiferos|salinos", "evaporite"),
         (r"areniscas?|arcosas?|grauvacas?", "sandstone"), (r"pelitas?|lutitas?|limoarcilitas?|arcilitas?|arcillolitas?|fangolitas?|bentonitas?", "shale"),
         (r"limolitas?", "siltstone"), (r"conglomerad\w*|fanglomerados?|diamictitas?|olistolitos?", "conglomerate"), (r"sedimentitas", "clastic sediment"),
         (r"calcretes?|ferricretes?|duricostras?", "surficial crust"), (r"arenas?|arenos[oa]s?", "sand"), (r"gravas?|rodados|bloques", "gravel"),
         (r"limos?|limos[oa]s?", "silt"), (r"arcillas?|arcillos[oa]s?", "clay"), (r"carbon", "coal")]
WORDS = [(re.compile(rf"\b(?:{spanish})\b", re.I), english) for spanish, english in WORDS]
NO_ROCK = ("Agua", "Hielo")        # water and ice


def plain(text):
    """Without accents, and with single spaces."""
    letters = unicodedata.normalize("NFD", text or "")
    return " ".join("".join(c for c in letters if not unicodedata.combining(c)).split())


def in_english(text):
    text = plain(text)
    for spanish, english in WORDS:
        text = spanish.sub(english, text)
    return text


def unit_of(facts):
    """One unit's words and ages: first its rocks, then its name, last where it was laid down."""
    laid_down = plain(facts["ambiente"]).split("Cuenca")[0]          # the kind of basin comes after, and a sea bed can lie in a continental one
    text = " | ".join([in_english(facts["litologia"]), in_english(facts["nombre"]), "", in_english(laid_down)])
    return {"text": text, "map": MAP, "source": SOURCE, "class": "", "type": "",
            "oldest": AGES[plain(facts["edad_inf"])][0], "youngest": AGES[plain(facts["edad_sup"])][1]}


def read(first_number, draw_polygon):
    """(cells, units) of each pair, and {unit: its words}, the units numbered from first_number on."""
    features = [f for f in json.loads(FILE.read_text(encoding="utf8"))["features"] if f["properties"]["sigla"] not in NO_ROCK]
    points = np.array([point for f in features for polygon in f["geometry"]["coordinates"] for point in polygon[0]])
    west, south = np.floor(points.min(0) * 10).astype(int)
    east, north = np.ceil(points.max(0) * 10).astype(int)
    image = Image.new("I", ((east - west) * FINE, (north - south) * FINE), 0)
    for number, feature in enumerate(features, 1):
        for polygon in feature["geometry"]["coordinates"]:
            draw_polygon(image, [[((x * 10 - west) * FINE, (north - y * 10) * FINE) for x, y in ring] for ring in polygon], number)
    down, across = np.nonzero(np.asarray(image))
    cell = (900 - north + down // FINE) * COLS + 1800 + west + across // FINE
    assert 0 <= cell.min() and cell.max() < ROWS * COLS
    pairs = np.unique(np.stack([cell, np.asarray(image)[down, across]], 1), axis=0)
    return pairs[:, 0], pairs[:, 1] - 1 + first_number, {first_number + i: unit_of(f["properties"]) for i, f in enumerate(features)}
