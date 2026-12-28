"""Deposit score: does a richness map put the known deposits of a type on its richest land?

The rules, the pass marks and how to run it are in README.md beside this file.
"""
import argparse, hashlib, json, re, sys
from pathlib import Path

import numpy as np

from land_grid import COLS, COUNTRIES_IN, ROWS, Land, add_data_folders, read_atlas_layer, read_catalogue, read_land

sys.stdout.reconfigure(encoding="utf-8")

TYPES = Path(__file__).with_name("deposit-types.json")
SPLIT_SALT = "ore-checks-2026-12-13"   # never changed: another salt would move countries a recipe was tuned on into the test
MOST_PER_COUNTRY = 20              # a country's deposits together weigh at most this many
REDRAWS = 400                      # draws of the countries for the range of the score
EQUAL_TO = 4                       # decimals at which two cells count as equally rich

PASS_SCORE = 0.65                  # plan 3.3
PASS_ABOVE_HOST = 0.10             # plan 3.3
RICHEST_LAND = 0.10                # "the best tenth of land" ...
PASS_IN_RICHEST = 0.20             # ... "holds at least twice its share"
FEWEST_COUNTRIES = 5               # test countries below which a type is not judged
FEWEST_IN_REGION = 10              # deposits below which a region is not judged
WELL_KNOWN = {"United States and Canada": {"USA", "CAN"}, "Australia": {"AUS"}, "Europe": "Europe"}   # a set of country codes, or a continent


def deposits_of_type(kind, deposits):
    """The deposits a type's line in deposit-types.json asks for, by source, metal, type words and shape."""
    def belongs(d):
        words = (d.get("type") or "").lower()
        return (("src" not in kind or d["src"] in kind["src"])
                and ("layer" not in kind or d["layer"] in kind["layer"])
                and ("words" not in kind or re.search(kind["words"], words) is not None)
                and ("not_words" not in kind or re.search(kind["not_words"], words) is None)
                and ("not_shape" not in kind or d["shape"] != kind["not_shape"]))
    return [d for d in deposits if belongs(d)]


def is_test_country(code):
    """Half the countries, by a hash nobody chose: recipes are worked on in the others only."""
    return hashlib.sha256(f"{SPLIT_SALT}:{code}".encode()).digest()[0] % 2 == 1


def cells_of(deposits, land):
    """Row, column and country code of each deposit that lies on a land cell."""
    cells = []
    for d in deposits:
        row = min(ROWS - 1, int((90 - d["lat"]) * 10))
        col = int((d["lon"] + 180) * 10) % COLS
        if land.country[row, col] > 0:
            cells.append((row, col, land.codes[land.country[row, col]]))
    return cells


def land_rank(richness, land, where):
    """For every cell, the share of the land in `where` that is poorer: from `low` to `high` where cells are equal."""
    values, area = np.round(richness, EQUAL_TO), land.area * where
    levels, index = np.unique(values[where], return_inverse=True)
    share = np.bincount(index, weights=area[where]) / area.sum()
    high = np.cumsum(share)
    at = np.clip(np.searchsorted(levels, values), 0, len(levels) - 1)
    return high[at] - share[at], high[at]


def country_weights(codes):
    """One per deposit, less where a country has more than MOST_PER_COUNTRY."""
    count = {c: codes.count(c) for c in set(codes)}
    return np.array([min(1.0, MOST_PER_COUNTRY / count[c]) for c in codes])


def score(middle, codes):
    """Mean land rank of the deposits: 0.5 is chance, 1 is every deposit on the richest land."""
    return float(np.average(middle, weights=country_weights(codes)))


def score_range(middle, codes):
    """The score's 90 % range when the countries themselves are drawn again."""
    names, draw = sorted(set(codes)), np.random.default_rng(1318)
    weight, codes = country_weights(codes), np.array(codes)
    top = {c: (weight[codes == c] * middle[codes == c]).sum() for c in names}
    size = {c: weight[codes == c].sum() for c in names}
    drawn = [draw.choice(names, len(names)) for _ in range(REDRAWS)]
    scores = [sum(top[c] for c in d) / sum(size[c] for c in d) for d in drawn]
    return tuple(float(v) for v in np.quantile(scores, (0.05, 0.95)))


def share_in_richest(low, high):
    """Share of deposits on the richest tenth of land; where the tenth ends inside a level, that part of the level."""
    floor = 1 - RICHEST_LAND
    return float(np.mean(np.clip((high - floor) / np.maximum(high - low, 1e-12), 0, 1)))


def in_region(region, land):
    """The cells of a well-known region."""
    wanted = [i for i, c in enumerate(land.codes) if c and (c in region if isinstance(region, set) else land.continent[c] == region)]
    return np.isin(land.country, wanted)


def measure(richness, deposits, land):
    """Every number the verdict and the report need for one map and one type."""
    richness = np.nan_to_num(richness)
    cells = cells_of(deposits, land)
    result = {"deposits": len(cells), "regions": {}}
    for name, test in (("work", False), ("test", True)):
        mine = [c for c in cells if is_test_country(c[2]) == test]
        codes = [c[2] for c in mine]
        result[name + "_countries"], result[name + "_deposits"] = len(set(codes)), len(mine)
        if not mine:
            continue
        where = np.isin(land.country, [i for i, c in enumerate(land.codes) if c and is_test_country(c) == test])
        low, high = land_rank(richness, land, where)
        rows, cols = np.array([c[0] for c in mine]), np.array([c[1] for c in mine])
        middle = (low[rows, cols] + high[rows, cols]) / 2
        result[name] = score(middle, codes)
        result[name + "_range"] = score_range(middle, codes)
    for name, region in WELL_KNOWN.items():
        where = in_region(region, land)
        mine = [(r, c) for r, c, _ in cells if where[r, c]]
        if len(mine) >= FEWEST_IN_REGION:
            low, high = land_rank(richness, land, where)
            rows, cols = np.array([c[0] for c in mine]), np.array([c[1] for c in mine])
            result["regions"][name] = share_in_richest(low[rows, cols], high[rows, cols])
    return result


def verdict(result, host_score):
    """'pass', 'too few to judge', or what failed."""
    if result["test_countries"] < FEWEST_COUNTRIES:
        return "too few to judge"
    failed = []
    if result["test"] <= PASS_SCORE:
        failed.append("score")
    if host_score is not None and result["test"] < host_score + PASS_ABOVE_HOST:
        failed.append("not better than host rock")
    failed += [f"richest tenth in {n}" for n, share in result["regions"].items() if share < PASS_IN_RICHEST]
    return "fails: " + ", ".join(failed) if failed else "pass"


def line(kind, result, word):
    test = "{:.2f} ({:.2f}-{:.2f})".format(result["test"], *result["test_range"]) if "test" in result else "-"
    work = f"{result['work']:.2f}" if "work" in result else "-"
    regions = ", ".join(f"{n} {s:.2f}" for n, s in result["regions"].items()) or "-"
    typed = " [typed data]" if kind.get("typed") else ""
    return (f"{kind['name']}{typed}\n    {result['deposits']} deposits; test {test} in {result['test_countries']} countries, "
            f"{result['test_deposits']} deposits; work {work} in {result['work_countries']}\n    richest tenth: {regions}\n    {word}")


def main():
    ask = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ask.add_argument("--host", action="store_true", help="score today's host-rock maps")
    ask.add_argument("--maps", type=Path, help=".npz with one 1800 x 3600 array per type id")
    add_data_folders(ask)
    ask.add_argument("--out", type=Path, help="write the numbers as JSON")
    a = ask.parse_args()
    if a.host == bool(a.maps):
        ask.error("give --host or --maps")
    land, deposits = read_land(a.raw / COUNTRIES_IN), read_catalogue()
    maps = np.load(a.maps) if a.maps else None
    report, all_pass = {}, True
    for kind in json.loads(TYPES.read_text(encoding="utf8"))["types"]:
        mine = deposits_of_type(kind, deposits)
        host = measure(read_atlas_layer(a.atlas, "ore-host-" + kind["host"]), mine, land)
        if a.host:
            result, word = host, verdict(host, None)
        elif kind["id"] in maps:
            result = measure(maps[kind["id"]], mine, land)
            word = verdict(result, host.get("test")) + (f" (host rock {host['test']:.2f})" if "test" in host else "")
        else:
            print(f"{kind['name']}\n    no map")
            all_pass = False
            continue
        all_pass &= word.startswith("pass")
        report[kind["id"]] = {**result, "verdict": word}
        print(line(kind, result, word))
    if a.out:
        a.out.write_text(json.dumps(report, indent=1), encoding="utf8")
    return 0 if all_pass else 1


if __name__ == "__main__":
    sys.exit(main())
