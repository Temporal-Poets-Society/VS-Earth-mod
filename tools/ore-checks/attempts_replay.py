"""Replay of vanilla's loop: is the asked number of tries really made, for every deposit, scale and world height?

The rules, the pass mark and how to run it are in README.md beside this file.
"""
import argparse, os, sys
from functools import lru_cache
from pathlib import Path

import numpy as np

import game_json

sys.stdout.reconfigure(encoding="utf-8")

ROOT = Path(__file__).resolve().parents[2]
STANDARD_HEIGHT = 256              # GenDeposits.GeneratePartial divides the world's height by this
WORLD_HEIGHTS = {"1:100": 384, "1:25": 512, "1:10": 1024}   # the heights Earth's play styles use
LAND_RATES = (0.25, 1.0, 4.0)      # how rich the land is against the world's mean: plan 3.1's floor, mean and first cap
OFF_AT_MOST = 0.15                 # plan 3.3: "within 15 % of the asked rate"

# NoiseOre.GetRandomOre: of 1024 equal draws at a corner of the ore map, how many give which values
HOT, GOOD, POOR = 30, 105, 190     # below 30: 255; below 105: 75-174; below 190: 20-39; the rest: 0
MAP_CORNERS = 400                  # corners along one side of the simulated map
STEPS = 8                          # points between two corners along one axis


def deposits_that_try(vanilla, earth):
    """Every deposit with tries of its own. Children are tried once per parent block and have no rate to round."""
    found = []
    for folder in (vanilla, earth):
        for file in sorted(folder.rglob("*.json")):
            variants = game_json.loads(file.read_text(encoding="utf8"))
            for v in variants if isinstance(variants, list) else [variants]:
                if game_json.field(v, "triesPerChunk"):
                    found.append({
                        "vanilla": folder == vanilla, "file": file.name, "code": game_json.field(v, "code"), "tries": game_json.field(v, "triesPerChunk"),
                        "map": bool(game_json.field(v, "withOreMap", False)),
                        "contrast": game_json.field(v, "oreMapContrast", 1.0), "sub": game_json.field(v, "oreMapSub", 0.0),
                        "height_scaled": game_json.field(v, "scaleWithWorldheight", True)})
    return found


@lru_cache(maxsize=None)
def ore_map(land_rate, contrast, sub):
    """Vanilla's ore map in land of one rate, as the share of land at each of its 256 values (0 to 1 in the loop).
    Spots are drawn more often where the land is richer."""
    draw = np.random.default_rng(1318)
    n = (MAP_CORNERS, MAP_CORNERS)
    number = draw.integers(0, 1024, n) / land_rate
    corner = np.select([number < HOT, number < GOOD, number < POOR],
                       [255, 75 + draw.integers(0, 100, n), 20 + draw.integers(0, 20, n)], 0)
    t = (np.arange(STEPS) + 0.5) / STEPS
    t = t * t * (3 - 2 * t)                       # GameMath.SmoothStep
    across = corner[:, :-1, None] * (1 - t) + corner[:, 1:, None] * t
    between = across[:-1, :, :, None] * (1 - t) + across[1:, :, :, None] * t
    value = np.clip((np.floor(between) - 128) * contrast + 128 - sub, 0, 255).astype(int)
    return np.bincount(value.ravel(), minlength=256) / value.size


def tries_made(wanted):
    """GeneratePartial: the whole tries, and one more when a draw from 0 to 99 lies below 100 times the rest."""
    wanted = np.float32(wanted)
    whole = np.floor(wanted)
    percent = np.ceil(np.float32(100) * (wanted - whole))
    return whole + np.clip(percent, 0, 100) / 100


def mean_tries(deposit, land_rate, factor):
    """Tries a chunk gets and tries its numbers ask for, both as the mean over land of one rate."""
    if deposit["map"]:
        land, richness = ore_map(land_rate, deposit["contrast"], deposit["sub"]), np.arange(256) / 255
    else:
        land, richness = np.array([1.0]), np.array([1.0])
    wanted = deposit["tries"] * richness
    return float((tries_made(wanted * factor) * land).sum()), float((wanted * land).sum())


def made_over_asked(deposit, land_rate, height, earth_height_rule):
    """Tries made over tries asked. Vanilla's deposits are asked what they give in a standard vanilla world, its rounding
    included, times the land's rate: that is the total the plan keeps. Earth's are asked the number in their file."""
    factor = height / STANDARD_HEIGHT if deposit["height_scaled"] and not earth_height_rule else 1.0
    made, asked = mean_tries(deposit, land_rate, factor)
    if deposit["vanilla"]:
        asked = mean_tries(deposit, 1.0, 1.0)[0] * asked / mean_tries(deposit, 1.0, 1.0)[1]
    return made / asked


def replay(deposits, earth_height_rule):
    """Per deposit, the worst ratio over all heights and land rates, and where it was."""
    rows = []
    for d in deposits:
        rates = LAND_RATES if d["map"] else (1.0,)
        cases = [(made_over_asked(d, r, h, earth_height_rule), style, r) for style, h in WORLD_HEIGHTS.items() for r in rates]
        ratio, style, rate = max(cases, key=lambda c: abs(np.log(c[0])))
        rows.append({**d, "ratio": ratio, "style": style, "land": rate, "ok": abs(ratio - 1) <= OFF_AT_MOST})
    return rows


def main():
    ask = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ask.add_argument("--game", type=Path, default=Path(os.environ["APPDATA"]) / "Vintagestory-1.23.0-pre.3")
    ask.add_argument("--vanilla-height", action="store_true", help="without Earth's deposit depth rules 1 (decision 0097)")
    a = ask.parse_args()
    rows = replay(deposits_that_try(a.game / "assets/survival/worldgen/deposits", ROOT / "assets/earth/worldgen/deposits"),
                  not a.vanilla_height)
    for r in sorted(rows, key=lambda r: -abs(np.log(r["ratio"]))):
        if not r["ok"]:
            land = f", land at {r['land']:g} times the mean" if r["map"] else ""
            print(f"off   {r['ratio']:6.2f} times the asked tries: {r['code']} ({r['file']}, {r['tries']:g} per chunk) at {r['style']}{land}")
    off = sum(not r["ok"] for r in rows)
    print(f"{len(rows)} deposits, {off} off by more than {OFF_AT_MOST:.0%}")
    return 1 if off else 0


if __name__ == "__main__":
    sys.exit(main())
