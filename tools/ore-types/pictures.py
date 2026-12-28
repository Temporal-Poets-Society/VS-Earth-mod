"""Pictures of the ore rules for the author: a known place beside a scattered body and today's, and where both fall on real ground."""
import sys
from pathlib import Path
import numpy as np
import matplotlib; matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.colors import to_rgb

sys.path.insert(0, str(Path(__file__).resolve().parent))
import measure as M

OUT = Path(r"C:\VS mods\work\ore-types")
INK, SOFT, ROCK, AIR = "#191919", "#666666", "#e9e7e2", "#ffffff"
COLOUR = {"copper": "#eb6834", "tin": "#2a78d6", "iron": "#4a3aa7", "coal": "#1baf7a"}
OTHERS = {"gold": "#eb6834", "lead": "#2a78d6", "salt": "#4a3aa7", "diamond": "#1baf7a"}
ORE, REST = "#2a78d6", "#b5cff0"             # ore, and the other block its body is made of
WIDE, DEEP, SKY = 470, 110, 8                # blocks shown in a cut, and of air above it
plt.rcParams.update({"font.family": "Segoe UI", "font.size": 9, "text.color": INK, "axes.labelcolor": SOFT, "xtick.color": SOFT, "ytick.color": SOFT})


def put(cut, part, middle, top):
    """Draws one cut (across, down) with its middle here."""
    across, down = np.nonzero(part); across += middle - part.shape[0] // 2; down += top
    shown = (across >= 0) & (across < WIDE) & (down < DEEP)
    cut[down[shown], across[shown]] = True


def today(cut, radius, thick, depth, middle):
    """One of vanilla's discs, cut through the middle: full thickness inside, thinner towards the edge."""
    for x in range(-radius, radius + 1):
        here = int(np.ceil(thick * np.clip((1 - (x / radius) ** 2) * 2 - .2, 0, 1)))
        cut[depth:depth + here, middle + x] = True


def panel(settings, name, across, disc, size=2):
    """Today's disc, one scattered body and a known place of middle size, side by side and at one scale: the ore, and the whole body."""
    r, cuts = M.recipes()[name], []
    amount = settings["amounts"]["known"][M.SIZE[size]] * settings["amounts"]["kinds"][name]["known"]
    through = lambda s: s[s.shape[0] // 2] if across else s[:, s.shape[1] // 2]
    form = settings["shapes"]; one = M.body_blocks(r["known"], form, 8); counts = None
    for part in ("ore", "whole") if "rest" in r else ("ore",):
        draw, cut = r, np.zeros((DEEP, WIDE), bool)
        if part == "whole":                                  # as many bodies of the same form, with every block of them shown
            draw = {**r, **{k: {**r[k], "filled": 1} for k in ("scattered", "known")}}
        small = M.body(draw["scattered"], np.random.default_rng(4), form); solid = M.field_solid(draw, form, *M.field_bodies(amount, one))
        today(cut, *disc, 30); put(cut, through(small), 85, min(25, r["scattered"]["top"][1])); put(cut, through(solid), 295, 0)
        cuts.append(cut); counts = counts or (int(small.sum()), int(solid.sum()))
    return cuts, *counts


COPPER, TIN, IRON, COAL, SPECK = (7, 2, 58), (5, 1, 50), (24, 1, 55), (14, 1, 45), (1, 1, 45)      # today's discs: radius, thickness, depth
FIRST = [("Porphyry copper", "porphyry-copper", False, COPPER), ("Sea-floor copper", "sea-floor-copper", False, COPPER),
         ("Bedded copper", "bedded-copper", False, COPPER), ("Tin veins, seen from their end", "tin-veins", True, TIN),
         ("Iron formation", "iron-formation", False, IRON), ("Magnetite, seen from its end", "magnetite-bodies", True, IRON),
         ("Ironstone beds", "ironstone-beds", False, IRON), ("Black coal seams", "bituminous-seams", False, COAL)]
OTHER = [("Lead in beds (zinc is alike)", "lead-in-beds", False, (4, 1, 45)), ("Gold veins, seen from their end: gold in quartz", "gold-veins", True, (2, 2, 50)),
         ("Chromite layers", "chromite-layers", False, (6, 1, 60)), ("Nickel, seen from its end", "nickel-lenses", True, (9, 2, 60)),
         ("Titanium", "titanium-lenses", False, (6, 1, 50)), ("Mercury", "mercury-clouds", False, (8, 1, 70)),
         ("Weathered lead", "weathered-lead", False, (6, 2, 17)), ("Sulfur beds", "sulfur-beds", False, (8, 1, 45)),
         ("Salt beds", "salt-beds", False, (10, 70, 38)), ("Salt domes", "salt-domes", False, (10, 70, 38)),
         ("Diamond pipes: diamonds in kimberlite", "diamond-pipes", False, SPECK), ("Tourmaline, seen from its end", "tourmaline-pegmatites", True, SPECK),
         ("Garnets in schist", "garnets-in-schist", False, SPECK), ("White marble", "white-marble", False, (24, 2, 60))]


def cuts(settings, panels, file, colours, note):
    rows = (len(panels) + 1) // 2
    fig, axes = plt.subplots(rows, 2, figsize=(15, 3.1 * rows), sharex=True, sharey=True)
    for ax, (title, name, across, disc) in zip(axes.flat, panels):
        layers, small, large = panel(settings, name, across, disc); colour = colours.get(M.recipes()[name]["resource"], ORE)
        picture = np.full((DEEP + SKY, WIDE, 3), to_rgb(ROCK)); picture[:SKY] = to_rgb(AIR)
        if len(layers) > 1: picture[SKY:][layers[1]] = to_rgb(REST)
        picture[SKY:][layers[0]] = to_rgb(colour)
        ax.imshow(picture, extent=(0, WIDE, DEEP, -SKY), interpolation="nearest", aspect="equal")
        ax.axhline(0, color=SOFT, lw=1)
        ax.set_title(title, loc="left", fontsize=11, fontweight="semibold", pad=30)
        for x, says in ((30, "today"), (85, f"scattered\n{small:,} blocks"), (295, f"known place of middle size\n{large:,} blocks")):
            ax.text(x, -SKY - 1, says, ha="center", va="bottom", color=SOFT, fontsize=8)
        for s in ax.spines.values(): s.set_visible(False)
        ax.tick_params(length=0)
    for ax in axes[:, 0]: ax.set_ylabel("blocks below ground")
    fig.suptitle("A known place against a scattered body and today's ore, at one scale", x=.01, ha="left", fontsize=14, fontweight="semibold")
    fig.text(.01, .006, "Cut from above to below through the middle, if all the rock is right. One square is one block. " + note, color=SOFT)
    fig.tight_layout(rect=(0, .02, 1, .985)); fig.savefig(OUT / file, dpi=125); plt.close(fig)


PLACES = {"Britain": (-6.5, 50.0, 8.5), "Northern Sweden, Kiruna": (16.5, 62.5, 8.5), "Baltic, Latvia in the middle": (20.5, 53.0, 8.5), "Chile and Bolivia": (-72.5, -26.0, 8.5), "Lake Superior": (-94.0, 43.5, 8.5)}
OTHER_PLACES = {"Germany and Poland": (9.5, 47.5, 8.5), "South Africa": (23.0, -31.0, 8.5), "California and Nevada": (-122.5, 35.0, 8.5), "Western Australia": (115.0, -33.5, 8.5), "Eastern Siberia": (110.0, 57.0, 8.5)}


def region(world, metal, west, south, size, step=.02):
    """The level of the ground, the fair scattered spots and the known places of one metal over one region, at 1:100."""
    n = int(size / step); lat, lon = south + size - (np.arange(n) + .5) * step, west + (np.arange(n) + .5) * step
    row, col = (90 - lat) * 10, (lon + 180) * 10; level, spot, places = np.zeros((n, n), int), np.zeros((n, n), bool), []
    cell, middle = M.CELL["1:100"], (row.mean(), col.mean())
    reach = int(np.ceil(size * 10 * cell / 2 / M.CORNER) + 1) * M.CORNER
    for k, (t, r) in enumerate(world.recipes.items()):
        if r["resource"] != metal: continue
        level = np.maximum(level, world.grids[t][0][np.ix_(row.astype(int), col.astype(int))])
        v = M.spots(world, t, *middle, cell, np.random.default_rng(1318 + k), reach)
        at = lambda p, m: ((p - m) * cell / 32 + len(v) / 2).astype(int)
        spot |= v[np.ix_(at(row, middle[0]), at(col, middle[1]))] >= M.FAIR
        for p, c, rock, _ in world.fields[t]:
            x, y = (world.land.lon[c] - west) / step, (south + size - world.land.lat[c]) / step
            if rock >= .15 and 0 <= x < n and 0 <= y < n: places.append((x, y, p["size"]))
    land = world.grids_land[np.ix_(row.astype(int), col.astype(int))]
    return level, spot & land, land, np.array(places).reshape(-1, 3)


def maps(world, places, colours, file):
    shade = {0: "#ffffff", 1: "#ecebe7", 2: "#d3d1ca", 3: "#d3d1ca"}
    fig, axes = plt.subplots(len(places), 4, figsize=(13.5, 17))
    for i, (place, box) in enumerate(places.items()):
        for j, metal in enumerate(colours):
            ax = axes[i, j]; level, spot, land, known = region(world, metal, *box)
            picture = np.full((*level.shape, 3), to_rgb("#dbe7f3"))
            for l, c in shade.items(): picture[land & (level == l)] = to_rgb(c)
            picture[spot] = .55 * np.array(to_rgb(colours[metal])) + .45
            ax.imshow(picture, interpolation="nearest"); ax.set_xticks([]); ax.set_yticks([])
            if len(known): ax.scatter(known[:, 0], known[:, 1], s=np.array([14, 45, 130])[known[:, 2].astype(int) - 1], color=colours[metal], edgecolor="white", lw=.8)
            ax.set_xlim(0, level.shape[1]); ax.set_ylim(level.shape[0], 0)
            for s in ax.spines.values(): s.set_color("#d0cec8")
            if i == 0: ax.set_title(metal, fontsize=12, fontweight="semibold")
            if j == 0: ax.set_ylabel(place, color=INK, fontsize=11)
    fig.suptitle("Known places and scattered spots, at 1:100", x=.01, ha="left", fontsize=14, fontweight="semibold")
    fig.text(.01, .006, "Dots: known places, small, middle and world class (dots are not to scale). Pale colour: scattered spots, one seed. Darker grey: likely or known ground. Light grey: possible rock. White: cannot.\nBlue-grey: sea. Each square is about 9,500 blocks wide.", color=SOFT)
    fig.tight_layout(rect=(0, .025, 1, .985)); fig.savefig(OUT / file, dpi=105); plt.close(fig)


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True); settings = M.read_settings(sys.argv[1:])
    cuts(settings, FIRST, "shapes.png", COLOUR, "Colour: copper orange, tin blue, iron violet, coal green.")
    cuts(settings, OTHER, "shapes-others.png", {}, "Dark blue: ore. Pale blue: the other block the body is made of, quartz or kimberlite.")
    w = M.World(settings); w.grids_land = w.land.on_grid(np.ones(len(w.land))) > 0
    maps(w, PLACES, COLOUR, "spots.png"); maps(w, OTHER_PLACES, OTHERS, "spots-others.png")
