"""What of its own finds each plant's and tree's range holds: held.py <grid> <sources> <baked> [<tests/RangesTests/finds.txt> | unseen | lists].

A range made from a climate loses the ends of it first: the rainforest coast, the summits. So every species is asked three times:
all its finds in the lands that list it, the wettest tenth and the highest tenth of them (the outermost 3 % left out: gardens and
wrong places). Prints those that hold less than 70 %. With a fourth argument it writes a sample of the same finds for
tests/RangesTests, which asks the game's own code; a species that loses most of them needs its reason in losses.txt there.

Ranges made from finds hold those finds easily. `held.py leave <sources> <other sources>` copies the sources without any find in a
fifth of the world's blocks of 5 degrees; bake with those into a folder of its own, and `unseen` asks only about the finds in these
blocks. Beside it stands how much of all squares with any plant there the range holds: a range that holds everything knows nothing.

`lists` asks the other way: which land beside a species' own is full of its finds, but not on its list, and lies outside its range?
Such a list may be wrong (the melancholy thistle's once held Siberia alone). It prints every one that has no reason: that Kew calls
the species brought there by people (kew.json), or an entry under `unlisted` in known.json; and entries there that nothing needs."""
import os, re, shutil, sys, zlib
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from bake import Bake, KEW, KNOWN, slug, species
from model import COLS, LAT, LON

FEWEST = 20     # finds
THERE = .25     # a range holds a place from this share on
SAMPLE = 12     # places of each kind in the test
FULL = 25, .5   # squares with a find in an unlisted land; their share of its searched squares, against the share in the listed lands

def left_out(lat, lon): return np.random.default_rng(1318).random((36, 72))[((lat + 90) // 5).astype(int) % 36, ((lon + 180) // 5).astype(int) % 72] < .2


if sys.argv[1] == 'leave':
    shutil.copytree(sys.argv[2], sys.argv[3], ignore=shutil.ignore_patterns('finds.npz'))
    finds = np.load(sys.argv[2] + '/finds.npz')
    np.savez_compressed(sys.argv[3] + '/finds.npz', **{n: finds[n][~left_out(finds[n][:, 0], finds[n][:, 1])] for n in finds.files})
    sys.exit()

def full_lands(b, baked):
    """(species, land, finds, share of them the range holds, whether Kew calls it native there) of every list that may lack a land."""
    w = b.w
    each = lambda cells: np.bincount(w.countries[cells] + 1, minlength=len(w.codes) + 1)[1:]
    squares = lambda cells: np.unique(cells[cells >= 0])
    searched, on = each(squares(b.finds['*'][0])), w.grid(w.countries + 1.).astype(int)
    touch = np.zeros((len(w.codes) + 1,) * 2, bool)            # lands within three squares of each other: across a strait too
    for one, other in ((on[:, :-3], on[:, 3:]), (on[:-3], on[3:])): touch[one, other] = touch[other, one] = True
    for j in sorted(species(), key=lambda j: j['key']):
        f = f'{baked}/{slug(j["key"])}.npz'
        if 'animal' in j or j.get('grown') or not j['scientific'] or not os.path.exists(f): continue
        cells = squares(b.found(j['scientific'])[0])
        finds, listed = each(cells), np.isin(w.codes, j['codes'])
        usual = finds[listed].sum() / max(searched[listed].sum(), 1)
        beside = touch[1:, 1:][:, listed].any(1) & ~listed
        z = np.load(f)
        held = each(cells[(z['part'] / 255. * (z['climate'] / 255.) >= THERE)[cells]])
        kew = [KEW.get(n, {}) for n in j['scientific']]
        for i in np.flatnonzero(beside & (finds >= FULL[0]) & (finds / np.maximum(searched, 1) >= FULL[1] * usual) & (held < finds / 2)):
            native = any(w.codes[i] in k.get('native', []) for k in kew)
            if native or not any(w.codes[i] in k.get('introduced', []) for k in kew): yield j['key'], w.codes[i], int(finds[i]), held[i] / finds[i], native


b = Bake(*sys.argv[1:3])
if sys.argv[4:] == ['lists']:
    open_, needed = 0, set()
    for key, land, finds, share, native in full_lands(b, sys.argv[3]):
        why = [(n, c) for n, v in enumerate(KNOWN['unlisted']) for c in v['countries'] if c == land and re.fullmatch(v['species'], key)]
        needed.update(why)
        if why: continue
        open_ += 1
        print(f'{key}: {finds} squares with finds in {land}, {share:.0%} of them held; not on its list' + (', though Kew calls it native there' if native else ''))
    idle = [(v['species'], c) for n, v in enumerate(KNOWN['unlisted']) for c in v['countries'] if (n, c) not in needed]
    for s, c in idle: print(f'{s}: its reason for {c} in known.json is not needed any more')
    print(len(needed), 'lands left out for a reason,', open_, 'without one')
    sys.exit(bool(open_ or idle))
w, low, lines, held, others = b.w, [], [], [], []
unseen = sys.argv[4:] == ['unseen']
apart = left_out(LAT[w.row], LON[w.col])
anyone = np.unique(b.finds['*'][0])
anyone = anyone[anyone >= 0]
def places(cells, dice):
    row, col = np.divmod(w.at[np.sort(dice.permutation(np.unique(cells))[:SAMPLE])], COLS)
    return ' '.join(f'{90 - (r + .5) / 10:.2f},{(c + .5) / 10 - 180:.2f}' for r, c in zip(row, col))
for j in sorted(species(), key=lambda j: j['key']):
    f = f'{sys.argv[3]}/{slug(j["key"])}.npz'
    if 'animal' in j or not os.path.exists(f): continue
    cells, height = b.found(j['scientific'])
    home = cells >= 0
    land = w.listed(j['codes']) & (apart | (not unseen))
    home[home] = land[cells[home]]
    cells, height = cells[home], height[home]
    if len(cells) < FEWEST: continue
    z = np.load(f)
    holds = z['part'] / 255. * (z['climate'] / 255.) >= THERE
    there = holds[cells]
    if land[anyone].any(): others.append(holds[anyone[land[anyone]]].mean())
    def tenth(v):
        lo, hi = np.quantile(v, (.87, .97))
        return (v >= lo) & (v <= hi)
    kinds = [np.ones(len(cells), bool), tenth(w.climate[2][0][cells]), tenth(height)]
    shares = [there[k].mean() for k in kinds]
    held.append(shares)
    if min(shares) < .7: low.append((min(shares), j['key'], len(cells), *(round(float(s), 2) for s in shares)))
    dice = np.random.default_rng(zlib.crc32(j['key'].encode()))       # each species its own, so that no other one's finds move its sample
    lines.append('|'.join([j['key']] + [places(cells[k], dice) for k in kinds]))
print(len(held), 'species hold of all their finds, the wettest, the highest', np.mean(held, 0).round(3), '; of all squares with any plant', np.mean(others).round(3))
for x in sorted(low): print(*x[1:])
if len(sys.argv) > 4 and not unseen:
    open(sys.argv[4], 'w', encoding='ascii', newline='\n').write("""# Finds of plants and trees (GBIF, CC0 and CC BY; assets/earth/config/ranges-attribution.txt), a sample per species by tools/ranges/held.py:
# key | finds in the lands that list it | of their wettest tenth | of their highest tenth (latitude,longitude of the 0.1 degree cell)
""" + '\n'.join(lines) + '\n')
