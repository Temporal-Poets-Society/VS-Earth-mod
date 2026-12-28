"""The lands each animal of tools/fauna-packs.json lives in: homes.py <grid> <sources>. Writes them into that file as WGSRPD codes, for
worlds that don't use the ranges' own maps, and prints each home's size and how many of the animal's finds lie in it."""
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from bake import Bake, PACKS, found_as

FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'fauna-packs.json')
OF_HOME, OF_LAND = .03, .25      # a land is named that holds this much of the home, or that the home holds this much of

b = Bake(*sys.argv[1:3])
w = b.w
by_land = lambda a: np.bincount(w.countries + 1, a, len(w.codes) + 1)[1:]        # (-1: land no country claims)
size = by_land(w.area)
missing = []
for key, e in PACKS.items():
    if e.get('quarantined') or e.get('water', 'land') not in ('land', 'waterside'): continue    # (the sea's animals: by hand in the file)
    note = []
    e['found'] = found_as(e)
    try: part = b.home(key, e, note)
    except ValueError as why: missing.append(f'{key}: {why}'); continue
    here = by_land(w.area * (part >= .5))
    if not here.any(): missing.append(f'{key}: no land in its home'); continue
    e['regions'] = sorted(c for c, a, s in zip(w.codes, here, size) if a and (a >= OF_HOME * here.sum() or a >= OF_LAND * s))
    cells = np.unique(b.found(e['found'])[0])
    cells = cells[cells >= 0]
    print(f"{key}|{e['taxon']}|{note[0]}|{here.sum():.0f} km2|{len(cells)} squares with finds, {(part[cells] >= .5).mean() if len(cells) else float('nan'):.0%} at home|{' '.join(e['regions'])}")
print(len(missing), 'without a home', *missing, sep='\n')
text = open(FILE, encoding='utf-8').read()
head = text[:text.index(' "species": [')]
keep = lambda e: {k: v for k, v in e.items() if k not in ('found', 'home_cells')}
with open(FILE, 'w', encoding='utf-8', newline='\n') as f:
    f.write(head + ' "species": [\n' + ',\n'.join('  ' + json.dumps(keep(e), ensure_ascii=False) for e in PACKS.values()) + '\n ]\n}\n')
