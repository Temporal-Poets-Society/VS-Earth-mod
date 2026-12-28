"""Earth's rock set without the maps that Earth must not use, as two of the atlas's class maps. Run after tools/ground/bake_rock_30s.py, as README.md says.

The atlas draws rock-litho-30s and rock-regional from the public rock set, which has the maps of South Africa and Colombia (maps_left_out.py) in it. These are
the same two layers drawn by the same code from OPEN_ROCK, where GLiM alone tells of that ground. Writes <layer>.v.png to OPEN_LAYERS.
"""
import json, sys

import numpy as np
from PIL import Image

from layers import ATLAS, OPEN_LAYERS, OPEN_ROCK, REDRAWN, TOOLS

sys.path[:0] = [str(TOOLS / "ground"), str(ATLAS.parent / "server/providers")]
from maps_left_out import refuse

STEP, WIDTH, HEIGHT = .05, 7200, 3600           # as the atlas draws the two


def sources_in(rock_set):
    """The Macrostrat numbers that a rock set names."""
    return {int(name.split("-")[1]) for tile in rock_set.tiles for name in tile.fields["source"]["legend"]}


def main():
    import _rg_geology4 as geology
    geology.ROCKSET = str(OPEN_ROCK)            # before the first look at it: every provider below reads this set
    import rock_ground
    refuse(sources_in(geology.state()["set"]), OPEN_ROCK.name)
    OPEN_LAYERS.mkdir(parents=True, exist_ok=True)
    for name, provider in zip(REDRAWN, (rock_ground.Litho30(), rock_ground.Regional4())):
        assert provider.lid == name and provider.labels == [c["label"] for c in json.loads((ATLAS / f"{name}.json").read_text(encoding="utf8"))["classes"]]
        numbers = np.asarray(provider.window(-180, 90, STEP, WIDTH, HEIGHT), np.uint8)
        Image.fromarray(numbers, "L").save(OPEN_LAYERS / f"{name}.v.png", optimize=True)
        changed = numbers != np.asarray(Image.open(ATLAS / f"{name}.v.png"))
        print(f"{name}: {changed.mean():.3%} of the map differs from the atlas's")


if __name__ == "__main__":
    main()
