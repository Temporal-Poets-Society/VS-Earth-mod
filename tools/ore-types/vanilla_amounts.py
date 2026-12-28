"""How much ore does a world of today hold, and how much lies at one of its spots? Vanilla's deposits, and those Earth adds.

Vanilla's rock layers are drawn for many random columns from the game's own files (rockstrata.json,
geologicprovinces.json) in the order GenRockStrataNew lays them. A scattered spot of the ore rules holds what a spot holds here.
"""
import os, sys
from pathlib import Path
import numpy as np

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "ore-checks"))
import game_json
from attempts_replay import ore_map

GAME = Path(os.environ["APPDATA"]) / "Vintagestory-1.23.0-pre.5/assets/survival/worldgen"
HEIGHT, SEA = 256, 110          # a standard vanilla world
COLUMNS = 20000
EARTH = HERE.parents[1] / "assets/earth/worldgen/deposits"
# What each ore gives, and the deposits of today that hold it. Those with another name than the ore are spelled out.
RESOURCES = {"copper": ("nativecopper", "malachite", "surfacecopper"), "tin": ("cassiterite", "surfacecassiterite"),
             "iron": ("limonite", "hematite", "magnetite"), "coal": ("lignite", "bituminouscoal", "anthracite"),
             "lead": ("galena",), "zinc": ("sphalerite",), "silver": ("silver",), "gold": ("gold",), "bismuth": ("bismuthinite",),
             "tungsten": ("wolframite",), "grey copper": ("tetrahedrite",), "chromium": ("chromite",), "nickel": ("pentlandite",),
             "titanium": ("ilmenite",), "manganese": ("rhodochrosite",), "mercury": ("cinnabar",), "platinum": ("sperrylite",),
             "white lead": ("cerussite",), "weathered zinc": ("smithsonite", "hemimorphite"), "wulfenite": ("wulfenite",),
             "vanadinite": ("vanadinite",), "azurite": ("azurite",), "pyrite": ("pyrite",), "fluorite": ("fluorite",),
             "graphite": ("graphite",), "sulfur": ("sulfur",), "alum": ("alum",), "borax": ("borax",), "kernite": ("kernite",),
             "phosphorite": ("phosphorite",), "salt": ("halite",), "potash": ("sylvite",), "gypsum": ("earth-gypsum",), "lapis": ("lapis",),
             "diamond": ("diamond",), "emerald": ("emerald",), "topaz": ("topazamber", "topazblue", "topazpink"),
             "tourmaline": ("tourmalinerubellite", "tourmalineschorl", "tourmalineverdelite", "tourmalinewatermelon"),
             "beryl": ("berylaquamarine", "berylbixbite"), "ruby": ("corundumruby",), "sapphire": ("corundumsapphire",), "spinel": ("spinelred",),
             "garnet": ("garnetalmandine", "garnetandradite", "garnetgrossular", "garnetpyrope", "garnetspessartine", "garnetuvarovite"),
             "peridot": ("peridot",), "marble": ("whitemarble", "redmarble", "greenmarble"), "travertine": ("travertine",),
             "obsidian": ("rock-obsidian",)}


def lower(x):
    """Vanilla writes the same key with different capitals."""
    if isinstance(x, dict): return {k.lower(): lower(v) for k, v in x.items()}
    return [lower(i) for i in x] if isinstance(x, list) else x


def read(path):
    return lower(game_json.loads(path.read_text(encoding="utf-8-sig")))


def simplex(x, y, seed):
    """Plain two-dimensional simplex noise, about -1 to 1."""
    turn = np.random.default_rng(seed).permutation(256); turn = np.r_[turn, turn]
    f, g = .5 * (3 ** .5 - 1), (3 - 3 ** .5) / 6
    i, j = np.floor(x + (x + y) * f).astype(int), np.floor(y + (x + y) * f).astype(int)
    x0, y0 = x - i + (i + j) * g, y - j + (i + j) * g
    right = x0 > y0; total = 0
    for di, dj in ((0 * right, 0 * right), (right * 1, ~right * 1), (1 + 0 * right, 1 + 0 * right)):
        u, v = x0 - di + (di + dj) * g, y0 - dj + (di + dj) * g
        a = turn[(i + di) % 256 + turn[(j + dj) % 256]] * np.pi / 4
        total = total + np.clip(.5 - u * u - v * v, 0, None) ** 4 * (np.cos(a) * u + np.sin(a) * v)
    return total * 99.2


def rock_columns(draw):
    """The rock at each depth below ground, one row per random column of a vanilla world."""
    strata, provinces = read(GAME / "rockstrata.json")["variants"], read(GAME / "geologicprovinces.json")["variants"]
    ground = SEA + draw.gamma(1.5, 10, COLUMNS).astype(int)
    weight = np.array([p["weight"] for p in provinces], float)
    province = draw.choice(len(provinces), COLUMNS, p=weight / weight.sum())
    x, z = draw.random((2, COLUMNS)) * 1e6
    names = [s["blockcode"].replace("rock-", "") for s in strata]
    rock = np.full((COLUMNS, SEA), names.index("granite"))
    low, high, used = np.ones(COLUMNS, int), ground.copy(), {}
    depth = np.arange(SEA)[None] + .5
    for n, s in enumerate(strata):
        group = s["rockgroup"].lower()
        room = np.array([p["rockstrata"].get(group, {"maxthickness": 0})["maxthickness"] for p in provinces])[province]
        noise = np.zeros(COLUMNS)
        for k, (a, t, f) in enumerate(zip(s["amplitudes"], s["thresholds"], s["frequencies"])):
            v = simplex(x / 16 * f / 32, z / 16 * f / 32, 97 * n + k) * a * HEIGHT
            noise += np.sign(v) * np.maximum(0, np.abs(v) - t * HEIGHT)
        thick = np.minimum(room - used.get(group, 0), np.clip(noise, 0, 255).astype(int))
        if group == "sedimentary": thick = thick - (ground - SEA) // 2
        thick = np.where(thick < 2, 0, thick); thick = np.clip(np.minimum(thick, high - low + 1), 0, None)
        used[group] = used.get(group, 0) + thick
        down = s["gendir"].lower() == "topdown"
        top = np.where(down, ground - high, ground - low - thick + 1)
        rock = np.where((depth >= top[:, None]) & (depth < (top + thick)[:, None]), n, rock)
        low, high = np.where(down, low, low + thick), np.where(down, high - thick, high)
    return np.array(names)[rock]


def spread(d, draw, n):
    """Draws of one of the game's random numbers (NatFloat)."""
    if isinstance(d, (int, float)): return np.full(n, float(d))
    kind, mean, var = (d.get("dist") or "uniform").lower(), d.get("avg", 0), d.get("var", 0)
    r = lambda k: draw.random((k, n))
    if kind.endswith("invexp"): return mean + r({"invexp": 2, "stronginvexp": 3, "strongerinvexp": 4}[kind]).prod(0) * var
    return mean + (r({"uniform": 1, "triangle": 2, "gaussian": 3, "narrowgaussian": 6}[kind]).mean(0) - .5) * 2 * var


def body_blocks(attributes, draw, n=1500):
    """Mean blocks of one of vanilla's discs: an oval with a ragged edge, thinner towards it."""
    total = 0
    for r, t in zip(np.minimum(64, spread(attributes["radius"], draw, n).astype(int)), spread(attributes["thickness"], draw, n)):
        if r <= 0: continue
        q = np.clip(draw.random() - .5, -.25, .25); a, b = r - int(r * q), r + int(r * q)
        u, v = np.mgrid[-a:a + 1, -b:b + 1]
        inside = 1 - (draw.random() * .2 if r > 3 else 0) - u * u / max(a, 1) ** 2 - v * v / max(b, 1) ** 2
        total += (max(t, 0) * np.clip(inside * 2 - .2, 0, 1) * (inside >= 0)).sum()
    return total / n


def depths(d):
    """The shallowest and deepest blocks below ground a deposit may lie at."""
    a = d["attributes"]
    if "yposrel" in a:
        y = a["yposrel"]; whole = HEIGHT if "anywhere" in d["generator"] else SEA
        return max(0, SEA - whole * (y["avg"] + y.get("var", 0))), min(SEA, SEA - whole * (y["avg"] - y.get("var", 0)))
    return max(0, a["depth"]["avg"] - a["depth"]["var"]), a["depth"]["avg"] + a["depth"]["var"]


def inside_blocks(child, parent, draw, n=1500):
    """Mean blocks of one cloud of ore inside a body of another: tries thrown into a cube round a block of that body."""
    a, side = child["attributes"], 0
    side = 2 * (spread(a["radius"], draw, n).astype(int) + 1) + 1
    thick = np.maximum(1, spread(parent["attributes"]["thickness"], draw, n))
    room = side ** 2 * np.minimum(side, thick)                                     # blocks of the parent in the cube
    return (room * (1 - np.exp(-spread(a["randomtries"], draw, n) / side ** 3))).mean()


def deposits():
    """Today's deposits of those ores: rocks, depths, tries per chunk where the ore map is full, its mean, blocks per body."""
    draw, wanted = np.random.default_rng(1318), [c for codes in RESOURCES.values() for c in codes]
    for file in [*sorted((GAME / "deposits").rglob("*.json")), *sorted(EARTH.glob("*.json"))]:
        for d in read(file) if isinstance(read(file), list) else []:
            inside = d["attributes"].get("inblock") or {}
            hosts = inside.get("allowedvariants") or [k.split("-")[-1] for k in inside.get("allowedvariantsbyinblock") or {}] or [inside.get("code", "").split("-")[-1]]
            full = lambda x: (ore_map(1.0, x.get("oremapcontrast", 1.0), x.get("oremapsub", 0.0)) * np.arange(256) / 255).sum() if x.get("withoremap") else 1
            row = lambda x, tries, blocks, mean: dict(code=x["code"], tries=tries, mapped=mean < 1, mean=mean, hosts=set(hosts), depths=depths(d), blocks=blocks, vanilla=file.parent != EARTH)
            body = body_blocks(d["attributes"], draw) if d["code"] in wanted or d.get("childdeposits") else 0
            if d["code"] in wanted: yield row(d, d["triesperchunk"], body, full(d))
            for c in d.get("childdeposits") or []:                                 # every block of the body may carry a cloud, one in 1,024 for each try
                if c["code"] in wanted: yield row(c, d["triesperchunk"] * body * c["triesperchunk"] / 1024, inside_blocks(c, d, draw), full(c) * full(d))


def host_share(rock, hosts, depths):
    """The share of the depths a deposit may lie at that is rock it may replace."""
    lo, hi = int(depths[0]), max(int(depths[0]) + 1, int(np.ceil(depths[1])))
    return np.isin(rock[..., lo:hi], list(hosts)).mean(-1)


def amounts():
    """Blocks per chunk of land: by deposit, and the sum by ore."""
    rock, rows = rock_columns(np.random.default_rng(7)), []
    for d in deposits():
        rows.append({**d, "host": host_share(rock, d["hosts"], d["depths"]).mean()})
        rows[-1]["amount"] = d["tries"] * d["mean"] * d["blocks"] * rows[-1]["host"]
    return rows, {m: sum(r["amount"] for r in rows if r["code"] in codes) for m, codes in RESOURCES.items()}, rock


if __name__ == "__main__":
    rows, metals, rock = amounts()
    for at in (2, 20, 50, 90):
        name, count = np.unique(rock[:, at], return_counts=True)
        print(f"rock {at} down:", ", ".join(f"{name[i]} {100 * count[i] / len(rock):.0f}" for i in np.argsort(-count)[:9]))
    for r in rows: print(f"{r['code']:20s} {r['tries']:6.2f} tries, map mean {r['mean']:.3f}, body {r['blocks']:6.0f}, host {r['host']:.0%}: {r['amount']:6.1f} blocks per chunk")
    print({m: round(v, 1) for m, v in metals.items()})
