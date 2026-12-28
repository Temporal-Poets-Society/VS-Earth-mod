"""Where each plant and tree was really found: finds.py <out>. Reads GBIF's open map service (no account), only records under CC0 and
CC BY, as points: GBIF gathers the finds into small squares and gives the middle of the finds in each, so a species is its map and not
a pile of records from the countries that record most. Writes <out>/finds.npz (per name: latitude, longitude; `*` is every plant, so
that "nobody looked" can be told from "not there") and <out>/names.json (what GBIF took each name for). A name already there is not
asked again. Names that came after the first bake go to <out>/more.npz and more.json: how well a land was searched is measured by the
first ones, and every species' map would move with each new mod otherwise. Only the species' names are sent."""
import gzip, http.client, json, os, sys, threading, time, urllib.parse
from concurrent.futures import ThreadPoolExecutor, as_completed
import numpy as np

API = 'api.gbif.org'
KINDS = ('HUMAN_OBSERVATION', 'PRESERVED_SPECIMEN', 'OBSERVATION', 'MACHINE_OBSERVATION', 'OCCURRENCE', 'MATERIAL_SAMPLE', 'MATERIAL_CITATION')
OPEN = ('CC0_1_0', 'CC_BY_4_0')
# names GBIF keeps under another one; under the list's own it answers with a few stray records, or with another plant of that name
CALLED = {'Picea laxa': 'Picea glauca', 'Rosa cinnamomea': 'Rosa majalis',
          'Ferocactus acanthodes subsp. acanthodes': 'Ferocactus cylindraceus', 'Ixodia achilleoides': 'Ixodia achillaeoides',
          'Epilobium angustifolium': 'Chamaenerion angustifolium', 'Hibiscus elatus': 'Talipariti elatum', 'Oreomecon lapponica': 'Papaver lapponicum',
          'Taraxacum sect. Taraxacum': 'Taraxacum officinale'}
FINE, FINER, FEW = 4, 5, 8          # tiles of 11.25 degrees (squares of .18), of 5.6 (.09) for a species in up to eight of them


lines = threading.local()          # one open connection for each thread


def get(path, raw=False):
    for wait in (2, 5, 15, 30, 60, 120):
        try:
            if getattr(lines, 'open', None) is None: lines.open = http.client.HTTPSConnection(API, timeout=90)
            lines.open.request('GET', path, headers={'User-Agent': 'range-bake/1.0', 'Accept-Encoding': 'gzip'})
            answer = lines.open.getresponse()
            b = answer.read()
            if answer.status in (200, 204):
                if b and answer.headers.get('Content-Encoding') == 'gzip': b = gzip.decompress(b)
                return b if raw else json.loads(b)
            if answer.status in (400, 404): raise ValueError(f'{answer.status} for {path[:200]}')
        except (OSError, http.client.HTTPException): pass
        lines.open = None
        time.sleep(wait)
    raise IOError('no answer: ' + path[:200])


# ------------------------------------------------------------------ a Mapbox vector tile, as points
def varint(b, i):
    v = s = 0
    while True:
        c = b[i]; i += 1
        v |= (c & 127) << s; s += 7
        if c < 128: return v, i


def fields(b):
    i = 0
    while i < len(b):
        t, i = varint(b, i)
        kind = t & 7
        if kind == 0: v, i = varint(b, i)
        else:
            n = {1: 8, 5: 4}.get(kind)
            if n is None: n, i = varint(b, i)
            v = b[i:i + n]; i += n
        yield t >> 3, v


def points(query, z, x, y):
    """The middle of the finds in each square of a tile, as (latitude, longitude)."""
    out, width = [], 180 / 2 ** z
    for number, layer in fields(get(f'/v2/map/occurrence/adhoc/{z}/{x}/{y}.mvt?{query}', True)):
        if number != 3: continue
        extent, features = 4096, []
        for n, v in fields(layer):
            if n == 2: features.append(v)
            elif n == 5: extent = v
        for f in features:
            shape = next(v for n, v in fields(f) if n == 4)
            _, i = varint(shape, 0)
            a, i = varint(shape, i); b, i = varint(shape, i)
            px, py = (a >> 1) ^ -(a & 1), (b >> 1) ^ -(b & 1)
            if 0 <= px < extent and 0 <= py < extent: out.append((90 - (y + py / extent) * width, -180 + (x + px / extent) * width))
    return out


def everywhere(key):
    """All finds of a taxon: from coarse tiles to fine ones, only where something is."""
    ask = [('taxonKey', key), ('hasCoordinate', 'true'), ('hasGeospatialIssue', 'false'), ('occurrenceStatus', 'PRESENT'), ('srs', 'EPSG:4326'), ('mode', 'GEO_CENTROID')]
    query = urllib.parse.urlencode(ask + [('license', l) for l in OPEN] + [('basisOfRecord', k) for k in KINDS])
    tiles, found = [(0, 0), (1, 0)], []
    for z in range(FINER + 1):
        got = [(t, points(query, z, *t)) for t in tiles]
        full = [t for t, p in got if p]
        if z >= FINE: found = [p for _, ps in got for p in ps]
        if z == FINE and len(full) > FEW: break
        tiles = [(2 * x + i, 2 * y + j) for x, y in full for i in (0, 1) for j in (0, 1)]
    return np.array(found, np.float32).reshape(-1, 2)


def main(out):
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    from bake import species
    names = sorted({s for j in species() for s in (j['scientific'] if 'animal' not in j else j['animal'].get('found', []))})
    os.makedirs(out, exist_ok=True)
    first = os.path.join(out, 'finds.npz')
    done = set(np.load(first).files) if os.path.exists(first) else set()
    store, book = (os.path.join(out, 'more.npz'), os.path.join(out, 'more.json')) if done else (first, os.path.join(out, 'names.json'))
    finds = dict(np.load(store)) if os.path.exists(store) else {}
    taken = json.load(open(book, encoding='utf-8')) if os.path.exists(book) else {}

    def one(name):
        if name == '*': return name, dict(key=6, name='Plantae'), everywhere(6)
        # a plant's name may also be a beetle's; seaweeds and lichens are no plants to GBIF, nor are frogs
        for hint in (dict(kingdom='Plantae'), {}):
            m = get('/v1/species/match?' + urllib.parse.urlencode(dict(name=CALLED.get(name, name), **hint)))
            if m.get('matchType') not in ('NONE', 'HIGHERRANK'): break
        key = m.get('acceptedUsageKey') or m.get('usageKey')
        what = dict(asked=CALLED.get(name, name), key=key, name=m.get('scientificName'), rank=m.get('rank'), match=m.get('matchType'), status=m.get('status'), kingdom=m.get('kingdom'))
        if key is None or m.get('matchType') in ('NONE', 'HIGHERRANK'): return name, what, np.empty((0, 2), np.float32)
        return name, what, everywhere(key)

    def keep():
        np.savez_compressed(store + '.tmp.npz', **finds); os.replace(store + '.tmp.npz', store)
        json.dump(taken, open(book, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    # asked again: names nothing was found for, and names that CALLED has come to call otherwise
    again = lambda n: taken[n].get('match') in ('NONE', 'HIGHERRANK') or taken[n].get('asked', n) != CALLED.get(n, n)
    todo = [n for n in ['*'] + names if n not in done and (n not in finds or n not in taken or again(n))]
    print(len(todo), 'names to ask for', flush=True)
    with ThreadPoolExecutor(8) as pool:
        for n, done in enumerate(as_completed([pool.submit(one, name) for name in todo]), 1):
            name, what, p = done.result()
            finds[name], taken[name] = p, what
            print(name, len(p), what.get('match'), what.get('name'), flush=True)
            if n % 20 == 0: keep()
    keep()


if __name__ == '__main__': main(sys.argv[1])
