"""The named places of every ore, and how far each can be trusted. read_known_places.py writes the lists."""
import json
from pathlib import Path

HERE = Path(__file__).parent
KNOWN_PLACES = HERE / "known-places"
BELT_KM = 60                       # an area named wider than this is a belt, not one place
# The widest ground a place marks as known, by its size from small to world class: a named district is mostly barren.
WIDEST_KM = {1: 12, 2: 25, 3: 50}


def is_known(place):
    """Two models name it, or a written source does."""
    return len(place["models"]) > 1 or place["models"] == ["source"]


def trust(place):
    """What one model alone is sure of was found about half as often, against deposits no model saw, as what two name."""
    return 1 if is_known(place) else .5 if place["sure"] < 2 else 0


def known_radius(place):
    return min(place["radius"], WIDEST_KM[place["size"]])


def read_topic(topic):
    return json.loads((KNOWN_PLACES / f"{topic}.json").read_text(encoding="utf8"))["places"]


def load_places():
    """{ore: its named places}. Coal is apart: it has rules and kinds of its own."""
    by_ore = {}
    for topic in sorted(file.stem for file in KNOWN_PLACES.glob("*.json") if file.stem != "coal"):
        for place in read_topic(topic):
            by_ore.setdefault(place["ore"], []).append(place)
    return by_ore


def load_coalfields():
    return read_topic("coal")
