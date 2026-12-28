"""Adds maps to assets/earth/config/ranges.bin and leaves all others in it as they are, byte for byte: add.py <grid> <sources> <ranges.bin> <baked> <list.json>. <list.json> is a list like tree-maps.json
(bush-maps.json): its maps that <baked> (bake.py --bushes) has are packed, in the pieces the file has already; one of the same key is made anew in its place.

pack.py makes the whole file from every bake there is. This is for a new kind of species while the older bakes are not at hand, and for a change that is to move nobody. A home so small that the pieces blur it by more
than BLUR (pack.py) is named: it reads too wide or too thin until pack.py makes a region of it. As pack.py does, it writes the day and the number of species found into ranges-attribution.txt."""
import datetime, json, os, re, struct, sys, zlib, hashlib
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from scipy import ndimage
from bake import slug
from model import World, ROWS, COLS

BLOCK, REACH, BLUR = 5, 3, .15                           # as pack.py
squeeze = lambda a: (lambda z: z.compress(a.tobytes()) + z.flush())(zlib.compressobj(9, zlib.DEFLATED, -15))


def main(grid, sources, path, baked, listed):
    old = open(path, 'rb').read()
    assert old[:4] == b'ERG1' and hashlib.sha256(old[:-32]).digest() == old[-32:], 'not a whole range file'
    count, mapped = struct.unpack_from('<ii', old, 24)
    assert struct.unpack_from('<i', old, 4)[0] == BLOCK
    at = 32 + mapped
    regions = np.frombuffer(zlib.decompress(old[32:at], -15), np.uint16)
    index = []
    for _ in range(count):
        n = old[at] + 1
        index.append([old[at + 1:at + n].decode(), old[at:at + n + 32], *struct.unpack_from('<ii', old, at + n + 32)])
        at += n + 40
    for e in index: e.append(old[at:at + e[2] + e[3]]); at += e[2] + e[3]
    assert at == len(old) - 32
    # the file's own pieces: a region inside a square of half a degree, by region and then by square (SpeciesRanges.Pieces)
    w = World(grid, sources)
    known = np.flatnonzero(regions)
    distance, near = ndimage.distance_transform_edt(~w.lives, return_indices=True)
    of = np.full(ROWS * COLS, -1, np.int64); of[w.at] = np.arange(w.n)
    source = of[(near[0] * COLS + near[1]).ravel()[known]]
    assert (source >= 0).all() and distance.ravel()[known].max() <= REACH, 'another grid than the file was made with'
    row, col = np.divmod(known, COLS)
    pieces, cell = np.unique(regions[known].astype(np.int64) * 10 ** 7 + (row // BLOCK) * (COLS // BLOCK) + col // BLOCK, return_inverse=True)
    weight = w.area[source]; total = np.bincount(cell, weight)
    assert (len(pieces) + 1) // 2 == len(zlib.decompress(index[0][4][:index[0][2]], -15)), 'the pieces are not those of the file'
    new, off, found = {}, {}, set()
    for key in sorted(set(json.load(open(listed, encoding='utf-8'))['maps'].values())):
        file = f'{baked}/{slug(key)}.npz'
        if not os.path.exists(file):
            assert any(e[0] == key for e in index), f'{listed} names {key}, which is neither baked nor in the file'
            continue
        z = np.load(file)
        if json.load(open(file[:-4] + '.json')).get('finds'): found.add(key)
        part = (z['part'] / 255.)[source]
        v = np.round(np.bincount(cell, weight * part) / total * 15).astype(np.uint8)
        off[key] = (weight * np.abs(v[cell] / 15 - part)).sum() / max(1, (weight * part).sum())
        v = np.r_[v, np.zeros(len(v) % 2, np.uint8)]
        steps = np.round(z['step'] * 4).astype(np.uint8)
        parts, steps = squeeze(v[0::2] | v[1::2] << 4), squeeze(steps) if steps.any() else b''
        head = bytes([len(key)]) + key.encode('ascii') + struct.pack('<8f', *z['fit'].ravel())
        new[key] = [key, head, len(parts), len(steps), parts + steps]
    kept = [new.pop(e[0], e) for e in index]
    kept += new.values()
    data = old[:24] + struct.pack('<ii', len(kept), mapped) + old[32:32 + mapped] + b''.join(e[1] + struct.pack('<ii', e[2], e[3]) for e in kept) + b''.join(e[4] for e in kept)
    data += hashlib.sha256(data).digest()
    with open(path, 'wb') as f: f.write(data)
    credits = os.path.join(os.path.dirname(os.path.abspath(path)), 'ranges-attribution.txt')
    with open(credits, encoding='utf-8', newline='') as f: text = f.read()
    text = re.sub(r'baked \d{4}-\d\d-\d\d by', f'baked {datetime.date.today()} by', text, count=1)
    text = re.sub(r'where (\d+) plants and trees', lambda m: f'where {int(m[1]) + len(found & new.keys())} plants and trees', text, count=1)
    with open(credits, 'w', encoding='utf-8', newline='') as f: f.write(text)
    print(f'{len(off)} maps packed, {len(new)} of them new; {len(kept)} in the file, {len(old):,} to {len(data):,} bytes; parts off by {np.mean(list(off.values())):.3f} on average')
    for key, o in sorted(off.items(), key=lambda t: -t[1]):
        if o > BLUR: print(f'  blurred by {o:.2f}: {key}')


if __name__ == '__main__': main(*sys.argv[1:6])
