"""Bake ore layers v5's evaporite basins (EA-0176) from the deposit catalogue.

The ore layer rules call a bed an evaporite bed (where salt, potash and gypsum may lie) in an evaporite-bearing sequence of
regional geology, in a bed of gypsum or rock salt, or inside a real salt basin. The basins are the catalogue's evaporite
areas (assets/earth/config/ore-deposits-v1/coal-evaporites.json): the USGS potash tracts (Orris et al. 2014, SIR
2010-5090-S, public domain) and literature outlines, each area whose beds hold rock salt, potash or gypsum.

The file is a frozen copy: ore layers v5 worlds read evaporite-basins-v1.json for good, so the catalogue can grow without
moving them. A later catalogue goes to a new file name with the next ore-layer version.

Usage: .venv\\Scripts\\python.exe -I tools\\ore-data\\bake_evaporite_basins.py <repo root>
"""
import json
import os
import re
import sys

# the ore layer rule "salt" names these codes; an area with one of them in its beds is a salt basin
SALT_CODES = {"halite", "sylvite", "earth-gypsum"}
CATALOGUE = "assets/earth/config/ore-deposits-v1/coal-evaporites.json"
OUT = "assets/earth/config/evaporite-basins-v1.json"


def rings(geometry):
    kind, coords = geometry["type"], geometry["coordinates"]
    polygons = [coords] if kind == "Polygon" else coords if kind == "MultiPolygon" else None
    if polygons is None:
        raise ValueError("geometry type " + kind)
    for polygon in polygons:
        for ring in polygon:
            flat = []
            for lon, lat in ring:
                flat += [round(lon, 4), round(lat, 4)]
            if len(flat) >= 6:
                yield flat


def main(root):
    text = open(os.path.join(root, CATALOGUE), encoding="utf-8").read()
    catalogue = json.loads(re.sub(r"^\s*//.*$", "", text, flags=re.M))
    basins = []
    for area in catalogue["areas"]:
        codes = {b.get("code") for b in area.get("beds", [])}
        if not codes & SALT_CODES:
            continue
        basins.append({"id": area["id"], "name": area["name"], "age": area.get("age"), "src": area.get("src"),
                       "rings": list(rings(area["geometry"]))})
    out = {
        "_comment": "Ore layers v5 (EA-0176): real salt basins, inside which every non-Precambrian sedimentary bed is an "
                    "evaporite bed. Baked by tools/ore-data/bake_evaporite_basins.py from " + CATALOGUE + " (areas with "
                    "rock salt, potash or gypsum beds: USGS potash tracts, Orris et al. 2014, public domain, and literature "
                    "outlines). Frozen: v5 worlds read this file for good. Rings: lon, lat pairs, even-odd.",
        "version": 1,
        "basins": basins,
    }
    with open(os.path.join(root, OUT), "w", encoding="utf-8", newline="\n") as f:
        f.write("{\n")
        f.write(' "_comment": ' + json.dumps(out["_comment"]) + ",\n")
        f.write(' "version": 1,\n "basins": [\n')
        for i, b in enumerate(basins):
            f.write("  " + json.dumps(b, separators=(",", ":"), ensure_ascii=False) + (",\n" if i < len(basins) - 1 else "\n"))
        f.write(" ]\n}\n")
    points = sum(len(r) // 2 for b in basins for r in b["rings"])
    print(len(basins), "basins,", points, "points,", os.path.getsize(os.path.join(root, OUT)), "bytes")


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", ".."))
