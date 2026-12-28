"""Is every recipe and setting whole? Needs no maps and no game. Run: python tools/ore-types/test_ore_types.py"""
import json, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
CONFIG = HERE.parents[1] / "assets/earth/config"
sys.path[:0] = [str(HERE), str(HERE.parent / "ore-maps")]
from known_places import is_known, load_coalfields
from places_of_ores import places_of_ores
from vanilla_amounts import RESOURCES

KEYS = {"says", "map", "resource", "ore", "grades", "hosts", "scattered", "known", "sources"}
SHAPE = {"long", "broad", "tall", "lean", "filled", "top"}
ON_TOP = {"salt-domes"}             # stand on a hundredth of the land only, besides the beds there
LOWEST = 110                       # blocks from the ground to the bottom of the world at the sea level measured


def faults(recipes, settings):
    """Every fault as a sentence."""
    chances, amounts = settings["chances"], settings["amounts"]
    for what, names in (("chances", chances["kinds"]), ("amounts", amounts["kinds"])):
        for name in set(recipes) ^ set(names): yield f"{name}: in {what} or in a file, not in both"
    for name in set(RESOURCES) ^ {r["resource"] for r in recipes.values()}: yield f"{name}: today's amount or its recipes are missing"
    for resource in RESOURCES:
        total = sum(chances["kinds"].get(n, 0) for n, r in recipes.items() if r["resource"] == resource and n not in ON_TOP)
        if not 0 < total <= 1 + 1e-9: yield f"{resource}: its kinds sum to {total}"
    form = settings["shapes"]
    if not (0 <= form["uneven"] < 1 and 0 <= form["bend"] < .5 and form["waves"] >= 1): yield f"shapes out of range: {form}"
    places, coals = places_of_ores(), {p["ore"] for p in load_coalfields()}
    for name, r in recipes.items():
        if set(r) - {"rest", "kind", "named"} != KEYS: yield f"{name}: keys {set(r) ^ KEYS}"
        if r["kind"] not in coals if "kind" in r else not any(map(is_known, places.get(r["map"], []))): yield f"{name}: no known places"
        if ("*" in r["ore"]) != bool(r["grades"]): yield f"{name}: grades do not fit the block"
        if not r["hosts"] or len(set(r["hosts"])) < len(r["hosts"]): yield f"{name}: rocks missing or twice"
        if not r["sources"]: yield f"{name}: no source"
        for form in ("scattered", "known"):
            s = r[form]
            if set(s) - {"worn"} != SHAPE | ({"apart"} if form == "known" else set()): yield f"{name}: {form} has keys {sorted(s)}"
            if any(s[k][0] > s[k][1] or s[k][0] < 0 for k in ("long", "broad", "tall", "top")): yield f"{name}: {form} runs backwards"
            if not 0 < s["filled"] <= 1: yield f"{name}: {form} filled {s['filled']}"
            if s["top"][1] + s["tall"][1] * (1 - s.get("worn", 0)) > LOWEST: yield f"{name}: {form} goes below the world"


def read():
    return ({f.stem: json.loads(f.read_text(encoding="utf8")) for f in (CONFIG / "ore-types").glob("*.json")},
            json.loads((CONFIG / "ore-settings.json").read_text(encoding="utf8")))


def test_all_whole():
    assert not list(faults(*read())), "\n".join(faults(*read()))


def test_finds_mistakes():
    """Each mistake put in is found."""
    def spoilt(change):
        recipes, settings = read(); change(recipes, settings); return list(faults(recipes, settings))
    assert spoilt(lambda r, s: r.pop("tin-veins"))
    assert spoilt(lambda r, s: s["chances"]["kinds"].update({"porphyry-copper": .6}))
    assert spoilt(lambda r, s: r["gold-veins"].update(map="nowhere"))
    assert spoilt(lambda r, s: r["salt-domes"]["known"].update(tall=[88, 130]))
    assert spoilt(lambda r, s: r["salt-beds"].update(grades=["poor"]))
    assert spoilt(lambda r, s: r["salt-beds"]["known"].pop("apart"))
    assert spoilt(lambda r, s: s["shapes"].update(uneven=1.2))


if __name__ == "__main__":
    test_all_whole(); test_finds_mistakes(); print("ok")
