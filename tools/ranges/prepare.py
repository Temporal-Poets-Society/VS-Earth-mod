"""The maps the range bake reads, gathered from their sources into one folder: prepare.py <grid> <sources> <out>.
<grid> is tools/RangeGrid's output (what the game itself reads of climate and land), <sources> is rawdata. Writes
  land.npz    natural regions (RESOLVE Ecoregions 2017, CC BY 4.0) and six heights per cell (ETOPO 2022, public domain)
  eive.json   warmth of 13,490 European plants (EIVE 1.0, CC BY 4.0)
  maps.npz    real range maps of 127 European woody plants, native range only (Caudullo et al. 2017, CC BY 4.0)
  water.npz   drinking water within a day's walk, 0..1 (HydroRIVERS 1.0, and the game's own wetlands.bin)
  finds.npz   where each plant was found, and the height there (GBIF records under CC0 and CC BY, fetched by finds.py)
  more.npz    the same for names that came later (finds.py says why apart)
  homes.npz   real range maps of reptiles (GARD 1.7, Roll et al. 2017 and Caetano et al. 2022, CC0), for tools/fauna-packs.json,
              and as squares/<key> its mammals' ranges without people in squares of 96 km (PHYLACINE 1.2.1, CC0)
With a fourth argument, `later`, only the last two are made."""
import glob, json, os, struct, sys, zipfile, zlib, xml.etree.ElementTree as ET
import numpy as np, pyogrio, rasterio, rasterio.features, rasterio.transform, shapefile, shapely
ROWS, COLS, STEP = 1800, 3600, .1
grid, sources, out = (p.rstrip('/\\') + '/' for p in sys.argv[1:4])
os.makedirs(out, exist_ok=True)
cells = rasterio.transform.from_origin(-180, 90, STEP, STEP)


def natural_regions():
    with zipfile.ZipFile(sources + 'resolve-ecoregions-2017/Ecoregions2017.zip') as z:
        part = lambda end: z.open(next(n for n in z.namelist() if n.lower().endswith(end)))
        reader = shapefile.Reader(shp=part('.shp'), dbf=part('.dbf'), shx=part('.shx'), encoding='latin-1')
        shapes, names = [], {0: ['', 0, '']}
        for i, s in enumerate(reader.iterShapeRecords(), 1):
            r = s.record.as_dict()
            names[i] = [r['ECO_NAME'], int(r['BIOME_NUM']), r['REALM']]
            shapes.append((s.shape.__geo_interface__, i))
    return rasterio.features.rasterize(shapes, out_shape=(ROWS, COLS), transform=cells, fill=0, dtype='int32').astype(np.int16), names


def heights():
    """The middle height of each sixth of a cell's ground, from low to high (m): 36 one-minute points per cell."""
    six = np.empty((6, ROWS, COLS), np.int16)
    with rasterio.open(sources + 'ETOPO_2022_v1_60s_N90W180_surface.tif') as s:
        for r in range(0, ROWS, 100):
            a = s.read(1, window=((r * 6, (r + 100) * 6), (0, COLS * 6))).astype(np.float32)
            a = np.sort(a.reshape(100, 6, COLS, 6).transpose(0, 2, 1, 3).reshape(100, COLS, 36), 2)
            six[:, r:r + 100] = a.reshape(100, COLS, 6, 6).mean(3).transpose(2, 0, 1)
    return six


def indicator_values():
    """EIVE's value and niche width of each plant for moisture, nutrients, reaction, light and temperature."""
    ns = '{http://schemas.openxmlformats.org/spreadsheetml/2006/main}'
    z = zipfile.ZipFile(sources + 'eive/EIVE_Paper_1.0_SM_08.xlsx')
    strings = [''.join(t.text or '' for t in si.iter(ns + 't')) for si in ET.fromstring(z.read('xl/sharedStrings.xml')).iter(ns + 'si')]
    found = {}
    for _, row in ET.iterparse(z.open('xl/worksheets/sheet2.xml')):
        if row.tag != ns + 'row': continue
        v = []
        for c in row.iter(ns + 'c'):
            t = c.find(ns + 'v')
            v.append(None if t is None else strings[int(t.text)] if c.get('t') == 's' else t.text)
        row.clear()
        try: found[v[0]] = {k: (float(v[i]), float(v[i + 1])) for k, i in zip('MNRLT', (4, 7, 10, 13, 16))}
        except (TypeError, ValueError, IndexError): pass     # the header, and plants without every value
    return found


def real_maps():
    found = {}
    for d in glob.glob(sources + 'caudullo-chorology/**/shapefiles/', recursive=True):
        shapes = []
        for p in glob.glob(d + '*.shp'):
            if '_syn_' in os.path.basename(p) or '_clip' in os.path.basename(p): continue      # planted and gone wild; cut outlines
            shapes += [(s.__geo_interface__, 1) for s in shapefile.Reader(p).shapes() if s.shapeType != 0]
        if shapes:
            found[os.path.basename(os.path.dirname(d.rstrip('/\\'))).replace(' ', '_')] = np.packbits(
                rasterio.features.rasterize(shapes, out_shape=(ROWS, COLS), transform=cells, fill=0, all_touched=True, dtype='uint8') > 0)
    return found


def finds(file='finds.npz'):
    """Each name's finds (latitude, longitude, height in m), the height from the one-minute ground at the find."""
    with rasterio.open(sources + 'ETOPO_2022_v1_60s_N90W180_surface.tif') as s: ground = s.read(1).astype(np.float32)
    z = np.load(sources + 'gbif-finds/' + file)
    at = lambda p: ground[np.clip(((90 - p[:, 0]) * 60).astype(int), 0, 10799), np.clip(((p[:, 1] + 180) * 60).astype(int), 0, 21599)]
    return {n: np.c_[z[n], at(z[n])].astype(np.float32) for n in z.files}


def homes():
    """Each reptile's range by its key in the range file. An islet counts as a cell; what several species of one kind hold is one."""
    packs = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '../fauna-packs.json'), encoding='utf-8'))['species']
    reader = shapefile.Reader(sources + 'gard-1-7/Gard_1_7_ranges')
    at = {r['binomial'].strip(): i for i, r in enumerate(reader.iterRecords(fields=['binomial']))}
    squares = {'squares/animal/' + e['species']: squares_of(e['squares']) for e in packs if 'squares' in e}
    return squares | {'animal/' + e['species']: np.packbits(rasterio.features.rasterize([(reader.shape(at[n]).__geo_interface__, 1) for n in e['maps']],
            out_shape=(ROWS, COLS), transform=cells, fill=0, all_touched=True, dtype='uint8') > 0) for e in packs if 'maps' in e}


def squares_of(name):
    with rasterio.open(sources + 'phylacine-1-2-1/present-natural/' + name.replace(' ', '_') + '.tif') as s: a = s.read(1)
    assert a.shape == (142, 360) and (a == 1).any(), name
    return np.packbits((a == 1).ravel(), bitorder='little')


DAY_WALK = 35         # km an elephant herd goes from its water and back
LIVING = .1           # m3/s of mean flow: a stream that holds at least pools through most years
ENOUGH_WATER = .04    # km of such a stream per km2 around: one within reach from everywhere


def water():
    """Rivers by length, and half the share of wetland and lake, averaged over a day's walk. A salt pan counts as a lake: herds
    drink at the springs on its edge (Etosha, Makgadikgadi)."""
    km = np.zeros(ROWS * COLS)
    rivers = '/vsizip/' + sources + 'HydroRIVERS_v10_shp.zip/HydroRIVERS_v10_shp/HydroRIVERS_v10.shp'
    for first in range(0, 10_000_000, 1_000_000):
        _, _, lines, (length, flow) = pyogrio.raw.read(rivers, columns=['LENGTH_KM', 'DIS_AV_CMS'], skip_features=first, max_features=1_000_000)
        if not len(lines): break
        middle = shapely.get_coordinates(shapely.line_interpolate_point(shapely.from_wkb(lines), .5, normalized=True))
        row = np.clip(((90 - middle[:, 1]) / STEP).astype(int), 0, ROWS - 1)
        col = np.clip(((middle[:, 0] + 180) / STEP).astype(int), 0, COLS - 1)
        living = flow >= LIVING
        km += np.bincount((row * COLS + col)[living], length[living], ROWS * COLS)
    side = 6371.0088 * np.radians(STEP)
    area = side * side * np.cos(np.radians(90 - (np.arange(ROWS) + .5) * STEP))[:, None]
    lake = np.isin(np.fromfile(grid + 'land.f32', np.float32).reshape(ROWS, COLS), (2, 4))      # tools/RangeGrid: lake, salt lake
    much = km.reshape(ROWS, COLS) / area + np.maximum(wetland(), lake) * .5
    return np.clip(ndimage.gaussian_filter(much.astype(np.float32), DAY_WALK / side, mode=('nearest', 'wrap')) / ENOUGH_WATER, 0, 1)


def wetland():
    """The share of each cell that is marsh, bog or swamp forest, damp ground by half (src/Ground/Core/WetlandGrid.cs)."""
    b = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../assets/earth/config/wetlands.bin'), 'rb').read()
    _, north, step = struct.unpack('<ddd', b[4:28])
    cols, rows, layers = struct.unpack('<iii', b[28:40])
    assert cols == COLS and abs(step - STEP) < 1e-9
    at, names = 40, []
    for _ in range(layers):
        names.append(b[at + 1:at + 1 + b[at]].decode()); at += 1 + b[at]
    shares = np.frombuffer(zlib.decompress(b[at:], -15), np.uint8).reshape(layers, rows, cols) / 250.
    top, out = int(round((90 - north) / STEP)), np.zeros((ROWS, COLS))
    for name, share in zip(names, shares):
        out[top:top + rows] += share * {'marsh': 1, 'swampforest': 1, 'bog': 1, 'peatforest': 1, 'damp': .5}.get(name, 0)
    return out


if os.path.exists(sources + 'gbif-finds/more.npz'): np.savez_compressed(out + 'more.npz', **finds('more.npz'))
np.savez_compressed(out + 'homes.npz', **homes())
if sys.argv[4:] == ['later']: sys.exit()
regions, names = natural_regions()
land = np.fromfile(grid + 'land.f32', np.float32).reshape(ROWS, COLS)
bare = (land > 0) & (regions == 0)      # land the polygons miss (coast, islets): the nearest region within half a degree
from scipy import ndimage
distance, at = ndimage.distance_transform_edt(regions == 0, return_indices=True)
regions = np.where(bare & (distance <= 5), regions[at[0], at[1]], regions)
np.savez_compressed(out + 'land.npz', regions=regions, heights=heights())
json.dump(names, open(out + 'regions.json', 'w'))
eive, maps = indicator_values(), real_maps()
json.dump(eive, open(out + 'eive.json', 'w'))
np.savez_compressed(out + 'maps.npz', **maps)
np.savez_compressed(out + 'water.npz', near=water().astype(np.float32))
np.savez_compressed(out + 'finds.npz', **finds())
print(len(names) - 1, 'natural regions,', int((bare & (distance > 5)).sum()), 'land cells without one;', len(eive), 'plants with indicator values;', len(maps), 'real maps')