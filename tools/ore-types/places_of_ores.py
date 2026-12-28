"""The known places the ore rules use: the named places of every ore, for sulfur also the volcanoes, and salt domes apart from flat salt."""
import csv, sys
from pathlib import Path
import numpy as np

HERE = Path(__file__).resolve().parent
sys.path[:0] = [str(HERE.parent / "ore-maps"), str(HERE.parent)]
from bake_geothermal_sites import read_era
from known_places import is_known, load_places
from salt_domes import by_form

RAW = Path(r"C:\VS mods\data\earth-raw")
VOLCANOES = RAW / "gvp-holocene/Smithsonian_VOTW_Holocene_Volcanoes.csv"
LAVA_LAKES = HERE.parents[1] / "data/lava-lakes-1.tsv"
ERUPTIONS = RAW / "gvp-eruptions/Smithsonian_VOTW_Holocene_Eruptions.csv"
WITH_VOLCANOES = True                     # False leaves the Smithsonian's volcanoes out (its terms are still to be read, EA-0437); named sulfur places stay. Then run pack_for_game.py places and levels, under new names
VOLCANO_KM, VOLCANO_SIZE = 12, 1          # a volcano's vents: as wide and as rich as the widest small place


def apart(a, b):
    """Kilometres between two places."""
    return np.hypot((a["lat"] - b["lat"]) * 111, ((a["lon"] - b["lon"] + 180) % 360 - 180) * 111 * np.cos(np.radians(b["lat"])))


def volcanoes_with_sulfur(listed):
    """Volcanoes lay down sulfur at their vents. These are the ones above the sea that were active in the game's time, as Earth's own volcanoes
    have it: by their eruptions, or with a lava lake. One with a listed sulfur place this near has its sulfur from that."""
    active, _ = read_era(ERUPTIONS)
    active |= {row.split("\t")[0] for row in LAVA_LAKES.read_text(encoding="utf8").splitlines()}
    with open(VOLCANOES, encoding="utf8", newline="") as file:
        for v in csv.DictReader(file):
            if v["Volcano_Number"].strip() not in active or float(v["Elevation"] or 0) <= 0: continue
            p = {"ore": "sulfur", "name": v["Volcano_Name"].strip() + " volcano", "lat": float(v["Latitude"]), "lon": float(v["Longitude"]), "radius": VOLCANO_KM,
                 "size": VOLCANO_SIZE, "models": ["source"], "sure": 2}
            if min(apart(q, p) for q in listed) > VOLCANO_KM: yield p


def places_of_ores():
    """{map: its places}."""
    places = load_places()
    if WITH_VOLCANOES:
        places["sulfur"] += volcanoes_with_sulfur([p for p in places["sulfur"] if is_known(p)])
    places["halite"], places["salt-domes"] = by_form(places["halite"])
    return places
