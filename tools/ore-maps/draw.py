"""Draws the finished maps: world sheets of every ore, the same cut into regions with --regions, and coal. Pictures go to work/ore-maps."""
import argparse

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
from matplotlib.patches import Patch

from build import FINAL
from known_places import is_known, load_coalfields
from land_cells import LandCells
from layers import OUT, Layers

COLOURS = np.array([[250, 249, 246], [238, 230, 205], [221, 161, 94], [122, 31, 18]]) / 255          # by level, 0 to 3
SEA, DOT = np.array([223, 231, 236]) / 255, "#1d1d1d"
LEGEND = [(3, "3  known places"), (2, "2  likely ground"), (1, "1  possible rock"), (0, "cannot hold it")]
BORDER = .75                       # borders darken the map to this
WORLD = -170, 180, -56, 78         # west, east, south, north
SHEETS = {"1_copper_lead_zinc_silver": {"porphyry": "Copper in volcanic mountain belts", "volcanic": "Copper from old sea-floor springs", "sediment": "Copper in sandstone and shale",
                                        "vein": "Copper veins", "nativecopper": "Native copper", "galena": "Lead (galena)", "sphalerite": "Zinc (sphalerite)", "silver": "Silver"},
          "2_gold_tin_iron": {"gold": "Gold in rock", "placergold": "Gold in river gravel", "cassiterite": "Tin (cassiterite)", "wolframite": "Tungsten (wolframite)",
                              "magnetite": "Iron: magnetite", "hematite": "Iron: hematite", "limonite": "Iron: limonite", "bismuthinite": "Bismuth (bismuthinite)"},
          "3_other_metals": {"chromite": "Chromium (chromite)", "pentlandite": "Nickel in dark rock (pentlandite)", "nickellaterite": "Nickel in tropical soil", "platinum": "Platinum",
                             "rhodochrosite": "Manganese (rhodochrosite)", "ilmenite": "Titanium (ilmenite)", "cinnabar": "Mercury (cinnabar)", "bauxite": "Aluminium (bauxite)"},
          "4_salts_and_minerals": {"halite": "Salt", "gypsum": "Gypsum", "sylvite": "Potash (sylvite)", "phosphorite": "Phosphate", "sulfur": "Sulfur", "borax": "Borax",
                                   "saltpeter": "Saltpeter", "alum": "Alum", "fluorite": "Fluorite", "graphite": "Graphite"},
          "5_gems": {ore: ore.capitalize() for ore in "diamond emerald beryl topaz tourmaline garnet ruby sapphire spinel peridot lapis quartz".split()},
          "6_stones_and_weathered_ores": {ore: ore.capitalize() for ore in ("marble kaolin flint obsidian kyanite travertine malachite cerussite smithsonite tetrahedrite wulfenite "
                                                                            "vanadinite pyrite placertin").split()}}
REGIONS = {"europe": (-12, 45, 34, 72), "north-america": (-170, -50, 14, 75), "south-america": (-85, -32, -56, 14), "africa": (-19, 52, -36, 38),
           "middle-east-central-asia": (25, 90, 12, 56), "east-asia": (88, 150, 16, 56), "southeast-asia-oceania": (90, 180, -48, 22), "north-asia": (40, 180, 48, 78)}
COAL_SHEETS = {"coal_levels_world": {"Coal of the world": WORLD},
               "coal_levels_asia": {"China, Mongolia, Korea, Japan": (73, 146, 18, 54), "Northern Asia": (36, 170, 44, 76), "South Asia": (44, 98, 5, 39), "South-east Asia": (92, 142, -11, 24)},
               "coal_levels_west": {"Europe and Turkey": (-11, 45, 35, 60), "North America": (-130, -60, 22, 60), "Southern Africa": (10, 42, -35, -2), "Australia and New Zealand": (112, 179, -48, -9)}}


class Painter:
    def __init__(self):
        self.maps, self.land = np.load(FINAL), LandCells(Layers())
        country = self.land.on_grid(self.land.country.astype(np.int64), -1)
        self.border = (country >= 0) & ((country != np.roll(country, 1, 0)) | (country != np.roll(country, 1, 1)))

    def picture(self, ore, borders):
        picture = np.where(self.land.on_grid(np.ones(len(self.land), bool), False)[..., None], COLOURS[self.land.on_grid(self.maps[ore])], SEA)
        picture[self.border & borders] *= BORDER
        return picture

    def sheet(self, file, panels, columns, width, dots=None):
        """panels: (ore, title, (west, east, south, north)) of each map on the sheet."""
        rows, (west, east, south, north) = -(-len(panels) // columns), panels[0][2]
        stretch = 1 / np.cos(np.radians((south + north) / 2)) if east - west < 200 else 1.15
        high = rows * width * (north - south) / (east - west) * stretch
        figure, axes = plt.subplots(rows, columns, figsize=(columns * width, high + .5 * rows + .8), dpi=80, squeeze=False)
        for axis in axes.ravel():
            axis.axis("off")
        for axis, (ore, title, (west, east, south, north)) in zip(axes.ravel(), panels):
            axis.imshow(self.picture(ore, borders=east - west < 200), extent=[-180, 180, -90, 90], interpolation="antialiased")
            for place in dots or []:
                axis.plot(place["lon"], place["lat"], "o", ms=2 + place["size"], mfc=DOT, mec="white", mew=.4)
            axis.set(xlim=(west, east), ylim=(south, north))
            axis.set_aspect(1 / np.cos(np.radians((south + north) / 2)) if east - west < 200 else 1.15)
            axis.set_title(title, loc="left", fontsize=15)
        key = [Patch(facecolor=COLOURS[level], edgecolor="#999", label=text) for level, text in LEGEND]
        key += [plt.Line2D([], [], marker="o", ls="", color=DOT, label="coalfield that two models named")] if dots else []
        figure.legend(handles=key, loc="upper center", ncol=len(key), fontsize=15, frameon=False)
        figure.tight_layout(rect=(0, 0, 1, 1 - .6 / figure.get_figheight()))
        file.parent.mkdir(parents=True, exist_ok=True)
        figure.savefig(file)
        plt.close(figure)
        print(file)


def main():
    ask = argparse.ArgumentParser(description=__doc__)
    ask.add_argument("--regions", action="store_true", help="also every sheet cut into regions, for readers who look for faults")
    regions = ask.parse_args().regions
    painter = Painter()
    for name, ores in SHEETS.items():
        painter.sheet(OUT / f"ores_{name}.png", [(ore, title, WORLD) for ore, title in ores.items()], 2, 10)
    coalfields = [p for p in load_coalfields() if is_known(p)]
    for name, boxes in COAL_SHEETS.items():
        painter.sheet(OUT / f"{name}.png", [("coal", title, box) for title, box in boxes.items()], min(2, len(boxes)), 20 // min(2, len(boxes)), coalfields if len(boxes) > 1 else None)
    for region, box in REGIONS.items() if regions else ():
        for name, ores in SHEETS.items():
            painter.sheet(OUT / "regions" / f"{region}.{name}.png", [(ore, title, box) for ore, title in ores.items()], 4, 6)


if __name__ == "__main__":
    main()
