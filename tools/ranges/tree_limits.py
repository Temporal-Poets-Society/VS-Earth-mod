"""The yearly limits of each wild tree, measured over its own range: tree_limits.py <grid> <sources> <baked>, between bake.py and
pack.py. They set a tree's share in the wood and its size, and stop it outside them (RegionalTreeCatalog), so limits measured over whole
countries would shut the Costa Rican oak out of the summits it lives on. Writes tools/tree-range-climate.json, which
bake_tree_regions.py reads too, and the same numbers into assets/earth/config/regionaltrees.json. Limits set by hand stay."""
import json, math, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from bake import measured, slug, tree_key
from model import World, HEIGHTS

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..')
OUTER = .005                             # of the range's land at each end: the range has its own climate limits already
MARGIN, RAIN_MARGIN = 1., 8              # as in tree-taxa.json's "envelope"
LEAST, LEAST_RAIN = 6., 40


def ends(values, weight):
    o = np.argsort(values)
    c = np.cumsum(weight[o])
    return values[o[np.searchsorted(c, OUTER * c[-1])]], values[o[min(np.searchsorted(c, (1 - OUTER) * c[-1]), len(o) - 1)]]


def limits(w, baked, key):
    path = os.path.join(baked, slug(key) + '.npz')
    if not os.path.exists(path): return None
    z = np.load(path)
    step = np.repeat(np.repeat(z['step'], 10, 0), 10, 1)
    k = np.flatnonzero(z['part'] > 25)
    if not len(k): return None
    # per height of the ground, as bake.py weighs it: the valleys of a mountain tree's cell are not its climate
    fit = np.clip(1 - np.maximum(misfit(w, z['fit'], k) - w.flat(step)[k], 0), 0, 1) * (w.area[k] * z['part'][k] / 255.)
    here = fit > 0
    if not here.any(): return None
    (t0, t1), (r0, r1) = ends(w.mean[:, k][here], fit[here]), ends(np.broadcast_to(w.rain[:, k], (HEIGHTS, len(k)))[here], fit[here])
    t0, t1, r0, r1 = t0 - MARGIN, t1 + MARGIN, r0 - RAIN_MARGIN, r1 + RAIN_MARGIN
    if t1 - t0 < LEAST: t0, t1 = (t0 + t1 - LEAST) / 2, (t0 + t1 + LEAST) / 2
    if r1 - r0 < LEAST_RAIN: r0, r1 = (r0 + r1 - LEAST_RAIN) / 2, (r0 + r1 + LEAST_RAIN) / 2
    return dict(minTemperature=math.floor(t0 * 2) / 2, maxTemperature=math.ceil(t1 * 2) / 2, minRain=max(0, math.floor(r0)), maxRain=255 if r1 >= 250 else math.ceil(r1))


def misfit(w, fit, k):
    from model import SOFT
    out = np.zeros((HEIGHTS, len(k)), np.float32)
    for v, (lo, hi), s in zip(w.climate, fit.astype(np.float32), SOFT):
        np.maximum(out, np.maximum((lo - v[:, k]) / s, (v[:, k] - hi) / s), out=out)
    return out


def main(grid, sources, baked):
    w, config = World(grid, sources), os.path.join(ROOT, 'assets', 'earth', 'config', 'regionaltrees.json')
    trees, found = json.load(open(config, encoding='utf-8')), {}
    for e in trees['entries']:
        if not measured(e): continue
        new = limits(w, baked, tree_key(e))
        if new is None: continue
        new = {k: v for k, v in new.items() if k.replace('erature', '') in measured(e)}
        found[tree_key(e)[5:]] = new
        e.update(new)
        e['climate'] = e['climate'].replace('native-range', 'own range')
    for path, what in ((os.path.join(ROOT, 'tools', 'tree-range-climate.json'), dict(sorted(found.items()))), (config, trees)):
        with open(path, 'w', encoding='utf-8', newline='\n') as f:
            f.write(json.dumps(what, indent=1) + '\n' if what is not trees else json.dumps(what, separators=(',', ':'), ensure_ascii=False) + '\n')
    print(len(found), 'trees measured over their own range')


if __name__ == '__main__': main(*sys.argv[1:4])
