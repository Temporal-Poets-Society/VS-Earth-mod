"""Reads the national geology maps once, Macrostrat's and Argentina's own: which rock units lie in each 0.1 degree cell.

Writes national-units.npz (pairs of cell and unit, small units kept) and national-units.json (each unit's words, ages and map).
The maps in tools/ground/maps_left_out.py are not read.
"""
import argparse, json, sys
from multiprocessing import Pool
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

from layers import COLS, NATIONAL_UNITS, OUT, RAW, ROWS, TOOLS

sys.path.insert(0, str(TOOLS / "ground"))
import mvt
import read_argentina
from maps_left_out import is_left_out

PIXELS = 256                       # a tile is drawn at this size: about 0.011 degrees, so a small body still marks its cell
WORDS = ["name", "lith", "descrip", "comments", "age"]
WORKERS = 6


def polygons(rings):
    """The rings of a feature as polygons: an outer ring, and after it its holes, which run the other way round."""
    result = []
    for ring in rings:
        if len(ring) >= 3:
            turn = sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(ring, ring[1:] + ring[:1]))
            if turn > 0:
                result.append([ring])
            elif turn < 0 and result:
                result[-1].append(ring)
    return result


def draw_polygon(image, rings, number):
    """Draws a polygon and leaves what is drawn already inside its holes. Its own edge is always drawn, so that a thin one still marks its cells."""
    outer, *holes = rings
    if not holes:
        ImageDraw.Draw(image).polygon(outer, fill=number, outline=number)
        return
    mask = Image.new("1", image.size)
    draw = ImageDraw.Draw(mask)
    draw.polygon(outer, fill=1, outline=1)
    for hole in holes:
        draw.polygon(hole, fill=0, outline=1)
    draw.line(outer + outer[:1], fill=1)
    image.paste(number, (0, 0), mask)


def units_in_tile(path):
    """(cells, units, words of units) of one tile. Later polygons lie on top, as the map draws them."""
    zoom, x, y = map(int, path.stem.split("_"))
    layer = mvt.decode(path.read_bytes()).get("units")
    if not layer:
        return None
    image = Image.new("I", (PIXELS, PIXELS), 0)
    scale, seen, found = PIXELS / layer["extent"], [None], {}
    for feature in layer["features"]:
        facts = feature["props"]
        if is_left_out(facts["source_id"]):
            continue
        unit = int(facts["legend_id"])
        if unit not in found:
            found[unit] = len(seen)
            seen.append((unit, {"text": " | ".join(str(facts.get(w) or "") for w in WORDS), "map": facts.get("ref_name") or "", "source": int(facts["source_id"]),
                                "class": facts.get("lith_class1") or "", "type": facts.get("lith_type1") or "",
                                "youngest": facts.get("best_age_top"), "oldest": facts.get("best_age_bottom")}))
        for rings in polygons(feature.get("rings") or []):
            draw_polygon(image, [[(px * scale, py * scale) for px, py in ring] for ring in rings], found[unit])
    down, across = np.nonzero(np.asarray(image))
    if len(down) == 0:
        return None
    tiles = 2 ** zoom
    lon = (x + (across + .5) / PIXELS) / tiles * 360 - 180
    lat = np.degrees(np.arctan(np.sinh(np.pi * (1 - 2 * (y + (down + .5) / PIXELS) / tiles))))
    cell = np.clip(((90 - lat) * 10).astype(int), 0, ROWS - 1) * COLS + np.clip(((lon + 180) * 10).astype(int), 0, COLS - 1)
    pairs = np.unique(np.stack([cell, np.asarray(image)[down, across]], 1), axis=0)
    ids = np.array([0] + [unit for unit, _ in seen[1:]])
    return pairs[:, 0], ids[pairs[:, 1]], dict(seen[1:])


def main():
    ask = argparse.ArgumentParser(description=__doc__)
    ask.add_argument("--tiles", type=Path, default=RAW / "macrostrat/carto-z7")
    tiles = sorted(ask.parse_args().tiles.glob("*.mvt"))
    cells, units, words = [], [], {}
    with Pool(WORKERS) as pool:
        for result in pool.imap_unordered(units_in_tile, tiles, chunksize=16):
            if result:
                cells.append(result[0]); units.append(result[1])
                for unit, facts in result[2].items():
                    words.setdefault(unit, facts)
    own_cells, own_units, own_words = read_argentina.read(max(words) + 1, draw_polygon)
    cells.append(own_cells); units.append(own_units); words.update(own_words)
    pairs = np.unique(np.stack([np.concatenate(cells), np.concatenate(units)], 1), axis=0)
    OUT.mkdir(parents=True, exist_ok=True)
    np.savez_compressed(NATIONAL_UNITS, cell=pairs[:, 0].astype(np.int32), unit=pairs[:, 1].astype(np.int32))
    NATIONAL_UNITS.with_suffix(".json").write_text(json.dumps(words, ensure_ascii=False), encoding="utf8")
    print(f"{len(tiles)} tiles, {len(words)} units, {len(own_words)} of them Argentina's own, {len(pairs)} pairs of cell and unit")


if __name__ == "__main__":
    main()
