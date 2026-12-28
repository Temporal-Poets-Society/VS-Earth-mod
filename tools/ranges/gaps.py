"""Forest that no tree map reaches: gaps.py <grid> <sources> <trees bake> [--write | --maps <Earth's bake>].

The author, 21 December 2026: "check each region that there are no blank spots between maps (except real areas missing trees)
... maps in general should overlap where change from one zone to other is happening. Desert is ok not tree map but in actual
forest regions."

A tree map reaches a place by its part of the world times its climate, as the game reads it (SpeciesRange.Suits), which is at the height
of the place: so every sixth of a cell's ground is looked at by itself (World.climate), a coast and the slope above it. Forest is the
land of the forest and savanna biomes (Dinerstein et al. 2017: 1-7, 12 Mediterranean woods, 14 mangroves) and the wooded regions
filed under other biomes (WOODED), where the warmest month is 10 C or more (the tree line); deserts, grasslands and tundra may stay bare. A gap is forest whose
best tree reaches it less than GAP. Each one-degree square with gaps goes to the tree whose lands hold it (part PART or more)
and whose climate gives way least to take most of it in (the next run takes the rest); the climate of that tree gives way there and in the eight squares around it,
so that it overlaps its neighbours where one zone gives way to another (Bake.run reads it as `reach`). A gap no tree's lands
hold, or one that needs more than MOST soft steps, is a place left bare: it is listed, not filled. An island whose own trees are
not ours gets a tree that stands in for them in tree-islands.json (the author, 21 December 2026: "fill areas with missing trees
with best substitutes").

--write keeps what it finds in tree-gaps.json (each tree's squares only grow); rebake the trees it names, then run it again.
--maps looks at the maps the trees use in the end (tree-maps.json, share.py), Earth's own among them, and writes only a sample of the
forest for the test (tests/RangesTests/forest.txt): one place in each two-degree square of each natural region."""
import argparse, json, os, sys
import numpy as np
from scipy import ndimage
sys.dont_write_bytecode = True
from bake import own_trees, slug, CONFIG
from model import World, HEIGHTS, SOFT, LAT, LON

GAP, PART, MOST, WARM = .1, .3, 4., 10
STEPS = np.arange(0, MOST + .01, .25)
FOREST = [1, 2, 3, 4, 5, 6, 7, 12, 14]
# natural regions with woods of their own that RESOLVE files under grassland (8), flooded grassland (9), mountain grassland (10), tundra (11)
# or desert and scrub (13): without them all of Florida and the pine coast of the Carolinas could lose their trees unnoticed
WOODED = ['Southeast US conifer savannas', 'Mid-Atlantic US coastal savannas', 'Cross-Timbers savanna-woodland', 'Edwards Plateau savanna', 'Texas blackland prairies',
          'Central US forest-grasslands transition', 'Canadian Aspen forests and parklands', 'Willamette Valley oak savanna', 'Kazakh forest steppe',
          'South Siberian forest steppe', 'Daurian forest steppe', 'Selenge-Orkhon forest steppe', 'Gissaro-Alai open woodlands', 'Southeast Australia temperate savanna',
          'Espinal', 'Everglades flooded grasslands', 'Pantanal', 'Southern Cone Mesopotamian savanna', 'Suiphun-Khanka meadows and forest meadows',
          'Ethiopian montane grasslands and woodlands', 'Angolan montane forest-grassland', 'Jos Plateau forest-grassland', 'Southern Rift Montane forest-grassland',
          'Nyanga-Chimanimani Montane forest-grassland', 'Mulanje Montane forest-grassland', 'Kopet Dag woodlands and forest steppe', 'Kuh Rud and Eastern Iran montane woodlands',
          'Mediterranean High Atlas juniper steppe', 'Scandinavian Montane Birch forest and grasslands', 'Kalahari xeric savanna', 'Namibian savanna woodlands',
          'Madagascar succulent woodlands', 'Madagascar spiny thickets', 'Baluchistan xeric woodlands', 'Central Afghan Mountains xeric woodlands', 'Paropamisus xeric woodlands']
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'tree-gaps.json')
SAMPLE = os.path.join(HERE, '..', '..', 'tests', 'RangesTests', 'forest.txt')
BARE = ('ASC',)      # Ascension had no trees before people planted them (the author, 21 December 2026: "Keep it bare")


def forest(w, sources):
    """The land of the forest and savanna biomes and of the wooded regions with ground warm enough for trees at any height."""
    regions = {int(k): v for k, v in json.load(open(sources + '/regions.json')).items()}
    if missing := set(WOODED) - {v[0] for v in regions.values()}: raise SystemExit('no such natural region: ' + ', '.join(sorted(missing)))
    wooded = np.array([v[0] in WOODED or v[1] in FOREST for v in (regions.get(i, ('', 0)) for i in range(max(regions) + 1))])[w.nature]
    return wooded & (w.climate[1] >= WARM).any(0)


def misfit(w, fit, cells):
    """World.misfit at some cells: soft steps outside the limits, at each height."""
    miss = np.zeros((HEIGHTS, len(cells)), np.float32)
    for v, (lo, hi), s in zip(w.climate, fit.astype(np.float32), SOFT):
        np.maximum(miss, np.maximum((lo - v[:, cells]) / s, (v[:, cells] - hi) / s), out=miss)
    return miss


def main():
    p = argparse.ArgumentParser()
    p.add_argument('grid'); p.add_argument('sources'); p.add_argument('bake'); p.add_argument('--write', action='store_true'); p.add_argument('--maps')
    a = p.parse_args()
    w = World(a.grid, a.sources)
    wood = np.flatnonzero(forest(w, a.sources))
    where = np.stack([90 - LAT[w.row[wood]] + .5, LON[w.col[wood]] + 180 + .5])
    keys, part, fits, best = [], [], [], np.zeros((HEIGHTS, len(wood)), np.float32)
    ours = [j['key'] for j in own_trees()]
    for key in ours if not a.maps else sorted(set(json.load(open(os.path.join(CONFIG, 'tree-maps.json'), encoding='utf-8'))['maps'].values())):
        with np.load(f'{a.bake if key in ours else a.maps}/{slug(key)}.npz') as z: held, fit, step = z['part'][wood], z['fit'], z['step']
        keys.append(key); part.append(held); fits.append(fit)
        at = np.flatnonzero(held)
        gives = ndimage.map_coordinates(np.pad(step, ((1, 1), (1, 1)), 'wrap'), where[:, at], order=1, mode='nearest')    # (as Bake.run)
        best[:, at] = np.maximum(best[:, at], held[at] / 255. * np.clip(1 - np.maximum(misfit(w, fit, wood[at]) - gives, 0), 0, 1))
    part, area = np.array(part), w.area[wood] / HEIGHTS
    warm = np.broadcast_to(w.climate[1][:, wood], best.shape) >= WARM
    bad = warm & (best < GAP)
    gap = np.flatnonzero(bad.any(0))
    print(f'{len(keys)} maps; forest {(area * warm).sum() / 1e6:.1f} M km2, reached by none {(area * bad).sum() / 1e3:.2f} k km2', flush=True)
    square = w.row[wood[gap]] // 10 * 360 + w.col[wood[gap]] // 10       # (Bake.coarse's one-degree squares)
    reach, bare = {}, []
    for sq in np.unique(square):
        g = gap[square == sq]
        held = part[:, g].mean(1) / 255
        best_tree = None
        for t in np.flatnonzero(held >= PART):
            miss = misfit(w, fits[t], wood[g])[bad[:, g]]
            ok = [np.percentile(np.clip(1 - np.maximum(miss - s, 0), 0, 1), 25) >= .5 for s in STEPS]
            if any(ok):
                s = float(STEPS[ok.index(True)])
                if best_tree is None or (s, -held[t]) < (best_tree[1], -best_tree[2]): best_tree = (t, s, held[t])
        r, c = divmod(int(sq), 360)
        km2 = float((area[g] * bad[:, g]).sum())
        if best_tree is None: bare.append((r, c, km2)); continue
        t, s, _ = best_tree
        for dr in (-1, 0, 1):
            for dc in (-1, 0, 1):
                at = (min(max(r + dr, 0), 179), (c + dc) % 360)
                reach.setdefault(keys[t], {})[at] = max(reach.get(keys[t], {}).get(at, 0), s)
    for k, v in sorted(reach.items()): print(' ', k, len(v), 'squares, up to', max(v.values()), 'steps', flush=True)
    print(f'left bare: {len(bare)} squares, {sum(b[2] for b in bare) / 1e3:.2f} k km2:',
          ', '.join(f'{90 - r - .5:.1f} {c - 180 + .5:.1f}' for r, c, _ in sorted(bare, key=lambda b: -b[2])[:20]), flush=True)
    if a.maps:
        one = np.random.default_rng(20261223).permutation(wood[~w.listed(BARE)[wood]])
        one = one[np.unique((w.row[one] // 20 * 180 + w.col[one] // 20) * 1000 + w.nature[one], return_index=True)[1]]
        with open(SAMPLE, 'w', encoding='ascii', newline='\n') as f:
            f.write('# The forest, savanna and woodland of the world (natural regions: RESOLVE Ecoregions 2017, CC BY 4.0), one place for each region in each\n'
                    '# two-degree square: latitude,longitude. Written by tools/ranges/gaps.py --maps; OwnTreeChecks asks for a tree at each.\n')
            f.writelines(f'{LAT[w.row[i]]:.2f},{LON[w.col[i]]:.2f}\n' for i in sorted(one))
        print(len(one), 'places for the test', flush=True)
    if a.write:
        known = json.load(open(OUT)) if os.path.exists(OUT) else {}
        for k, v in reach.items():
            had = {(r, c): s for r, c, s in known.get(k, [])}
            for at, s in v.items(): had[at] = max(had.get(at, 0), s)
            known[k] = sorted([r, c, s] for (r, c), s in had.items())
        with open(OUT, 'w', newline='\n') as f: f.write('{\n' + ',\n'.join(f' {json.dumps(k)}: {json.dumps(v)}' for k, v in sorted(known.items())) + '\n}\n')
        print('wrote', OUT, '; rebake:', '|'.join(k.split('/')[-1] + '$' for k in sorted(reach)), flush=True)


if __name__ == '__main__':
    main()
