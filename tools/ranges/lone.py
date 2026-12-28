"""Lands of our own trees that lie far from all their others: lone.py <grid> <sources>. Kew's list called silver birch native in southern Argentina, and Patagonia grew birches (EA-0456). A mainland that is LONE_KM or
more from the rest of a species' native lands, when those are FEWEST or more that lie together, is a mistake of the list or needs a look: named here unless known.json has it under `lone`. bake.py --trees asks first."""
import json, os, sys
import numpy as np
from model import World, LAT, LON

HERE = os.path.dirname(os.path.abspath(__file__))
LONE_KM, FEWEST = 1500, 8
ISLAND = 200_000                          # km2: seeds reach an island over the sea (Hawaii, the Tuamotus), so it says nothing
EARTH_KM = 6371


def lone_lands(w, native):
    """(species, land) for each lone land of `native`: {species: its lands}."""
    lat, lon = np.radians(LAT[w.row]), np.radians(LON[w.col])
    at = np.stack([np.cos(lat) * np.cos(lon), np.cos(lat) * np.sin(lon), np.sin(lat)], 1)
    spots, small = {}, set()
    for code, i in w.index.items():
        here = np.flatnonzero(w.countries == i)
        if len(here): spots[code] = at[here[::max(1, len(here) // 60)]]
        if w.area[here].sum() < ISLAND: small.add(code)
    near = lambda a, b: (spots[a] @ spots[b].T).max() > np.cos(LONE_KM / EARTH_KM)
    for name, lands in sorted(native.items()):
        left, groups = {c for c in lands if c in spots}, []
        while left:
            group, todo = set(), [left.pop()]
            while todo:
                group.add(a := todo.pop())
                more = {b for b in left if near(a, b)}
                left -= more; todo += more
            groups.append(group)
        groups.sort(key=len)
        if len(groups) > 1 and len(groups[-1]) >= FEWEST:
            yield from ((name, c) for g in groups[:-1] if len(g) == 1 for c in g if c not in small)


def unknown(w, native, known):
    """The lone lands that nobody has looked at yet."""
    fine = {(v['species'], c) for v in known for c in v['countries']}
    return [l for l in lone_lands(w, native) if l not in fine]


if __name__ == '__main__':
    from bake import KEW, KNOWN, own_species
    ours = {j['name']: KEW[j['name']]['native'] for j in own_species() if j['name'] in KEW}
    found = unknown(World(*sys.argv[1:3]), ours, KNOWN['lone'])
    for name, land in found: print(f'{name}: native in {land}, far from all its other lands')
    print(len(ours), 'species,', len(found), 'lone lands to look at')
    sys.exit(bool(found))
