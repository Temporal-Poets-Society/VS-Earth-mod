"""assets/earth/config/ranges.bin from the bake's folder: pack.py <grid> <sources> <baked> <ranges.bin> [<our trees baked>]. Read by src/Ranges/Core/SpeciesRanges.cs.

A species' part of the world changes with the natural regions and, where its source map says so, slowly inside them. So the file
keeps one map of the natural regions (0.1 degree) and per species one value (0..15) for each piece of a region inside a half
degree square: 2 kB each instead of 11, off by 4 % on average. A home smaller than such a piece is a region of its own.

The trees of our own tree mod (bake.py --trees, those tree-maps.json gives a map of their own) come last and move nobody: their small
homes only split regions, and a species from before them keeps its value in both halves, so that it reads the same everywhere.

  "ERG1", int block (cells per square), float[4] soft steps, int species, int length + deflated ushort[1800*3600] region + 1 (0: none)
  per species: byte length + key, float[8] limits (low, high of cold, warm, wet, summer), int length of the parts, int length of give-way
  then per species: deflated parts (two to a byte, in the order region, square), deflated byte[180*360] of quarter steps (or none)
  then SHA-256 of all that, so that a damaged file is refused when it is read and not while land is made

The bushes of that mod (bush-maps.json) are not in what this writes: add.py puts them in after it.

Packed beside ranges-attribution.txt, it also writes there the day and how many species' finds the ranges read."""
import datetime, glob, hashlib, json, re, struct, sys, zlib
import os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from scipy import ndimage
from model import World, ROWS, COLS, SOFT
BLOCK = 5
SMALL = 5e4     # km2: homes up to this size that the pieces would blur by more than BLUR are regions of their own
BLUR = .15
REACH = 3       # cells of sea, ice and salt lake next to living land that go by it: coasts, islets, the edges of glaciers

grid, sources, baked, out = sys.argv[1:5]
trees = sys.argv[5] if len(sys.argv) > 5 else None
w = World(grid, sources)
distance, (near_row, near_col) = ndimage.distance_transform_edt(~w.lives, return_indices=True)
known = np.flatnonzero(distance <= REACH)
of = np.full(ROWS * COLS, -1, np.int64)
of[w.at] = np.arange(w.n)
source = of[(near_row * COLS + near_col).ravel()[known]]               # each known cell's living land
row, col = np.divmod(known, COLS)
region = w.nature[source].astype(np.int64)
weight = w.area[source]
def pieces():
    piece, of_cell = np.unique(region * 10 ** 7 + (row // BLOCK) * (COLS // BLOCK) + col // BLOCK, return_inverse=True)
    return piece, of_cell, np.bincount(of_cell, weight)
def blur(part, v): return (weight * np.abs(v[cell_piece] / 15 - part)).sum() / max(1, (weight * part).sum())
def in_pieces(part): return np.round(np.bincount(cell_piece, weight * part) / total * 15).astype(np.uint8)
told = {}                                                              # key: what the bake says of it
def read(folder, wanted=None):
    files = []
    for f in sorted(glob.glob(folder + '/*.json')):
        d = json.load(open(f))
        if wanted is not None and d['key'] not in wanted: continue
        if d.get('empty') or 'error' in d: print('left out:', d['key'])
        else:
            files.append((d['key'], np.load(f[:-5] + '.npz')))
            told[d['key']] = d
    return files
def split(files):
    """The regions, with each small home of these species as one of its own."""
    homes = region
    for key, p in files:
        part = (p['part'] / 255.)[source]
        if (weight * part).sum() < SMALL and blur(part, in_pieces(part)) > BLUR:
            homes = np.unique(homes * 2 + (part >= .5), return_inverse=True)[1]
            print('a region of its own:', key)
    assert homes.max() < 65535
    return homes
files = read(baked)
piece, cell_piece, total = pieces()
region = split(files)
piece, cell_piece, total = pieces()
values = [in_pieces((p['part'] / 255.)[source]) for _, p in files]
if trees:
    maps = set(json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'assets', 'earth', 'config', 'tree-maps.json'), encoding='utf-8'))['maps'].values())
    ours = read(trees, maps - {key for key, _ in files})
    assert maps == {key for key, _ in files + ours} & maps, 'tree-maps.json names a map that is not baked'
    before = cell_piece
    region = split(ours)
    piece, cell_piece, total = pieces()
    came_from = np.empty(len(piece), np.int64)
    came_from[cell_piece] = before                                      # (a new piece lies inside one old one)
    assert (came_from[cell_piece] == before).all()
    values = [v[came_from] for v in values] + [in_pieces((p['part'] / 255.)[source]) for _, p in ours]
    files += ours
regions = np.zeros(ROWS * COLS, np.uint16)
regions[known] = region + 1
deflate = lambda a: zlib.compressobj(9, zlib.DEFLATED, -15)
def pack(a):
    z = deflate(a)
    return z.compress(a.tobytes()) + z.flush()
index, blobs, off = [], [], []
for (key, p), v in zip(files, values):
    off.append(blur((p['part'] / 255.)[source], v))
    v = np.r_[v, np.zeros(len(v) % 2, np.uint8)]
    parts = pack(v[0::2] | v[1::2] << 4)
    steps = np.round(p['step'] * 4).astype(np.uint8)
    steps = pack(steps) if steps.any() else b''
    key = key.encode('ascii')
    index.append(bytes([len(key)]) + key + struct.pack('<8f', *p['fit'].ravel()) + struct.pack('<ii', len(parts), len(steps)))
    blobs.append(parts + steps)
m = pack(regions)
data = b'ERG1' + struct.pack('<i4fii', BLOCK, *SOFT, len(index), len(m)) + m + b''.join(index) + b''.join(blobs)
data += hashlib.sha256(data).digest()
open(out, 'wb').write(data)
credits = os.path.join(os.path.dirname(os.path.abspath(out)), 'ranges-attribution.txt')
if os.path.exists(credits):
    plants = sum(bool(d.get('finds')) for d in told.values())
    animals = sum('finds' in d.get('note', []) for d in told.values())
    with open(credits, encoding='utf-8', newline='') as f: text = f.read()
    for was, now in ((r'baked \d{4}-\d\d-\d\d by', f'baked {datetime.date.today()} by'), (r'where \d+ plants and trees and \d+ frogs', f'where {plants} plants and trees and {animals} frogs')):
        text, times = re.subn(was, now, text)
        assert times == 1, was
    with open(credits, 'w', encoding='utf-8', newline='') as f: f.write(text)
print(f'{len(index)} species, {len(piece)} pieces, {len(data):,} bytes (the map {len(m):,}); parts off by {np.mean(off):.3f} on average, {np.max(off):.3f} at most ({files[int(np.argmax(off))][0]})')