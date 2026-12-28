"""What the ore rules give: how much ore, and how far a player walks to it. The rules and how to run are in README.md.

Every rule of that page has one function here, so a number can be traced to its rule. Every number a rule uses comes
from assets/earth/config/ore-settings.json (chances and amounts) or ore-types/*.json (rock, shape, depth).
"""
import json, re, sys
from pathlib import Path
import numpy as np
from scipy.ndimage import map_coordinates
from scipy.spatial import cKDTree

HERE = Path(__file__).resolve().parent
CONFIG = HERE.parents[1] / "assets/earth/config"
sys.path[:0] = [str(HERE.parent / "ore-maps"), str(HERE.parent / "ore-checks")]
from earth_rock import host_share
from vanilla_amounts import RESOURCES, amounts, host_share as vanilla_host_share
from known_places import is_known, known_radius, load_coalfields
from land_cells import LandCells
from layers import OUT, Layers
from places_of_ores import places_of_ores
from salt_domes import dome_ground

LEVELS = OUT / "ore-levels.npz"
CANNOT, POSSIBLE, LIKELY, KNOWN = range(4)
GROUND = {POSSIBLE: "possible", LIKELY: "likely", KNOWN: "known"}
SIZE = {1: "small", 2: "middle", 3: "worldClass"}
CELL = {"1:100": 111.3, "1:10": 1113.2}             # blocks along one map cell of 0.1 degrees
# How vanilla draws its ore map: blocks between two corners, and the shares of corners at 255; 75-174 or more; 20-39 or more.
CORNER = 256
HOT, GOOD, POOR = 30 / 1024, 105 / 1024, 190 / 1024
VANILLA_MEAN = HOT + (GOOD - HOT) * 124.5 / 255 + (POOR - GOOD) * 29.5 / 255
FAIR = .25                                          # measuring only: the map value that counts as a spot worth digging
OUTSIDE_KM = 16                                     # a place without any of its rock looks this far
TURN, STEP = np.pi * (3 - 5 ** .5), (5 ** .5 - 1) / 2   # the golden angle and ratio: neighbours in a field never line up


def read_settings(changes=()):
    """The settings file, with changes like chances.ground.possible=0.1 on top."""
    settings = json.loads((CONFIG / "ore-settings.json").read_text(encoding="utf8"))
    for change in changes:
        path, value = change.split("=")
        *parts, last = path.split("."); at = settings
        for part in parts: at = at[part]
        if last not in at: raise SystemExit(f"no setting {path}")
        at[last] = float(value)
    return settings


def recipes():
    return {f.stem: json.loads(f.read_text(encoding="utf8")) for f in sorted((CONFIG / "ore-types").glob("*.json"))}


# Shape and depth

def smooth(draw, shape, waves):
    """Smooth noise over a grid, about -1 to 1: waves of this many to the grid's length, and half as strong ones twice as fine."""
    total = np.zeros(shape)
    for strength, n in ((2 / 3, waves), (1 / 3, 2 * waves)):
        at = [np.linspace(0, n, k) for k in shape]
        at = np.meshgrid(*(np.floor(p) + (p % 1) ** 2 * (3 - 2 * (p % 1)) for p in at), indexing="ij")
        total += strength * map_coordinates(draw.uniform(-1, 1, (int(n) + 2,) * len(shape)), at, order=1)
    return total


def body(size, draw, form, shrink=1.):
    """One body as a solid of blocks (along, across, down): an oval with an uneven edge, bent, leaning, partly filled, its top perhaps worn away."""
    half = np.array([draw.uniform(*size[k]) * shrink / 2 for k in ("long", "broad", "tall")]); half = np.maximum(half, .5)
    flat, bend = int(half.argmin()), form["bend"] * 2 * half.max()               # it bends to its thin side
    reach = half * (1 + form["uneven"]) + 1; reach[1] += size["lean"] * reach[2]; reach[flat] += bend
    grid = list(np.meshgrid(*(np.arange(-int(r), int(r) + 1.) for r in reach), indexing="ij"))
    grid[1] = grid[1] - size["lean"] * grid[2]
    side = list(grid[0].shape); side[flat] = 1
    grid[flat] = grid[flat] - bend * smooth(draw, [n for n in side if n > 1], form["waves"]).reshape(side)
    edge = 1 + form["uneven"] * smooth(draw, grid[0].shape, form["waves"])
    out = [(g / h) ** 2 for g, h in zip(grid, half)]
    thin = np.abs(grid[flat] - 1e-9) <= .5                                       # at least one block thick, so a thin bed has no gaps
    inside = np.where(thin, sum(out) - out[flat], sum(out)) <= edge ** 2
    layers = np.flatnonzero(inside.any((0, 1)))
    inside = inside[:, :, layers[0] + int(len(layers) * size.get("worn", 0)):layers[-1] + 1]
    return inside & (draw.random(inside.shape) < size["filled"])


def body_blocks(size, form, n):
    draw = np.random.default_rng(1318)
    return np.mean([body(size, draw, form).sum() for _ in range(n)])


# Scattered spots

def corner_value(chance, number, size):
    """The ore map at one corner, 0 to 1: vanilla's draw, at this many times vanilla's chance."""
    return np.select([number < HOT * chance, number < GOOD * chance, number < POOR * chance], [1., (75 + 100 * size) / 255, (20 + 20 * size) / 255], 0.)


def between(corners, steps):
    """Vanilla's smooth step between four corners."""
    t = (np.arange(steps) + .5) / steps; t = t * t * (3 - 2 * t)
    a = (corners[:, :-1, None] * (1 - t) + corners[:, 1:, None] * t).reshape(len(corners), -1)
    b = a[:-1, None] * (1 - t)[None, :, None] + a[1:, None] * t[None, :, None]
    return b.reshape(-1, a.shape[1])


def vanilla_spots(rows):
    """Per ore: how many ore maps today's world draws for it, and the ore blocks per chunk at a full spot in the right rock."""
    out = {}
    for resource, codes in RESOURCES.items():
        here = [r for r in rows if r["code"] in codes]
        here = [r for r in here if r["mapped"]] or here              # an ore without a map lies evenly: its spots hold the same in sum
        blocks = {c: sum(r["tries"] * r["mean"] * r["blocks"] for r in here if r["code"] == c) for c in {r["code"] for r in here}}
        weight = {c: max(.01, np.mean([r["host"] for r in here if r["code"] == c])) for c in blocks}
        out[resource] = len(blocks), sum(blocks[c] * weight[c] for c in blocks) / sum(weight.values()) / VANILLA_MEAN
    return out


# Known places

def coal_kind(land):
    """The kind of the nearest known coalfield, for each land cell."""
    fields = load_coalfields()
    point = lambda lon, lat: np.stack([np.cos(np.radians(lat)) * np.cos(np.radians(lon)), np.cos(np.radians(lat)) * np.sin(np.radians(lon)), np.sin(np.radians(lat))], -1)
    _, near = cKDTree(point(*np.array([(p["lon"], p["lat"]) for p in fields], float).T)).query(point(land.lon, land.lat))
    return np.array([p["ore"] for p in fields])[near]


def has_rock(land, place, rock, kilometres):
    cells = land.within(place, kilometres)
    return len(cells) > 0 and rock[cells].max() > 0


def field_cell(land, place, rock, least, kilometres):
    """Where the ore of a known place lies: the land cell nearest to its middle with enough of the right rock, else the best one."""
    cells = land.within(place, kilometres)
    if not len(cells): return None
    good = cells[rock[cells] >= least]
    return good[land._away(good, place).argmin()] if len(good) else cells[rock[cells].argmax()]


def holds_kind(name, named, words):
    """Does a place of this name hold a kind that is `named` so? Words of other kinds shut it out; a name without any lets all in."""
    said = [w for w in words if re.search(rf"\b{w}", name.lower())]
    return not said or not named or any(w in said for w in named)


def field_bodies(amount, one):
    """How many bodies make up this amount, and how much a single one shrinks when it alone is too much."""
    n = max(1, round(amount / one))
    return n, min(1., (amount / one) ** (1 / 3)) if n == 1 else 1.


def field(recipe, form, n, shrink, draw):
    """All bodies of one known place: (east, south, depth of the top, solid). They lie evenly round the middle."""
    size = recipe["known"]
    for i in range(n):
        away, angle = size["apart"] * np.sqrt(i / np.pi), i * TURN
        top = size["top"][0] + (size["top"][1] - size["top"][0]) * ((i * STEP) % 1)
        yield int(away * np.cos(angle)), int(away * np.sin(angle)), int(top), body(size, draw, form, shrink)


def field_solid(recipe, form, n, shrink, seed=1318, deep=110):
    """The same as one solid of blocks (along, across, down)."""
    parts = list(field(recipe, form, n, shrink, np.random.default_rng(seed)))
    half = max(max(abs(e), abs(s)) + max(b.shape[:2]) // 2 + 1 for e, s, _, b in parts)
    solid = np.zeros((2 * half + 1, 2 * half + 1, deep), bool)
    for e, s, top, b in parts:
        x, y, b = half + e - b.shape[0] // 2, half + s - b.shape[1] // 2, b[:, :, :deep - top]
        solid[x:x + b.shape[0], y:y + b.shape[1], top:top + b.shape[2]] |= b
    return solid


def levels_of_maps(land):
    """{map: the level of each land cell}. Salt domes follow the salt map, but only on ground where domes stand."""
    levels = dict(np.load(LEVELS))
    levels["salt-domes"] = np.where(dome_ground(land), levels["halite"], CANNOT)
    return levels


class World:
    """The three-level maps, the rock under them, and what the settings make of both."""
    def __init__(self, settings):
        self.settings, self.recipes, self.land = settings, recipes(), LandCells(Layers())
        levels, coal = levels_of_maps(self.land), coal_kind(self.land)
        self.levels = {t: np.where(coal == r["kind"], levels[r["map"]], CANNOT) if "kind" in r else levels[r["map"]] for t, r in self.recipes.items()}
        rock = lambda r, b: host_share(self.land, r["hosts"], b["top"][0], b["top"][1] + max(b["tall"]))
        self.rock = {t: rock(r, r["scattered"]) for t, r in self.recipes.items()}
        self.known_rock = {t: rock(r, r["known"]) for t, r in self.recipes.items()}
        self.vanilla, self.vanilla_total, self.vanilla_rock = amounts()
        self.spot = vanilla_spots(self.vanilla)
        self.grids = {t: (self.land.on_grid(self.levels[t]).astype(np.int8), self.land.on_grid(self.rock[t]).astype(np.float32)) for t in self.recipes}
        self.fields = self.known_fields()

    def chances(self, t):
        """Spots of this kind on each level of ground, in times the chance of one vanilla ore map."""
        c = self.settings["chances"]; maps = self.spot[self.recipes[t]["resource"]][0]
        return np.array([0.] + [c["ground"][GROUND[l]] * c["kinds"][t] * maps for l in (POSSIBLE, LIKELY, KNOWN)])

    def spot_blocks(self, t):
        """Ore blocks per chunk where the ore map is full and all the rock is right."""
        a = self.settings["amounts"]
        return self.spot[self.recipes[t]["resource"]][1] * a["scattered"] * a["kinds"][t]["scattered"]

    def place_blocks(self, t, place):
        """Ore blocks at one known place, if all its rock is right. The same at every world scale."""
        a = self.settings["amounts"]
        return a["known"][SIZE[place["size"]]] * a["kinds"][t]["known"]

    def looks_this_far(self, place, recipe, words):
        """Kilometres: as wide as the place, or farther if none of the kinds that share it finds rock in it."""
        share = [t for t, q in self.recipes.items() if all(q.get(k) == recipe.get(k) for k in ("map", "kind", "resource")) and holds_kind(place["name"], q.get("named"), words)]
        inside = known_radius(place)
        return inside if any(has_rock(self.land, place, self.known_rock[t], inside) for t in share) else max(inside, OUTSIDE_KM)

    def known_fields(self):
        """For each kind its known places: the place, its cell, the share of right rock there, its ore blocks."""
        out, coalfields, others, rock_of = {}, load_coalfields(), places_of_ores(), {}
        wide = {}
        for t, r in self.recipes.items():
            places, out[t] = [p for p in coalfields if p["ore"] == r["kind"]] if "kind" in r else others[r["map"]], []
            words = [w for q in self.recipes.values() if q["map"] == r["map"] for w in q.get("named", ())]
            for n, p in enumerate(places):
                if not is_known(p) or not holds_kind(p["name"], r.get("named"), words): continue
                key = r["map"], r.get("kind"), r["resource"], n
                if key not in wide: wide[key] = self.looks_this_far(p, r, words)
                cell = field_cell(self.land, p, self.known_rock[t], self.settings["leastRock"], wide[key])
                if cell is None: continue
                rock = self.known_rock[t][cell]
                rock_of[key] = rock_of.get(key, 0) + rock; out[t].append((p, cell, rock, key))
        return {t: [(p, cell, rock, self.place_blocks(t, p) * rock / max(rock_of[key], 1e-9)) for p, cell, rock, key in got] for t, got in out.items()}


# Measures

def scattered_per_chunk(world, t):
    """Ore blocks per chunk that the scattered spots of a kind give, for each land cell."""
    return world.chances(t)[world.levels[t]] * VANILLA_MEAN * world.rock[t] * world.spot_blocks(t)


def spots(world, t, row, col, cell, draw, reach):
    """The ore map of one kind round a start, one value per 32 blocks, 0 where its rock is missing."""
    n = 2 * reach // CORNER
    at = (np.arange(n + 1) - n / 2) * CORNER / cell
    level, rock = world.grids[t]
    here = level[np.ix_(np.clip((row + at).astype(int), 0, 1799), (col + at).astype(int) % 3600)]
    fine = between(corner_value(world.chances(t)[here], draw.random(here.shape), draw.random(here.shape)), 8)
    pos = (np.arange(8 * n) + .5 - 4 * n) * 32 / cell
    return fine * (rock[np.ix_(np.clip((row + pos).astype(int), 0, 1799), (col + pos).astype(int) % 3600)] > .15)


def starts(world, count=400, seed=3):
    """Random starts on land, Antarctica left out: row and column on the grid of cells."""
    draw, land = np.random.default_rng(seed), world.land
    fit = np.flatnonzero(land.lat > -60)
    cell = land.cell[draw.choice(fit, count, p=land.area[fit] / land.area[fit].sum())]
    return cell // 3600 + draw.random(count), cell % 3600 + draw.random(count), draw


def to_scattered(world, style, reach=4096):
    """Blocks from each start to the nearest fair scattered spot, for each metal; infinite beyond reach."""
    rows, cols, draw = starts(world)
    pos = (np.arange(2 * reach // 32) + .5) * 32 - reach; away = np.hypot(pos[:, None], pos[None])
    out = {m: np.full(len(rows), np.inf) for m in RESOURCES}
    for k in range(len(rows)):
        for t, r in world.recipes.items():
            near = away[spots(world, t, rows[k], cols[k], CELL[style], draw, reach) >= FAIR]
            if near.size: out[r["resource"]][k] = min(out[r["resource"]][k], near.min())
    return out


def to_known(world, style):
    """Blocks from each start to the middle of the nearest known place that has its rock, for each metal."""
    rows, cols, _ = starts(world); out = {}
    for m in RESOURCES:
        cell = np.array([world.land.cell[c] for t, r in world.recipes.items() if r["resource"] == m for _, c, rock, _ in world.fields[t] if rock >= .15])
        at = np.concatenate([np.stack([cell // 3600 + .5, cell % 3600 + .5 + turn], 1) for turn in (-3600, 0, 3600)])
        out[m] = cKDTree(at).query(np.stack([rows, cols], 1))[0] * CELL[style]
    return out


def to_vanilla(world, count=400, reach=4096):
    """The same in a plain vanilla world: its own maps, in its own rock. Its rock provinces are some 1,000 blocks wide: one rock per start."""
    draw, n = np.random.default_rng(3), 2 * reach // CORNER
    pos = (np.arange(8 * n) + .5) * 32 - reach; away = np.hypot(pos[:, None], pos[None])
    out, shape = {m: np.full(count, np.inf) for m in RESOURCES}, (n + 1, n + 1)
    for m, codes in RESOURCES.items():
        for d in world.vanilla:
            if d["code"] not in codes or not d["mapped"] or not d["vanilla"]: continue
            share = vanilla_host_share(world.vanilla_rock, d["hosts"], d["depths"]) > .15
            for k in range(count):
                if not share[draw.integers(len(share))]: continue
                near = away[between(corner_value(1., draw.random(shape), draw.random(shape)), 8) >= FAIR]
                if near.size: out[m][k] = min(out[m][k], near.min())
    return out


def line(d, most=4000):
    far = lambda v: f">{most:,}" if np.isinf(v) else f"{v:,.0f}"
    return " / ".join(far(np.quantile(d, p, method="lower")) for p in (.5, .75, .9))


def report(world):
    area = world.land.area
    print("Scattered ore, blocks per chunk, and the known places")
    scattered, known = {m: 0 for m in RESOURCES}, {m: 0 for m in RESOURCES}
    for t, r in world.recipes.items():
        per = scattered_per_chunk(world, t); scattered[r["resource"]] = scattered[r["resource"]] + per
        ground = " ".join(f"{np.average(per[world.levels[t] == l], weights=area[world.levels[t] == l]):7.1f}" for l in GROUND)
        form = world.settings["shapes"]; one = body_blocks(r["known"], form, 8); got = world.fields[t]
        bare = np.mean([rock < .15 for _, _, rock, _ in got]); known[r["resource"]] += sum(b * rock for _, _, rock, b in got)
        shape = []
        for s in SIZE:
            n, shrink = field_bodies(world.place_blocks(t, {"size": s}), one); solid = field_solid(r, form, n, shrink)
            wide = np.ptp(np.flatnonzero(solid.any((1, 2)))) + 1
            shape.append(f"{n} bodies, {solid.sum():,} blocks, {wide} across")
        print(f"{t:24s} possible, likely, known {ground}; {len(got)} places, {bare:.0%} without rock, mean rock {np.mean([g[2] for g in got]):.0%}; one body {one:,.0f}; " + " | ".join(shape))
    print("\nShare of land, outside known ground of the metal, with more scattered ore than vanilla's mean; the mean there against vanilla")
    for m in RESOURCES:
        outside = ~np.any([world.levels[t] == KNOWN for t, r in world.recipes.items() if r["resource"] == m], 0)
        mean = world.vanilla_total[m] if any(r["vanilla"] for r in world.vanilla if r["code"] in RESOURCES[m]) else np.nan      # Earth's own ores: nothing to compare
        print(f"  {m:14s} {area[outside & (scattered[m] > mean)].sum() / area[outside].sum():.1%}   {np.average(scattered[m][outside], weights=area[outside]) / mean:.2f}; all land {np.average(scattered[m], weights=area) / mean:.2f}; " +
              ", ".join(f"known places at {s} {known[m] / (len(world.land) * (c / 32) ** 2) / mean:.1f} times vanilla's whole total" for s, c in CELL.items()))
    print("\nBlocks from a random start: half / three quarters / nine in ten of starts")
    plain = to_vanilla(world)
    for style in CELL:
        near, far = to_scattered(world, style), to_known(world, style)
        for m in RESOURCES: print(f"  {style:6s} {m:14s} scattered {line(near[m]):26s} known place {line(far[m]):26s} vanilla {line(plain[m])}")


if __name__ == "__main__":
    report(World(read_settings(sys.argv[1:])))
