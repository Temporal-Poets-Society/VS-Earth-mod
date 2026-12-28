"""Where every plant, tree and land animal Earth knows may live, from the catalogues' own ranges: bake.py <grid> <sources> <out> [--only REGEX]
[--workers 3]. One <out>/<key>.npz per species (its part of the world, its climate, how far that gives way) and its numbers in
<out>/<key>.json; pack.py makes assets/earth/config/ranges.bin of them. Decision 0124 explains each step. A species already in
<out> is not made again; one of our own trees (--trees), or a species of theirs, is when what it is made from has changed."""
import argparse, functools, hashlib, json, os, re, sys, time, traceback
for v in ('OMP_NUM_THREADS', 'OPENBLAS_NUM_THREADS', 'MKL_NUM_THREADS'): os.environ.setdefault(v, '1')
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import base64, math, zlib
from multiprocessing import Pool
import numpy as np
from scipy import ndimage
from scipy.sparse.csgraph import connected_components
from scipy.spatial import cKDTree
from model import World, warmth, ROWS, COLS, STEP, LAT, LON, HEIGHTS, RULED_OUT

HERE = os.path.dirname(os.path.abspath(__file__))
CONFIG = os.path.join(HERE, '..', '..', 'assets', 'earth', 'config')
read = lambda n: json.load(open(os.path.join(CONFIG, n), encoding='utf-8-sig'))
# where a Caudullo map is complete: Europe, North Africa and the Near East's coast
MAPPED = (30, 72, -11, 60)
LIMITS = [a + b for a in ('min', 'max') for b in ('Temp', 'Rain', 'ColdMonth', 'WarmMonth', 'Elevation')]
KNOWN = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'known.json'), encoding='utf-8'))
# the lands each species is native to and was brought to, by Kew (WCVP)
KEW = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'kew.json'), encoding='utf-8'))
# animals whose home is their own map, their finds or a place by hand
FAUNA_PACKS = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'fauna-packs.json'), encoding='utf-8'))
PACKS = {'animal/' + e['species']: e for e in FAUNA_PACKS['species']}
PACK_PROVIDERS = {p['id'] for p in FAUNA_PACKS['providers']}
# what says where an animal lived
FACTS = ('mask', 'envelopes', 'regions', 'excludedRegions', 'range1318Regions', 'added1318Regions', 'lost1318Regions', 'lost1318Envelopes')
# a subspecies that its species' map or number does speak for; any other subspecies isn't its species (the Siberian birch isn't Europe's)
SAME = {'Olea europaea subsp. europaea': 'Olea europaea'}
# maps that show where people planted a tree, or what they left of it: the tree rules don't use them either
TREES = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'tree-taxa.json'), encoding='utf-8-sig'))
PLANTED = set(TREES['chorology']['exclude'])
# a land that Kew's list has wrong (the "exclusions" of tree-taxa.json, which the game's trees go by too) is one that people brought the species to
for wrong in TREES['exclusions']:
    if lands := KEW.get(wrong['taxon']):
        lands['native'], lands['introduced'] = [c for c in lands['native'] if c not in wrong['regions']], sorted({*lands['introduced'], *wrong['regions']})
own_name = lambda s: SAME.get(s, s)
NEAR = 40                                # km
SEARCHED = 4, 12                         # species of ours per square with any: from here on, and from there fully, a thorough search
FEWEST_FINDS = 6                         # squares with finds that show an animal's home
ENOUGH_FINDS = 8                         # finds (finds.py: one per square of GBIF's map): fewer don't show the climate a species lives in
slug = lambda key: re.sub(r'[^A-Za-z0-9_.-]+', '~', key)


def found_as(e):
    """The names an animal of tools/fauna-packs.json is looked for by in GBIF (finds.py): its own, unless it says otherwise."""
    return e.get('names', [e['taxon']])


def tree_key(entry):
    """A tree entry's key in ranges.bin (RegionalTreeCatalog.KeyOf)."""
    return 'tree/' + entry['generators'][0] + ('/' + entry['kind'] if 'kind' in entry else '')


def measured(tree):
    """Which of a tree's yearly limits were measured and not set by hand. Over whole countries they said nothing about the tree;
    tree_limits.py measures them again over its range."""
    kind = tree.get('climate', '')
    if not kind: return ()
    rain = () if 'minRain' in TREES['floralOverrides'].get(tree['generators'][0][5:], {}) else ('minRain', 'maxRain')
    # 'manual' alone: both temperatures by hand; 'own range, manual maxTemperature': that one
    return rain + tuple(k for k in ('minTemp', 'maxTemp') if kind != 'manual' and 'manual ' + k not in kind)


def species():
    """Every species the catalogues range, by the key the game asks for."""
    placement = read('placement.json')
    for t in placement['taxa']:
        # limits set by hand stay; the others were measured over whole countries, which this replaces
        own = {k: t['climate'][k] for k in t['climate'].get('byHand', [])}
        yield dict(key='plant/' + t['id'], name=t['name'], codes=t['regions'], native=t['native'], scientific=t['scientific'], own=own,
                   field=t['kind'] == 'crop', grown=t['kind'] in ('crop', 'fruitTree') and set(t['regions']) != set(t['native']), watered=t.get('water', False))
    planted = lambda key: any(re.fullmatch(v['species'], key) for v in KNOWN['planted'])
    for r in read('regionalplants.json')['rules']:
        if r['basis'] != 'climateOnly' and r.get('regions'):
            yield dict(key='plant/' + r['id'], name=r['name'], codes=r['regions'], scientific=r.get('taxa') or [], watered=r.get('water', False))
    trees = read('regionaltrees.json')['entries']
    for e in trees:
        # a vanilla rule whose generator another mod's rule takes over has that rule's range (RegionalTreeCatalog: replacedBy)
        if any(o['provider'] in e.get('replacedBy', ()) and e['generators'][0] in o['generators'] for o in trees): continue
        if not e.get('cultivated'):
            own = {k: e[k] for k in LIMITS if k in e} | {k: e[k + 'erature'] for k in ('minTemp', 'maxTemp') if k + 'erature' in e}
            own = {k: v for k, v in own.items() if k not in measured(e)} | ({'warmer': e['warmer']} if 'warmer' in e else {})
            yield dict(key=tree_key(e), name=', '.join(e['taxa'][:3]), codes=e['regions'], scientific=e['taxa'], mask=e.get('rangeMask'), own=own, watered='water' in e,
                       field=False, grown=planted(tree_key(e)))
    # one map for a species, whoever brings it (tools/animals.json): its facts are the same in both catalogues
    shown = {}
    for e in read('fauna-vanilla.json')['entries']:
        if e.get('climate'): shown[e['species']] = e; yield dict(key='animal/' + e['species'], name=e.get('taxon') or e['family'] + ' ' + e['type'], animal=e, own=e)
    alive = set(placement['fauna']['aliveIn1318'])
    for e in read('fauna-species.json')['entries']:
        # the sea's and the coast's animals go by their water, not by the land's climate
        if e['water'] in ('land', 'waterside') and not e.get('quarantined') and (not e['extinct'] or e['taxon'] in alive):
            if (same := shown.get(e['species'])) is not None:
                # (an animal of these packs whose species another catalogue knows was written from that one, by build-fauna-packs.py)
                copied = e['provider'] in PACK_PROVIDERS and 'animal/' + e['species'] not in PACKS
                # (currentMask only gives back land that the losses took: without a loss it says nothing, and the game's catalogue leaves it out)
                facts = FACTS + (('currentMask',) if e.get('lost1318Regions') or e.get('lost1318Envelopes') else ())
                if not copied and any(same.get(k) != e.get(k) for k in facts): raise SystemExit(f"two ranges for {e['species']}: {e['provider']}'s and another's")
                continue
            key, shown[e['species']] = 'animal/' + e['species'], e
            if key in PACKS: e = e | PACKS[key] | dict(found=found_as(PACKS[key]))
            yield dict(key=key, name=e['taxon'], animal=e, own=e)


# our own tree mod's list that is baked: its trees, or its bushes (--bushes), whose maps are made in the same way
OURS = 'tree'


def species_key(name):
    """The key of one species' map of our own tree mod: `tree/fagus-sylvatica`, `bush/corylus-avellana`, by its name and never by the mod that brings it."""
    return OURS + '/' + re.sub(r'[^a-z0-9]+', '-', name.lower()).strip('-')


def tree_list():
    return json.load(open(os.path.join(HERE, 'own-bushes.json' if OURS == 'bush' else 'own-trees.json'), encoding='utf-8'))


def own_species():
    """Every species of our own tree mod's list by itself (own_trees.py), whether it is placed, drawn as another tree or not drawn at all.
    Its lands are those Kew calls it native to, or for one Kew doesn't know those its finds show. A species Earth already has an entry of
    its own for is made under that entry's key, so that what known.json says of it holds here too."""
    earlier = {}
    for j in species():
        if 'animal' not in j and len(j['scientific']) == 1 and (j['key'].startswith('tree/') or j['scientific'][0] not in earlier):
            earlier[j['scientific'][0]] = j['key']
    d = tree_list()
    for name in sorted({n for tree, t in d['trees'].items() for n in [tree, *t['plays']]} | set(d['nobody'])):
        if '(' in name: continue                    # ("Salix (shrub willow)": a kind of another mod, no species)
        yield dict(key=earlier.get(name, species_key(name)), file=slug(species_key(name)), name=name, scientific=[name], codes=KEW[name]['native'] if name in KEW else None,
                   own={}, watered=False, field=False, grown=False)


def own_trees():
    """Every tree of our own tree mod placed in game, with the species it stands in for: its map is made of theirs and covers them all
    (the author, 21 December 2026: "combined map shall take both or all habitats")."""
    d = tree_list()
    if d['either']: raise SystemExit('own-trees.json: settle which tree stands in for ' + ', '.join(d['either']))
    if OURS == 'bush':                               # (no land needs a bush: there are no gaps to fill, and no island a stand-in)
        yield from (dict(key=species_key(bush), name=bush, scientific=[bush] + sorted(t['plays']), islands=[], reach=[]) for bush, t in sorted(d['trees'].items()))
        return
    # (where a tree's climate gives way so that no forest falls between the maps: gaps.py)
    reach = json.load(open(os.path.join(HERE, 'tree-gaps.json'))) if os.path.exists(os.path.join(HERE, 'tree-gaps.json')) else {}
    # (islands whose own trees are not ours: the tree that stands in for them there, tree-islands.json)
    islands = {}
    for code, v in json.load(open(os.path.join(HERE, 'tree-islands.json'), encoding='utf-8')).items():
        if code == 'note': continue
        if v['tree'] not in d['trees']: raise SystemExit(f"tree-islands.json: {v['tree']} is not placed any more")
        islands.setdefault(v['tree'], []).append(code)
    # (the maps the flood rule asks for a tree's part of the world alone: RegionalTreeCatalog.Native)
    by_flood = {e['range'] for e in read('regionaltrees.json')['floodTrees']}
    for tree, t in sorted(d['trees'].items()):
        yield dict(key=species_key(tree), name=tree, scientific=[tree] + sorted(t['plays']), islands=islands.get(tree, []), reach=reach.get(species_key(tree), [])) \
            | ({'river': True} if species_key(tree) in by_flood else {})


def said_of(j):
    """What says where a species of our own trees lives besides its lands and finds: the entries of known.json that name it, the lands it
    was brought to, whether its map counts."""
    of = {j['key'], species_key(j['name'])}
    names = lambda v: isinstance(v, dict) and any(re.fullmatch(v[k], key) or v[k] == key for k in ('species', 'from') if k in v for key in of)
    said = {k: [v for v in vs if names(v)] for k, vs in KNOWN.items() if k not in ('note', 'lone')}   # (lone.py only asks)
    for k in ('apart', 'carried'):                   # (groups newer than the kept bakes: a tree they do not name is not made again for them)
        if not said[k]: del said[k]
    return [said, KEW.get(j['name'], {}).get('introduced'), own_name(j['name']) in PLANTED]


def names_it(entry, j):
    """Whether an entry of known.json is about this species: by its key, or for one of our own trees also by the key of its own map, where
    the correction is not for the map Earth has of it already."""
    return bool(re.fullmatch(entry['species'], j['key']) or 'file' in j and re.fullmatch(entry['species'], species_key(j['name'])))


def made_from(*of):
    """What a map was made from, in short, so that only the maps a change touches are made again (main). A change of the sources or of
    the method wants a new folder."""
    return hashlib.sha256(json.dumps(of, sort_keys=True).encode()).hexdigest()[:16]


class Bake:
    def __init__(self, grid, sources):
        self.w = World(grid, sources)
        self.eive = json.load(open(sources + '/eive.json'))
        maps = np.load(sources + '/maps.npz')
        self.maps = {k.replace('_', ' '): maps[k] for k in maps.files}
        w = self.w
        read_finds = lambda f: {n: (w.cell_of(f[n]), f[n][:, 2]) for n in f.files}
        self.finds = read_finds(np.load(sources + '/finds.npz'))
        self.everyone = {}
        kinds, any_kind = np.zeros(w.n, np.float32), np.zeros(w.n, np.float32)
        for n, (cells, _) in self.finds.items():
            cells = np.unique(cells[cells >= 0])
            if n == '*': any_kind[cells] = 1
            else: kinds[cells] += 1
        near = lambda a: np.maximum(w.flat(w.blur(w.grid(a), NEAR)), 0)
        self.searched = np.clip((near(kinds) / np.maximum(near(any_kind), 1e-6) - SEARCHED[0]) / (SEARCHED[1] - SEARCHED[0]), 0, 1)
        # (names that came later say nothing of how well a land was searched: finds.py)
        if os.path.exists(sources + '/more.npz'): self.finds = read_finds(np.load(sources + '/more.npz')) | self.finds
        self.homes = np.load(sources + '/homes.npz') if os.path.exists(sources + '/homes.npz') else {}
        self.water = w.flat(np.load(sources + '/water.npz')['near'])
        s, n, west, east = MAPPED
        self.mapped = (LAT[w.row] >= s) & (LAT[w.row] <= n) & (LON[w.col] >= west) & (LON[w.col] <= east)

    def beyond_map(self, real, part, codes):
        """The part of the world where a real map ends inside a country: what the map shows of a country says where the species
        lives in the rest of it, by natural region."""
        w = self.w
        held, shown = w.share(real & self.mapped), w.share(self.mapped * 1.)
        region = np.clip((held / np.maximum(shown, 1e-6) - .2) / .3, 0, 1) * (shown > .05)
        out = part.copy()
        for c in codes:
            m = w.countries == w.index[c]
            if m.any() and self.mapped[m].mean() > .1: out[m] = np.minimum(out[m], region[w.nature[m]])
        return out

    def found(self, names):
        """The squares where any of these names was found, and their heights."""
        got = [self.finds[n] for n in names if n in self.finds]
        return tuple(np.concatenate(v) for v in zip(*got)) if got else (np.empty(0, int), np.empty(0))

    def evidence(self, cells, part):
        """World.evidence at a distance that goes with the size of the species' part of the world, 40 to 120 km; but where people
        looked so closely that 40 km say enough, those decide: the bogs of southern Sweden put no cloudberry in Denmark. Siberia isn't
        such land: a square there has one or two of the species recorded, where a square of Denmark has eighty."""
        w = self.w
        def at(km, often=25):
            if km not in self.everyone: self.everyone[km] = w.around(self.finds['*'][0], km)
            return w.evidence(cells, self.everyone[km], km, often)
        km = int(np.clip(round(math.sqrt((w.area * part).sum()) / 12 / 20) * 20, NEAR, 120))
        unknown, present = at(km)
        if km == NEAR: return unknown, present
        unsure, near = at(NEAR, 50)               # its thinnest quarter is land few people record: no measure for well known land
        return unknown, present + (near - present) * (1 - unsure) * self.searched

    def by_hand(self, key):
        """The place or the natural regions known.json names for a species, with its entry; None for most."""
        for v in KNOWN['places']:
            if re.fullmatch(v['species'], key): return self.boxes(v['boxes']) & (self.regions(v['regions']) if 'regions' in v else True), v
        for v in KNOWN['regions']:
            if not re.fullmatch(v['species'], key): continue
            return self.regions(v['regions']), v
        return None

    def regions(self, names):
        at = np.isin(self.w.region_names, names)
        if at.sum() != len(names): raise ValueError('unknown natural region among ' + ', '.join(names))
        return at[self.w.nature]

    def near(self, names, countries):
        """Natural regions, whole in the countries named and fading out 50 to 150 km beyond them."""
        return self.regions(names) * np.clip((150 - self.w.distance(self.w.listed(countries))) / 100, 0, 1)

    def shown_in(self, real):
        """The countries a real map shows the species in, where the map is complete."""
        w = self.w
        return np.isin(w.countries, np.unique(w.countries[real & self.mapped])) & self.mapped

    def driest(self, key, codes):
        for v in KNOWN['deserts']:
            if re.fullmatch(v['species'], key): return math.log(v['least'])
        return self.w.dry_limit(codes)

    def from_sea(self): return self.w.distance(self.w.flat(ndimage.binary_dilation(~self.w.land)))

    def real_map(self, name): return self.w.flat(np.unpackbits(self.maps[name], count=ROWS * COLS).reshape(ROWS, COLS)) > 0

    def tree_mask(self, text):
        a = np.unpackbits(np.frombuffer(zlib.decompress(base64.b64decode(text)), np.uint8), bitorder='little')
        m = np.ones((ROWS, COLS), bool)
        m[100:700] = a[:600 * COLS].reshape(600, COLS)
        return self.w.flat(m) > 0

    def by_mask(self, mask, codes):
        """A tree's part of the world from its stored map, and the land that map shows. The map speaks only inside the listed
        countries it was drawn over: it is set everywhere else, and along those countries' borders a cell wide. A listed country
        that is set throughout is full of the tree where a European map reaches, and unmapped elsewhere."""
        w = self.w
        listed = w.listed(codes)
        share = np.bincount(w.countries + 1, mask) / np.maximum(np.bincount(w.countries + 1), 1)
        whole = [c for c in codes if c in w.index and share[w.index[c] + 1] > .98]
        drawn = listed & ~w.listed(whole)
        silent = [c for c in whole if self.mapped[w.countries == w.index[c]].mean() < .5]
        m = w.grid(mask & drawn) > 0
        # a strip one cell wide is the difference of two border drawings (the sea beside it counts as map, for peninsulas)
        real = w.flat(m & ndimage.binary_opening(m | ~w.land, np.ones((2, 2), bool))) > 0
        beyond = np.where(self.mapped, 0, w.from_list(silent) if silent else 0)
        unmapped = np.where(self.mapped, 1, w.from_list(codes))
        return np.where(drawn, real, np.where(listed, unmapped, beyond)), real | (mask & listed & ~drawn)

    def boxes(self, boxes):
        la, lo, m = LAT[self.w.row], LON[self.w.col], np.zeros(self.w.n, bool)
        for west, south, east, north in boxes:
            m |= (la >= south) & (la <= north) & ((lo >= west) & (lo <= east) if west <= east else (lo >= west) | (lo <= east))
        return m

    def squares(self, text):
        """A PHYLACINE raster (RegionalFaunaCatalog.InMask: Behrmann equal-area, cells of 96 km)."""
        return self.in_squares(np.frombuffer(base64.b64decode(text), np.uint8))

    def in_squares(self, bits):
        b = np.unpackbits(bits, bitorder='little').reshape(142, 360)
        e2, k0 = .0066943799901413165, math.cos(math.pi / 6) / math.sqrt(1 - .0066943799901413165 * .25)
        e, s = math.sqrt(e2), np.sin(np.radians(LAT[self.w.row]))
        q = (1 - e2) * (s / (1 - e2 * s * s) - np.log((1 - e * s) / (1 + e * s)) / (2 * e))
        c = np.floor((6378137 * k0 * np.radians(LON[self.w.col]) + 17367529) / 96486.27222222222).astype(int)
        r = np.floor((7348382 - 6378137 * q / (2 * k0)) / 96514.95774647887).astype(int)
        ok = (r >= 0) & (r < 142) & (c >= 0) & (c < 360)
        return (b[np.clip(r, 0, 141), np.clip(c, 0, 359)] > 0) & ok

    # ------------------------------------------------------------------ one species
    def plant(self, j, note):
        """A plant or tree. An entry of several species is made species by species: each with its own lands, map and climate."""
        w = self.w
        codes = [c for c in j['codes'] if c in w.index]
        if len(j['scientific']) < 2 or j.get('grown') or self.by_hand(j['key']): return self.one_plant(j, j['scientific'], codes, j.get('mask'), note)
        part, fits, holding, seen, finds = np.zeros(w.n, np.float32), [], set(), set(), 0
        of_each = self.lands_of_each(j['scientific'], codes)
        if not any(of_each.values()): return self.one_plant(j, j['scientific'], codes, j.get('mask'), note)
        for name, lands in of_each.items():
            if not lands: continue
            p, fit, own, _, held, keep, _ = self.one_plant(j, [name], lands, None, note)
            part = np.maximum(part, p * self.lives(p, fit, own, held, keep, j['unseen']))
            fits.append(fit); holding |= set(held); finds += j['finds']; seen |= set(held) - set(j['unseen'])
        j['finds'], j['unseen'] = finds, sorted(holding - seen)
        note[:] = [f'{len(fits)} species'] + sorted(set(note))
        return part, np.stack([np.min(fits, 0)[:, 0], np.max(fits, 0)[:, 1]], 1), own, w.countries, sorted(holding), .1, w.listed(codes)

    def alone(self, j, note):
        """One species of our own tree mod's list by itself, all that joining it to others needs: its part of the world, its climate, the
        land that climate keeps, the countries that keep a place for it. None for one without land (an island smaller than the cells)."""
        w = self.w
        codes = [c for c in (self.lands_found(j['scientific']) if j['codes'] is None else j['codes']) if c in w.index]
        if not codes: return None
        try: part, fit, _, _, held, keep, _ = self.one_plant(j, j['scientific'], codes, None, note)
        except IndexError: return None
        if not (part > 0).any(): return None
        return dict(part=part.astype(np.float32), fit=fit, lives=np.packbits(self.lives(part, fit, None, held, keep, j['unseen'])),
                    held=np.array(held, int), unseen=np.array(j['unseen'], int), codes=np.array(codes), finds=j['finds'])

    def joined(self, j, note):
        """A placed tree, of the maps of its species (alone): all their land, each where its own climate keeps it, and their climates together."""
        w, each = self.w, []
        for name in j['scientific']:
            with np.load(f"{folder}/species/{slug(species_key(name))}.npz") as z:
                if 'part' in z.files: each.append({k: z[k] for k in z.files})
                else: note.append('without ' + name)
        if not each: return np.zeros(w.n), None, None, w.countries, [], .1, None
        sets = lambda k: [set(e[k].tolist()) for e in each]
        held, unseen = sets('held'), sets('unseen')
        j['codes'], j['finds'] = sorted(set().union(*sets('codes'))), sum(int(e['finds']) for e in each)
        if len(each) == 1: part, j['unseen'] = each[0]['part'], each[0]['unseen'].tolist()
        else:
            part = np.max([e['part'] * np.unpackbits(e['lives'], count=w.n) for e in each], 0)
            j['unseen'] = sorted(set().union(*held) - set().union(*(h - u for h, u in zip(held, unseen))))
            note.append(f'{len(each)} species')
        if j.get('river'): j['banks'] = each[0]['part'] * (w.misfit(np.r_[each[0]['fit'][:2], [[-99., 99.]] * 2]).min(0) < 1)
        fits = np.stack([e['fit'] for e in each])
        return part, np.stack([fits[:, :, 0].min(0), fits[:, :, 1].max(0)], 1), None, w.countries, sorted(set().union(*held)), .1, w.listed(j['codes'])

    def lives(self, part, fit, own, held, keep, unseen):
        """The land a species of several in one entry keeps: its part of the world ends where its own climate does, as far as that gives
        way in its countries, for the entry's limits are as wide as all its species' together."""
        w = self.w
        miss = w.misfit(fit)
        allowed = miss if own is None else np.where(own, miss, RULED_OUT).astype(np.float32)
        here = (miss - w.give_way(allowed, part, w.countries, held, keep, .5, unseen)).min(0) < 1
        return w.flat(ndimage.binary_dilation(w.grid(here) > 0, iterations=2)) > 0

    def lands_of_each(self, names, codes):
        """Which of an entry's countries each of its species lives in: those Kew calls it native to, for its finds are in every park
        of the world (the Korean pine's in Germany). Where Kew doesn't know it, its map or its finds show it. A country left over
        goes to the species living nearest."""
        w, lands, at = self.w, {}, {}
        for name in names:
            cells = self.found([name])[0]
            here = np.zeros(w.n, bool)
            if self.has_map(name, 'tree/'): here |= self.real_map(own_name(name))
            if (cells >= 0).sum() >= ENOUGH_FINDS:
                present = self.evidence(cells, w.listed(codes) * 1.)[1]
                often = cells[cells >= 0]
                often = often[present[often] >= .5]              # not the parks of another continent
                if here.any(): often = often[~self.mapped[often]]  # where its map is complete, the map says
                lived = np.flatnonzero(np.bincount(w.countries[often] + 1, minlength=len(w.codes) + 1)[1:] >= 3)
                here[often[np.isin(w.countries[often], lived)]] = True
            if name in KEW:
                lands[name] = [c for c in codes if c in KEW[name]['native']]
                at[name] = here & w.listed(lands[name]) if lands[name] else here & False
                if not at[name].any() and lands[name]: at[name] = w.listed(lands[name])
            else: at[name], lands[name] = here, [c for c in codes if here[w.countries == w.index[c]].any()]
        away = {n: w.distance(at[n]) for n in names if at[n].any()}
        for c in codes:
            if away and not any(c in l for l in lands.values()):
                m = w.countries == w.index[c]
                if m.any(): lands[min(away, key=lambda n: away[n][m].min())].append(c)
        return lands

    LANDS_FOUND = 3            # squares with finds that make a land one's own: fewer are a garden or two

    def lands_found(self, names):
        """The lands a species without Kew's list was found in."""
        cells = self.found(names)[0]
        counted = np.bincount(self.w.countries[np.unique(cells[cells >= 0])] + 1, minlength=len(self.w.codes) + 1)[1:]
        return [self.w.codes[i] for i in np.flatnonzero(counted >= self.LANDS_FOUND)]

    def brought(self, names, codes):
        """The lands outside the list that Kew says all of these species were brought to by people."""
        if not names or any(n not in KEW for n in names): return []
        return [c for c in set.intersection(*(set(KEW[n]['introduced']) for n in names)) if c in self.w.index and c not in codes]

    def has_map(self, name, key): return own_name(name) in self.maps and not (own_name(name) in PLANTED and key.startswith('tree/'))

    def one_plant(self, j, species, codes, mask, note):
        w = self.w
        names = [own_name(s) for s in species]
        part = w.from_list(codes)
        known = self.by_hand(j['key'])
        real = None
        # grown beyond its wild range by 1318, all over these countries
        whole = next((v['countries'] for v in KNOWN['grown'] if re.fullmatch(v['species'], j['key'])), [])
        if known:
            place = 'boxes' in known[1]                # a small place by hand: neither the list nor finds say it better
            part = (known[0] if place else known[0] & w.listed(codes)) * 1.
            note.append('place by hand' if place else 'natural regions by hand')
        elif mask:
            part, real = self.by_mask(self.tree_mask(mask), codes)
            note.append('real map')
        elif species and all(self.has_map(n, j['key']) for n in species):
            real = np.any([self.real_map(n) for n in names], 0)
            part = np.where(self.mapped, real, np.maximum(self.beyond_map(real, part, codes), real))
            # in a country the map shows it in, the map says where
            planted = [c for c in codes if c in whole or c not in (j.get('native') or codes) and not real[w.countries == w.index[c]].any()]
            if planted: part = np.maximum(part, w.from_list(planted) * np.where(self.shown_in(real) & ~w.listed(whole), 0, 1))
            note.append('real map')
        elif whole: part = np.maximum(part, w.listed(whole))
        # what was found where; finds of a crop or a fruit tree say little of where it was grown in 1318, so there the list decides
        cells, heights = self.found(species)
        if not j.get('grown') and not (known and 'boxes' in known[1]) and (part[cells[cells >= 0]] > 0).sum() >= ENOUGH_FINDS:
            unknown, present = self.evidence(cells, part)
            # unknown land near its finds is as good as found; far from them it is held by the list alone: a third of it, and most
            # of it in a listed country without a single find, where nothing else speaks. Where such a country is well known, the
            # list and the finds disagree, and a third stays
            at = np.zeros(w.n, bool)
            at[cells[cells >= 0]] = part[cells[cells >= 0]] > 0
            silent = ~np.isin(w.countries, np.unique(w.countries[at])) & w.listed(codes)
            kept = np.maximum(np.maximum(present, silent * .3), unknown * np.clip((900 - w.distance(at)) / 600, np.where(silent, .7, .3), 1))
            inside = np.clip(1 - w.distance(w.listed(codes)) / 100, 0, 1)
            with_finds = part * kept if known else np.maximum(part * kept, present * inside)
            part = with_finds if real is None else np.where(self.mapped, part, with_finds)
            note.append('finds')
        # a range runs on over a border of people's making, but not into a land Kew says it was brought to (the cardoons of Belgium)
        brought = self.brought(species, codes) if not j.get('grown') and not known else []
        if brought:
            fade = np.where(w.listed(brought), np.clip(1 - w.distance(w.listed(codes)) / NEAR, 0, 1), 1)
            part = part * (fade if real is None else np.maximum(fade, real))
        parts = [(v, ~w.listed(v['countries']) | (~self.regions(v['without']) if 'without' in v else self.boxes(v['boxes'])))
                 for v in KNOWN['only'] if names_it(v, j)]
        if parts:
            # with `fade` it thins out over so many km from where it stays, so that no country's border or box shows; it stays only
            # where every such entry lets it, or a plain cut off in one country would be reached again from the next
            home = (part >= .5) & np.all([kept for v, kept in parts if 'fade' in v] or [True], 0)
            for v, kept in parts:
                part = part * np.where(kept, 1, np.clip(1 - w.distance(home) / v['fade'], 0, 1) if 'fade' in v else 0)
        for v in KNOWN['shores']:
            if not names_it(v, j): continue
            near_sea = np.clip(2 - self.from_sea() / v['km'], 0, 1)
            part = part * (np.where(w.listed(v['countries']), near_sea, 1) if 'countries' in v else near_sea)
        # a garden or two in a country say no more than its name on the list
        few = np.bincount(w.countries[np.unique(cells[cells >= 0])] + 1, minlength=len(w.codes) + 1)[1:] < 3
        j['unseen'] = [w.index[c] for c in codes if few[w.index[c]]] if not j.get('grown') and len(cells) else []
        own = w.within(j['own']) if any(k in j.get('own', {}) for k in LIMITS) else None
        if 'warmer' in j.get('own', {}):                # RegionalTreeCatalog.Rule.Warmer
            own |= w.within(j['own'] | {'maxWarmMonth': j['own']['warmer']['maxWarmMonth']}) & self.boxes(j['own']['warmer']['envelopes'])
        # (one below the lowest height set by hand is a village or a district, not the tree)
        at_home = (cells >= 0) & (part[np.maximum(cells, 0)] >= .3) & (heights >= j.get('own', {}).get('minElevation', -999))
        j['finds'] = int(at_home.sum())
        telling = j['finds'] >= ENOUGH_FINDS
        if telling: fit = w.measure_finds(cells[at_home], heights[at_home])
        by_hand = any(re.fullmatch(v['species'], j['key']) for v in KNOWN['deserts'])
        # fields go further than the weeds of them that people record, and so does an orchard with its dry limit set by hand
        if not telling or j.get('grown') and (j['field'] or by_hand):
            # lands of a sister species that the same block stands for say nothing of this one's climate
            sister = next((v['countries'] for v in KNOWN['sisters'] if v['species'] == j['key']), [])
            listed = self.by_list(j, [c for c in codes if c not in sister], names, part * ~w.listed(sister) if sister else part, own, known, note)
            fit = np.stack([np.minimum(fit[:, 0], listed[:, 0]), np.maximum(fit[:, 1], listed[:, 1])], 1) if telling else listed
            # the coolest summer it ripens in is set by hand: its lands' lists blur it by their hot plains
            for v in KNOWN['summers']:
                if v['species'] != j['key']: continue
                fit[1, 0] = min(fit[1, 0], j['own']['minWarmMonth'])
                if v.get('spring'): fit[0] = -99, 99    # sown in spring, it never meets the winter
            if by_hand: fit[2, 0] = listed[2, 0]   # by hand, whatever the finds say
        for v in KNOWN['edges']:
            if re.fullmatch(v['species'], j['key']):
                seen = w.measure(part * self.boxes(v['boxes']), 0, own)
                fit = np.stack([np.minimum(fit[:, 0], seen[:, 0]), np.maximum(fit[:, 1], seen[:, 1])], 1)
        if j.get('watered'):
            fit[2:, 0] = -99                            # in water or on its bank, the sky need not bring it
            if telling: fit[1, 1] = max(fit[1, 1], w.climate[1].mean(0)[cells[at_home]].max())     # nor does the hottest summer it was found in stop it
        # the climate the real map itself shows, where it is complete: no limit shuts that out. Such outlines hold cold heights and
        # dry valleys where the species isn't, but hardly a place too rainy for it
        if real is not None and (shown := (real & self.mapped) * 1.).any():
            seen = w.measure(shown, .03, own)
            seen[2:, 1] = w.measure(shown, .003, own)[2:, 1]
            fit = np.stack([np.minimum(fit[:, 0], seen[:, 0]), np.maximum(fit[:, 1], seen[:, 1])], 1)
        # each country it is known from keeps a place for it; where finds speak, those it was found in or is only listed for
        holding = [w.index[c] for c in codes]
        if telling and not j.get('grown'): holding = sorted(set(holding) & (set(w.countries[cells[at_home]].tolist()) | set(j['unseen'])))
        # lands people had taken a tree of ours to by 1318: as far as the climate goes that it has at home, for its finds there are every park's
        for v in KNOWN['carried']:
            if not names_it(v, j): continue
            part = np.where(w.listed(v['countries']) & self.regions(v['regions']), 1, part)
            holding = sorted(set(holding) | {w.index[c] for c in v['countries']})
        return part, fit, own, w.countries, holding, .1, w.listed(codes)

    def by_list(self, j, codes, names, part, own, known, note):
        """The climate of a species that only its list of countries speaks for."""
        w = self.w
        fit = w.measure(part, .03, own)
        fit[2:, 1] = w.measure(part, 0, own)[2:, 1]    # nothing here says it is too wet anywhere: the rainiest coast stays
        prior = None
        if names and all(n in self.eive for n in names):
            all_of = np.stack([warmth(self.eive[n]) for n in names])
            prior = np.stack([all_of[:, :, 0].min(0), all_of[:, :, 1].max(0)], 1)
            note.append('EIVE')
        # a northern limit by hand leaves the rest of a crop's climate to its list
        if (own is None or j.get('grown') and 'minColdMonth' not in j['own']) and not known and sum(c in w.sample for c in codes) >= w.ENOUGH and len(codes) < .9 * len(w.sample): fit = w.both_ways(codes, fit, prior)
        if not j.get('watered') and not known and (dry := self.driest(j['key'], codes)) is not None and dry > fit[2, 0]:
            fit[2, 0] = dry
            fit[2, 1] = max(fit[2, 1], dry + .9)
            note.append('dry limit')
        return fit

    def home_map(self, key): return self.w.flat(np.unpackbits(self.homes[key], count=ROWS * COLS).reshape(ROWS, COLS)) > 0

    def area(self, v):
        """The land an entry of known.json names by any of its boxes, natural regions and countries."""
        at = np.ones(self.w.n, bool)
        if 'boxes' in v: at &= self.boxes(v['boxes'])
        if 'regions' in v: at &= self.regions(v['regions'])
        if 'countries' in v: at &= self.w.listed(v['countries'])
        return at

    def home(self, key, e, note):
        """Where an animal of tools/fauna-packs.json lives, 0..1: by hand, by the lands people kept it in, by its real map (drawn, or in
        squares), or by its finds. A species split off
        another takes its land from that one's map."""
        w = self.w
        place = next((v for v in KNOWN['places'] if re.fullmatch(v['species'], key)), None)
        split = next((v for v in KNOWN['splits'] if v['species'] == key), None)
        if place: part = self.area(place) * 1.; note.append('place by hand')
        elif split and 'finds' not in split: part = (self.area(split) & self.home_map(split['from'])) * 1.; note.append('split off ' + split['from'])
        elif 'envelopes' in e: part = w.from_lands(self.boxes(e['envelopes'])); note.append('boxes by hand')
        elif 'kept' in e: part = w.from_list(e['kept']); note.append('kept by people')
        elif key in self.homes: part = self.home_map(key) * 1.; note.append('real map')
        elif 'squares' in e: part = w.from_map(self.in_squares(self.homes['squares/' + key])); note.append('squares')
        else: part = self.by_finds(e); note.append('finds')
        for v in KNOWN['splits']:
            if v['from'] == key: part = part * ~self.area(v)
        # corrections of a map or of the finds: land it has besides, and land of another species
        if e.get('also'): part = np.maximum(part, self.boxes(e['also']))
        if e.get('alsoRegions'): part = np.maximum(part, self.regions(e['alsoRegions']))
        if e.get('without'): part = part * ~self.boxes(e['without'])
        if e.get('notIn'): part = part * ~w.listed(e['notIn'])
        if e.get('notRegions'): part = part * ~self.regions(e['notRegions'])
        return part

    def by_finds(self, e):
        """An animal's home from its finds alone. Around them it is whole for as far as they commonly lie apart (four times the
        usual step from one to the next) and gone at twice that; in that land it goes by how often it was found where people looked.
        A few finds far from all others are a zoo's, or a museum's that only knew the country."""
        w = self.w
        cells = np.unique(self.found(e['found'])[0])
        cells = cells[cells >= 0]
        if e.get('lands'): cells = cells[w.listed(e['lands'])[cells]]
        if e.get('within'): cells = cells[self.boxes(e['within'])[cells]]
        ball = lambda la, lo: np.c_[np.cos(la) * np.cos(lo), np.cos(la) * np.sin(lo), np.sin(la)] * 6371
        at = ball(np.radians(LAT[w.row[cells]]), np.radians(LON[w.col[cells]]))
        if len(cells) < FEWEST_FINDS: raise ValueError(f'{len(cells)} squares with finds: its place belongs in known.json')
        tree = cKDTree(at)
        reach = float(np.clip(4 * np.median(tree.query(at, 2)[0][:, 1]), 60, 300))
        group = connected_components(tree.sparse_distance_matrix(tree, 1.5 * reach))[1]
        size = np.bincount(group)
        cells = cells[(size >= max(3, .1 * len(cells) if len(cells) < 60 else 3))[group]]
        if len(cells) < FEWEST_FINDS: raise ValueError(f'{len(cells)} squares with finds that lie together: its place belongs in known.json')
        e['home_cells'] = cells
        mark = np.zeros(w.n, bool)
        mark[cells] = True
        near = np.clip(2 - w.distance(mark) / reach, 0, 1)
        unknown, present = self.evidence(cells, near)
        part = np.maximum(near * unknown, present * np.clip(3 - w.distance(mark) / reach, 0, 1))
        # an island or a land across the sea without a find is not its home
        mass = self.mass_of
        part = part * np.isin(mass, np.unique(mass[cells]))
        if e.get('lands'): part = part * np.clip(1 - w.distance(w.listed(e['lands'])) / 100, 0, 1)
        if e.get('within'): part = part * self.boxes(e['within'])
        if e.get('taken'): part = np.maximum(part, w.from_list(e['taken']) * w.listed(e['taken']))
        return part.astype(np.float32)

    @functools.cached_property
    def mass_of(self):
        """Per cell the number of its island or continent."""
        return self.w.flat(ndimage.label(self.w.land, np.ones((3, 3)))[0]).astype(int)

    def pack_animal(self, j, note):
        """An animal of tools/fauna-packs.json: its home, and the climate measured there."""
        w, e = self.w, j['animal']
        part = self.home(j['key'], e, note)
        own = w.within(e) if any(k in e for k in LIMITS) else None
        if not (part > 0).any(): return part, None, own, None, (), .5, part > 0
        fit = w.measure(part, .02, own)
        unseen = np.zeros(w.n, bool) | w.listed(e.get('taken', [])) | self.regions(e.get('alsoRegions', [])) | (self.boxes(e['also']) if e.get('alsoClimate') else False)
        if 'home_cells' in e:
            cells, heights = self.found(e['found'])
            at = np.isin(cells, e['home_cells'])
            if at.sum() >= ENOUGH_FINDS:
                seen = w.measure_finds(cells[at], heights[at])
                fit = np.stack([np.maximum(fit[:, 0], seen[:, 0]), np.minimum(fit[:, 1], seen[:, 1])], 1)
        # land where nobody finds it any more, or few look, speaks for itself
        if unseen.any() and ('home_cells' in e or e.get('alsoClimate')):
            there = w.measure(part * unseen, .02)
            fit = np.stack([np.minimum(fit[:, 0], there[:, 0]), np.maximum(fit[:, 1], there[:, 1])], 1)
        # boxes by hand were not drawn after a climate: only the limits set by hand count
        if 'envelopes' in e: fit = np.array([[-99., 99.]] * 4)
        # the trimming of the outermost takes the wettest coasts and mountains from an animal that minds no rain
        if e.get('anyRain'): fit = fit.copy(); fit[2:, 1] = 99
        # along a river through dry land (the Nile) rain says nothing: the home alone decides
        if e.get('byRivers'): fit = fit.copy(); fit[2:, 0] = -99
        held = w.share(part >= .5)
        return part, fit, own, w.nature, np.flatnonzero(held > .1), .5, part >= .5

    def animal(self, j, note):
        w, e = self.w, j['animal']
        if 'found' in e: return self.pack_animal(j, note)
        now = np.ones(w.n, bool)
        if e.get('mask'): now &= self.squares(e['mask'])
        if e.get('envelopes'): now &= self.boxes(e['envelopes'])
        if e.get('regions'): now &= w.listed(e['regions'])
        if e.get('excludedRegions'): now &= ~w.listed(e['excludedRegions'])
        if e.get('range1318Regions'): now = w.listed(e['range1318Regions'])
        if e.get('added1318Regions'): now |= w.listed(e['added1318Regions'])
        lost = np.zeros(w.n, bool)
        if e.get('lost1318Regions'): lost |= w.listed(e['lost1318Regions'])
        if e.get('lost1318Envelopes'): lost |= self.boxes(e['lost1318Envelopes'])
        if e.get('currentMask'): lost &= ~self.squares(e['currentMask'])
        today = now & ~lost
        left = w.left_by_1318(now, today)
        own = w.within(e) if any(k in e for k in LIMITS) else None
        codes = e.get('range1318Regions') or e.get('regions')
        known = self.by_hand(j['key'])
        if known:
            # its own natural regions in place of the list's borders and boxes, a little way beyond the countries it lives in
            lived = [c for c in codes if c not in e.get('lost1318Regions', [])]
            part = self.near(known[1]['regions'], lived)
            if 'never' in known[1]: part = part * ~w.listed(known[1]['never'])
            if 'box' in known[1]: part = part * self.boxes([known[1]['box']])
            if 'coast' in known[1]: part = part * np.clip(2 - self.from_sea() / known[1]['coast'], 0, 1)
            if e.get('mask'): part = part * w.from_map(self.squares(e['mask']))
            note.append('natural regions by hand')
        elif codes and not e.get('added1318Regions'):
            part = w.from_list([c for c in codes if c in w.index])
            if e.get('envelopes'): part = part * w.from_map(self.boxes(e['envelopes']))
            if e.get('mask') and not e.get('range1318Regions'): part = part * w.from_map(self.squares(e['mask']))
            part = part * np.where(lost & ~left, 0, 1)
            note.append('list')
        else:
            part = w.from_map(left)
            for v in KNOWN['beyond']:
                if re.fullmatch(v['species'], j['key']):      # (`inside`: where the sea is the border, not a step past it)
                    part = np.maximum(part, self.regions(v['regions']) & w.listed(v['countries']) if v.get('inside') else self.near(v['regions'], v['countries']))
            note.append('squares' if e.get('mask') else 'boxes')
        # an island taken out whole stays out, however near the land across the strait (no tigers on Sri Lanka's north coast)
        mass = self.mass_of
        part = part * ~(np.isin(mass, np.unique(mass[lost])) & ~np.isin(mass, np.unique(mass[today])))
        if not (part > 0).any(): part = today * 1.
        fit = w.measure(part, .02, own)
        held = w.share(part >= .5)
        return part, fit, own, w.nature, np.flatnonzero(held > .1), .5, today

    def run(self, j):
        w, note = self.w, []
        part, fit, own, units, names, keep, today = (self.animal if 'animal' in j else self.joined if 'reach' in j else self.plant)(j, note)
        if not (part > 0).any(): return dict(key=j['key'], name=j['name'], empty=True), None
        if j.get('islands'):            # (it stands in for an island's own trees there: the whole island, which its climate keeps)
            island = w.listed(j['islands'])
            part = np.maximum(part, island)
            names = sorted(set(names) | set(np.unique(units[island]).tolist()))
            note.append('stands in on ' + ', '.join(j['islands']))
        def soft(a):
            a = np.clip(w.blur_on_land(a.astype(np.float32), 16), 0, 1)
            a[a < 1 / 30] = 0
            return a
        part = soft(part)
        miss = w.misfit(fit)
        if own is not None: miss[~own] = RULED_OUT
        # a plant's country keeps its place where the plant is, not where a trace of it is
        coarse = self.coarse(w.give_way(miss, part, units, names, keep, 0 if 'animal' in j else .5, j.get('unseen', ())), part)
        for r, c, s in j.get('reach', ()): coarse[r, c] = max(coarse[r, c], s)
        if j.get('islands'):            # (its climate gives way over the whole island and the squares around it, however far that is)
            at = np.flatnonzero(island)
            need = float(np.ceil(miss[:, at].min(0).max() * 4) / 4)
            for r, c in set(zip((w.row[at] // 10).tolist(), (w.col[at] // 10).tolist())):
                for dr in (-1, 0, 1):
                    for dc in (-1, 0, 1):
                        rr, cc = min(max(r + dr, 0), 179), (c + dc) % 360
                        coarse[rr, cc] = max(coarse[rr, cc], need)
        if 'animal' in j and fit[2, 1] >= 0:   # (SpeciesRange.rainInTropicsOnly; how far the limits give way is still measured with all of them)
            miss = w.misfit(fit, w.tropical)
            if own is not None: miss[~own] = RULED_OUT
        for v in KNOWN['apart']:         # (last, when its climate is measured and has given way: no other land of its map moves)
            if re.fullmatch(v['species'], j['key']):
                gone = w.listed(v['countries'])
                if 'without' in v: gone = gone & self.regions(v['without'])
                if 'boxes' in v: gone = gone & self.boxes(v['boxes'])
                part = part * ~gone
                note.append('apart')
        step = ndimage.map_coordinates(np.pad(coarse, ((1, 1), (1, 1)), 'wrap'), np.stack([(90 - LAT[w.row]) + .5, (LON[w.col] + 180) + .5]), order=1, mode='nearest')
        climate = np.clip(1 - np.maximum(miss - step, 0), 0, 1).mean(0)
        # a tree of the floods keeps its own rivers through dry land, where rain says nothing (the Nile above Cairo); its climate still ends it off the water
        if 'banks' in j: part = np.where(climate > 0, part, np.maximum(part, soft(j['banks'])))
        if 'animal' in j and any(re.fullmatch(v['species'], j['key']) for v in KNOWN['drinkers']):
            part = part * self.water
            note.append('water')
        return self.numbers(j, note, fit, part, climate, today), dict(part=np.round(part * 255).astype(np.uint8), climate=np.round(climate * 255).astype(np.uint8), step=coarse, fit=fit)

    def coarse(self, step, part):
        """How far the limits give way, on a one degree grid in quarter steps: it varies over hundreds of kilometres."""
        w = self.w
        here = (part > 0).astype(np.float32)
        if not step.any(): return np.zeros((180, 360), np.float32)
        mean = lambda a: w.grid(a).reshape(180, 10, 360, 10).mean((1, 3))
        a, b = mean(step * here), mean(here)
        at = ndimage.distance_transform_edt(b <= 0, return_distances=False, return_indices=True)
        return (np.ceil(np.clip((a / np.maximum(b, 1e-6))[at[0], at[1]], 0, 3.75) * 4) / 4).astype(np.float32)

    def numbers(self, j, note, fit, part, climate, today):
        w, final = self.w, part * climate
        km2 = lambda a: round(float((w.area * a).sum()) / 1e6, 4)
        core = part >= .5
        d = dict(key=j['key'], name=j['name'], note=note, fit=[[round(float(x), 2) for x in r] for r in fit], today=km2(today), part=km2(part), final=km2(final),
                 held=round(float((w.area * (core & (climate >= .5))).sum() / max(1, (w.area * core).sum())), 3), outside=round(float((w.area * final * ~today).sum() / max(1, (w.area * final).sum())), 3))
        if 'codes' in j:
            d['finds'] = j['finds']
            lands = {c: w.countries == w.index[c] for c in j['codes'] if c in w.index}
            d['lands'] = sum(int(m.sum() >= 9) for m in lands.values())
            d['lost'] = [c for c, m in lands.items() if m.sum() >= 9 and final[m].max() < .25]
        return d


def main():
    global OURS
    p = argparse.ArgumentParser()
    p.add_argument('grid'); p.add_argument('sources'); p.add_argument('out'); p.add_argument('--only'); p.add_argument('--workers', type=int, default=3)
    p.add_argument('--trees', action='store_true', help="the trees of our own tree mod: every species of their list by itself (<out>/species), then the placed trees joined of them")
    p.add_argument('--bushes', action='store_true', help='the same for its bushes (own-bushes.json)')
    a = p.parse_args()
    if a.bushes: a.trees, OURS = True, 'bush'
    os.makedirs(a.out + '/species' if a.trees else a.out, exist_ok=True)
    wanted = lambda j: not a.only or re.search(a.only, j['key'])
    def is_from(path, j): return os.path.exists(path) and json.load(open(path)).get('from') == j['from']
    if a.trees:
        single, trees = list(own_species()), list(own_trees())
        from lone import unknown                 # (it reads this module's lists when run by itself)
        if far := unknown(World(a.grid, a.sources), {j['name']: KEW[j['name']]['native'] for j in single if j['name'] in KEW}, KNOWN['lone']):
            raise SystemExit('a mistake of the list, or for "lone" of known.json: ' + '; '.join(f'{n} in {c}' for n, c in far))
        for j in single: j['from'] = made_from(j, said_of(j))
        stamp = {j['name']: j['from'] for j in single}
        for j in trees: j['from'] = made_from(j, [stamp[n] for n in j['scientific']])
        needed = {n for j in trees if wanted(j) for n in j['scientific']}
        # (the map of a species or tree no longer listed stays: it may come back, and nothing reads it till then)
        stages = [(one_alone, [j for j in single if (not a.only or j['name'] in needed) and not is_from(f"{a.out}/species/{j['file']}.json", j)]),
                  (one, [j for j in trees if wanted(j) and not is_from(f"{a.out}/{slug(j['key'])}.json", j)])]
    else: stages = [(one, [j for j in species() if wanted(j) and not os.path.exists(f"{a.out}/{slug(j['key'])}.json")])]
    print(' and '.join(str(len(jobs)) for _, jobs in stages), 'to make', flush=True)
    failed = 0
    with Pool(min(a.workers, max(1, *(len(jobs) for _, jobs in stages))), start, (a.grid, a.sources, a.out, OURS)) as pool:
        for make, jobs in stages:
            for n, d in enumerate(pool.imap_unordered(make, jobs), 1):
                failed += 'error' in d
                if a.only or 'error' in d or n % 50 == 0: print(n, json.dumps(d), flush=True)
            if failed: raise SystemExit(f'{failed} failed')


def start(grid, sources, out, ours):
    global bake, folder, OURS
    OURS = ours
    bake, folder = Bake(grid, sources), out


def keep(path, d, planes, j, t):
    """Writes a map and its numbers, those last: a map cut off while it was written has none and is made again."""
    if planes: np.savez_compressed(path + '.npz', **planes)
    d['seconds'] = round(time.time() - t, 1)
    if 'from' in j: d['from'] = j['from']
    text = json.dumps(d)
    with open(path + '.json', 'w') as f: f.write(text)
    return d


def one(j):
    t = time.time()
    try: d, planes = bake.run(j)
    except Exception: return dict(key=j['key'], error=traceback.format_exc()[-900:])
    return keep(f"{folder}/{slug(j['key'])}", d, planes, j, t)


def one_alone(j):
    t, note = time.time(), []
    try: got = bake.alone(j, note)
    except Exception: return dict(key=j['key'], error=traceback.format_exc()[-900:])
    d = dict(key=j['key'], name=j['name'], note=note) | ({'finds': got['finds'], 'lands': len(got['codes'])} if got else {'empty': True})
    return keep(f"{folder}/species/{j['file']}", d, got or dict(none=np.zeros(1)), j, t)


if __name__ == '__main__': main()