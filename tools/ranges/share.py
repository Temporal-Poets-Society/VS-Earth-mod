"""Which map each tree of our own tree mod uses: share.py <grid> <sources> <trees bake> <Earth's bake> writes
assets/earth/config/tree-maps.json. Run after bake.py --trees and gaps.py, before pack.py. With --bushes the same for the tree mod's bushes, into bush-maps.json: after bake.py --bushes, before add.py.

As few maps as do the work (the author, 21 December 2026: "where several species can use one map"). How alike two maps are is
the land both hold over the land either holds, part times climate in half-degree squares (Ruzicka; 1: the same map). From ALIKE on (the
author: "i think like 0.9") a tree takes the map Earth already has of one of its own species; a map of another kind it does not take,
for that is made again when the kind is corrected and the tree would move with it. The others are gathered so that every two of a
group are alike (complete linkage), and the group uses the map most like the rest. A tree that fills a forest gap (tree-gaps.json)
or stands in on an island (tree-islands.json) keeps its own map: a shared one would lose that place.

The list is keyed by species, never by a mod: `maps` has the trees placed in game, `standIns` the species each of them is drawn for as well
(own-trees.json), whose lands and climate its map holds too."""
import glob, json, os, sys
import numpy as np
from scipy.cluster.hierarchy import linkage, fcluster
from scipy.spatial.distance import squareform
sys.dont_write_bytecode = True
import bake
from bake import own_trees, slug, species, CONFIG
from model import World, ROWS, COLS

ALIKE = .9
SQUARE = 5                                      # cells: half a degree, as pack.py keeps the parts
OUT = os.path.join(CONFIG, 'tree-maps.json')
NOTE = ("Which map of ranges.bin each tree of our own tree mod uses, by species (SU-0019, decision 0124; tools/ranges/share.py). maps: the trees placed in game; "
        "standIns: the species a placed tree is drawn for as well, whose lands and climate its map holds too. Nothing in Earth reads it: the tree mod's own rules ask for the maps by name.")


BUSHES = os.path.join(CONFIG, 'bush-maps.json')
BUSH_NOTE = ("Which map of ranges.bin each bush of our own tree mod uses, by species (TR-0030, decision 0124; tools/ranges/share.py --bushes). maps: the bushes placed in game; standIns: the species a bush is drawn for as well, "
             "whose lands and climate its map holds too. The tree mod reads that the file is there, and asks for the maps in the rules it adds to regionaltrees.json.")


def alike(a, b):
    """The land both hold over the land either holds."""
    return float(np.minimum(a, b).sum() / max(np.maximum(a, b).sum(), 1e-9))


def groups(names, S):
    """The trees gathered so that every two of a group are alike, each group with the one most like the rest first."""
    if len(names) < 2: return [names]
    number = fcluster(linkage(squareform(1 - S, checks=False), 'complete'), 1 - ALIKE, 'distance')
    return [[names[i] for i in sorted(np.flatnonzero(number == n), key=lambda i: (-S[i, number == n].sum(), i))] for n in np.unique(number)]


def main():
    bushes = '--bushes' in sys.argv
    if bushes: bake.OURS = 'bush'
    grid, sources, trees, earth = [a for a in sys.argv[1:] if a != '--bushes'][:4]
    w = World(grid, sources)
    square = (w.row // SQUARE) * (COLS // SQUARE) + w.col // SQUARE
    def held(folder, key):
        z = np.load(f'{folder}/{slug(key)}.npz')
        return np.bincount(square, w.area * (z['part'] / 255.) * (z['climate'] / 255.), (ROWS // SQUARE) * (COLS // SQUARE)).astype(np.float32)
    ours = list(own_trees())
    land = {j['key']: held(trees, j['key']) for j in ours}
    theirs = [(j['key'], set(j['scientific'])) for j in species() if 'animal' not in j and os.path.exists(f"{earth}/{slug(j['key'])}.npz")]
    uses, rest = {}, []
    for j in ours:
        names = set(j['scientific'])
        # (an entry of more species than the tree is another tree's map)
        near = [] if j['reach'] or j['islands'] else [(alike(land[j['key']], held(earth, k)), k) for k, of in theirs if names & of and len(of) <= len(names)]
        if near and max(near)[0] >= ALIKE: uses[j['key']] = max(near)[1]
        elif j['reach'] or j['islands']: uses[j['key']] = j['key']
        else: rest.append(j['key'])
    S = np.eye(len(rest))
    for a in range(len(rest)):
        on = land[rest[a]] > 0
        for b in range(a):
            if land[rest[b]][on].any(): S[a, b] = S[b, a] = alike(land[rest[a]], land[rest[b]])
    shared = groups(rest, S)
    for g in shared: uses.update({k: g[0] for k in g})
    maps = {j['name']: uses[j['key']] for j in ours}
    stand_ins = {n: j['name'] for j in ours for n in j['scientific'] if n != j['name']}
    line = lambda d: ',\n'.join(f'  {json.dumps(k, ensure_ascii=False)}: {json.dumps(v)}' for k, v in sorted(d.items()))
    open(BUSHES if bushes else OUT, 'w', encoding='utf-8', newline='\n').write(f'{{\n "note": {json.dumps(BUSH_NOTE if bushes else NOTE)},\n "maps": {{\n{line(maps)}\n }},\n "standIns": {{\n{line(stand_ins)}\n }}\n}}\n')
    new = {v for v in maps.values() if v in land}
    print(f'{len(maps)} {"bushes" if bushes else "trees"} for {len(maps) + len(stand_ins)} species: {sum(v not in land for v in maps.values())} use a map of Earth, {len(new)} maps are new, shared:',
          '; '.join(' + '.join(g) for g in shared if len(g) > 1))


if __name__ == '__main__': main()