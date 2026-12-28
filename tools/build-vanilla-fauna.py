"""Natural ranges for vanilla Vintage Story land animals (decision 0031): assets/earth/config/fauna-vanilla.json.

Each vanilla animal type (entity code family + type, e.g. bear-polar, deer-chital, hyena-spotted) maps to the wild species it
depicts; its range is that species' PHYLACINE v1.2.1 present-natural raster (CC0, the same source and packing as
fauna-species.json, tools/build-fauna-catalog.py). Domestic goat breeds take the wild goat's (Capra aegagrus), the mouflon
Ovis orientalis'. Chickens are red junglefowl, which PHYLACINE (mammals only) lacks: a box over their native range.
Butterflies are not mapped. Earth then keeps natural spawns of these animals inside their ranges in worlds with real-altitude
ecology (EarthWorldGen's vanilla spawn guard).

Version 2 (decision 0054) adds each entry's 1318 range from tools/fauna-1318.json, used in worlds placed as around 1318: regions
the species had lost by then ("taxa" keyed game:family-type), and for domestic animals, which went feral when people
disappeared, the regions where people kept them ("vanilla": range1318Regions replaces the natural range, added1318Regions
extends it). Entries with losses also carry their PHYLACINE current raster ("currentMask"): the losses never remove today's
range. A loss that takes none of it needs no such raster; its "noCurrentRaster" says why. The tur ("goat-turdag") is the East Caucasian tur, Capra cylindricornis, not the wild goat.

Version 4 (EA-0346): each entry whose whereabouts Earth decides alone carries a "habitat" (HABITAT below) and a "climate", the
yearly mean temperature (°C) and rain (0..255) at the ground that its 1318 range really has, trimmed at both ends (TRIM). The
climate is measured by Earth's own code into tools/fauna-climate.json, so after a change of a range or of the climate data:

    .venv/Scripts/python -I tools/build-vanilla-fauna.py
    dotnet run -c Release --project tests/RegionalFaunaTests -- . --vanilla-climate
    .venv/Scripts/python -I tools/build-vanilla-fauna.py

Offline by default; --fetch downloads missing rasters from the pinned v1.2.1 tag into the range cache.

    .venv/Scripts/python -I tools/build-vanilla-fauna.py [--range-cache DIR] [--fetch]
"""
import argparse, base64, hashlib, json, sys, urllib.request
from pathlib import Path

import numpy as np
import tifffile

sys.path.insert(0, str(Path(__file__).resolve().parent))      # (python -I leaves it out)
import animals

ROOT = Path(__file__).resolve().parents[1]
ap = argparse.ArgumentParser()
ap.add_argument('--range-cache', type=Path, default=ROOT / 'docs/research/regional-fauna-2026-09-29/ranges')
ap.add_argument('--current-cache', type=Path, default=ROOT / 'docs/research/regional-fauna-2026-09-29/ranges-current')
ap.add_argument('--climate', type=Path, default=ROOT / 'tools/fauna-climate.json')
ap.add_argument('--fetch', action='store_true')
args = ap.parse_args()
BASE = 'https://raw.githubusercontent.com/MegaPast2Future/PHYLACINE_1.2/v1.2.1/'

# family -> type -> PHYLACINE binomial (file name)
TAXA = {
    'bear': {'black': 'Ursus_americanus', 'brown': 'Ursus_arctos', 'sun': 'Helarctos_malayanus', 'panda': 'Ailuropoda_melanoleuca',
             'polar': 'Ursus_maritimus'},
    'fox': {'red': 'Vulpes_vulpes', 'arctic': 'Vulpes_lagopus'},
    'hare': {'arctic': 'Lepus_arcticus', 'cape': 'Lepus_capensis', 'european': 'Lepus_europaeus', 'indian': 'Lepus_nigricollis',
             'jackblack': 'Lepus_californicus', 'scrub': 'Lepus_saxatilis'},
    'deer': {'whitetail': 'Odocoileus_virginianus', 'redbrocket': 'Mazama_americana', 'marsh': 'Blastocerus_dichotomus',
             'caribou': 'Rangifer_tarandus', 'water': 'Hydropotes_inermis', 'pudu': 'Pudu_puda', 'elk': 'Cervus_canadensis',
             'taruca': 'Hippocamelus_antisensis', 'chital': 'Axis_axis', 'guemal': 'Hippocamelus_bisulcus',
             'pampas': 'Ozotoceros_bezoarticus', 'fallow': 'Dama_dama', 'moose': 'Alces_alces'},
    'gazelle': {'thomson': 'Eudorcas_thomsonii'},
    'goat': {'ibexalp': 'Capra_ibex', 'ibexnub': 'Capra_nubiana', 'markhor': 'Capra_falconeri', 'mountain': 'Oreamnos_americanus',
             'muskox': 'Ovibos_moschatus', 'takingold': 'Budorcas_taxicolor', 'angora': 'Capra_aegagrus', 'nubian': 'Capra_aegagrus',
             'sirohi': 'Capra_aegagrus', 'turdag': 'Capra_cylindricornis', 'valais': 'Capra_aegagrus'},
    'pig': {'eurasian': 'Sus_scrofa', 'redriver': 'Potamochoerus_porcus', 'warthog': 'Phacochoerus_africanus'},
    'sheep': {'bighorn': 'Ovis_canadensis', 'mouflon': 'Ovis_orientalis'},
    'hyena': {'spotted': 'Crocuta_crocuta', 'striped': 'Hyaena_hyaena'},
    'raccoon': {'common': 'Procyon_lotor'},
    'wolf': {'eurasian': 'Canis_lupus'},
    'cat': {'lion': 'Panthera_leo', 'leopard': 'Panthera_pardus', 'leopardsnow': 'Panthera_uncia', 'tiger': 'Panthera_tigris',
            'jaguar': 'Panthera_onca', 'cheetah': 'Acinonyx_jubatus', 'puma': 'Puma_concolor'},
}
# Wild ranges as boxes (west, south, east, north), for the natural profile only: domestic animals live by their 1318 regions
# (tools/fauna-1318.json), and PHYLACINE's horses and camels are not in the range cache.
BOXES = {
    'horse-light': ('Equus ferus (wild horse; box over the Eurasian steppe)', [[22.0, 44.0, 120.0, 54.0]]),
    'camel-dromedary': ('Camelus dromedarius (box over Arabia, its wild home)', [[34.0, 12.0, 60.0, 32.0]]),
}
# Animals in a pack, fewest and most, where the game's herd is too small (EA-0385, the author, 16 December 2026): spotted hyenas,
# one to three in the game, live in clans of eight to eighty and go about in parts of them. As many hyenas in all, in fewer packs.
PACK = {'hyena-spotted': [4, 8]}

# The country each animal keeps to (AnimalHabitat: what counts as forest and cover is in AnimalPlace): forest; edge, forest and
# open land with trees or shrubs; open land; any. From general knowledge of the species, one reason each; the game's own forest
# limits left whole lands empty (its wolf wants dense forest, so the steppe had none).
HABITAT = {
    'bear-black': ('forest', 'woodland bear, climbs to escape'),
    'bear-brown': ('any', 'taiga and broadleaf forest, but also Tibet\'s grassland and the barren grounds'),
    'bear-sun': ('forest', 'tropical forest, feeds and rests in trees'),
    'bear-panda': ('forest', 'mountain forest with bamboo'),
    'bear-polar': ('open', 'sea ice and bare coast'),
    'fox-red': ('any', 'forest, farmland, steppe, tundra and desert edge'),
    'fox-arctic': ('open', 'tundra'),
    'hare-arctic': ('open', 'tundra and bare rock'),
    'hare-cape': ('open', 'dry grassland and semi-desert'),
    'hare-european': ('open', 'steppe animal; grass and fields, meadows within forest country'),
    'hare-indian': ('open', 'grassland, scrub and fields'),
    'hare-jackblack': ('open', 'prairie and desert scrub'),
    'hare-scrub': ('edge', 'savanna with bushes to lie under'),
    'deer-whitetail': ('edge', 'browses at forest edges, along wooded rivers'),
    'deer-redbrocket': ('forest', 'rain forest undergrowth'),
    'deer-marsh': ('open', 'flooded grassland and reeds'),
    'deer-caribou': ('any', 'tundra in summer, taiga in winter'),
    'deer-water': ('open', 'reeds and tall grass by rivers and coasts'),
    'deer-pudu': ('forest', 'dense temperate rain forest'),
    'deer-elk': ('any', 'open woodland, meadows, prairie and mountain steppe'),
    'deer-taruca': ('open', 'puna grassland and rock above the trees'),
    'deer-chital': ('edge', 'grazes in glades and open woodland, shade near by'),
    'deer-guemal': ('edge', 'Patagonian scrub, rock and southern beech'),
    'deer-pampas': ('open', 'pampas and campos grassland'),
    'deer-fallow': ('edge', 'open woodland and parkland'),
    'deer-moose': ('forest', 'taiga with young growth and wet ground'),
    'gazelle-thomson': ('open', 'short-grass plains'),
    'goat-ibexalp': ('open', 'alpine meadow and cliffs above the trees'),
    'goat-ibexnub': ('open', 'desert mountains'),
    'goat-markhor': ('any', 'cliffs in open oak, pine and scrub'),
    'goat-mountain': ('open', 'cliffs and alpine meadow above the trees'),
    'goat-muskox': ('open', 'tundra'),
    'goat-takingold': ('any', 'bamboo forest in winter, alpine meadow in summer'),
    'goat-angora': ('any', 'kept goats gone wild browse anywhere'),
    'goat-nubian': ('open', 'goat of semi-desert and savanna; kept goats went wild there, not in the rain forest'),
    'goat-sirohi': ('any', 'kept goats gone wild browse anywhere'),
    'goat-turdag': ('open', 'Caucasus meadow and cliffs above the trees'),
    'goat-valais': ('any', 'kept goats gone wild browse anywhere'),
    'pig-eurasian': ('edge', 'forest and thickets, out to fields and reeds at night'),
    'pig-redriver': ('forest', 'rain forest and gallery forest'),
    'pig-warthog': ('open', 'savanna, grazes'),
    'sheep-bighorn': ('open', 'mountain grassland and desert slopes'),
    'sheep-mouflon': ('open', 'grassy hills; kept sheep gone wild graze'),
    'hyena-spotted': ('open', 'savanna and open woodland'),
    'hyena-striped': ('open', 'dry grassland, scrub and stony semi-desert; keeps out of forest'),
    'raccoon-common': ('edge', 'wooded rivers and swamps, out to farmland'),
    'wolf-eurasian': ('any', 'forest, steppe, tundra and mountains: wherever there is prey'),
    'cat-lion': ('open', 'savanna and open plains'),
    'cat-leopard': ('any', 'rain forest to desert mountains'),
    'cat-leopardsnow': ('open', 'mountain steppe and cliffs above the trees'),
    'cat-tiger': ('edge', 'stalks from cover: forest, tall grass, riverside thickets'),
    'cat-jaguar': ('edge', 'forest, flooded savanna and wooded rivers'),
    'cat-cheetah': ('open', 'runs its prey down on plains and desert edges'),
    'cat-puma': ('any', 'mountains, forest, scrub and pampas: wherever there are deer or guanacos'),
    'horse-light': ('open', 'steppe and grassland'),
    'camel-dromedary': ('open', 'desert and dry steppe'),
}
# The share of a range's land left out at each end of its temperatures and of its rain. PHYLACINE's cells are 96 km wide and reach
# over mountain tops, deserts and seas of sand the animal never lived on. A hundredth at each of the four ends takes such corners
# off and at most 4 % of the range with them; at 0.025 the wolf lost the wet coasts of Norway and British Columbia.
TRIM = 0.01
# Animals of cliffs and meadows above the trees: the same cells hold the plain at the mountains' foot too, between a tenth (snow
# leopard) and over half (Alpine ibex) of the range below 1,000 m, a third on average. So much is left out at the warm end, or the
# ibex stands in the Po plain and the taruca in the Amazon's.
MOUNTAIN = {'goat-ibexalp', 'goat-turdag', 'goat-markhor', 'goat-mountain', 'goat-takingold', 'deer-taruca', 'cat-leopardsnow'}
TRIM_FOOTHILLS = 0.3
# Stock gone wild: its 1318 range is the countries where people kept it, not a raster, and they reach over land where no herd
# lives without people. So two floors besides the trim: the driest is the limit of hyper-arid land (aridity index 0.05, 15 on the
# game's rain scale: the inner Sahara, the Empty Quarter), the coldest a yearly mean of -8 °C, about that of the herders' coldest
# land in northern Mongolia (Taymyr and Evenkia lie below it). The camel needs neither.
FERAL = {'goat-angora', 'goat-nubian', 'goat-sirohi', 'goat-valais', 'sheep-mouflon', 'horse-light'}
FERAL_COLDEST, FERAL_DRIEST = -8, 15
# red junglefowl: India and the Himalayan foothills to southern China and Indonesia (west, south, east, north)
CHICKEN = [[68.0, -11.0, 125.0, 31.0]]


def fetch(name):
    target = args.range_cache / (name + '.tif')
    if not target.exists():
        if not args.fetch: raise SystemExit(f'missing {target}; rerun with --fetch')
        target.parent.mkdir(parents=True, exist_ok=True)
        with urllib.request.urlopen(BASE + 'Data/Ranges/Present_natural/' + name + '.tif', timeout=90) as r: target.write_bytes(r.read())
    return target


def packed(path):
    a = tifffile.imread(path)
    assert a.shape == (142, 360), path
    return base64.b64encode(np.packbits((a == 1).ravel(), bitorder='little')).decode(), int((a == 1).sum())


f1318 = json.loads((ROOT / 'tools/fauna-1318.json').read_text(encoding='utf-8'))
lost = {k[5:]: t for t in f1318['taxa'].values() for k in t['keys'] if k.startswith('game:')}
domestic = f1318['vanilla']
FIELDS = ('range1318Regions', 'added1318Regions', 'lost1318Regions', 'lost1318Envelopes')


def add1318(entry, key):
    t = lost.get(key)
    if t:
        if t.get('lost1318Regions'): entry['lost1318Regions'] = sorted(t['lost1318Regions'])
        if t.get('lost1318Envelopes'): entry['lost1318Envelopes'] = t['lost1318Envelopes']
        if ('lost1318Regions' in entry or 'lost1318Envelopes' in entry) and 'mask' in entry and 'noCurrentRaster' not in t:
            name = entry['taxon'].replace(' ', '_')
            cur = args.current_cache / (name + '.tif')
            if not cur.exists():
                if not args.fetch: raise SystemExit(f'missing {cur}; rerun with --fetch')
                cur.parent.mkdir(parents=True, exist_ok=True)
                with urllib.request.urlopen(BASE + 'Data/Ranges/Current/' + name + '.tif', timeout=90) as r: cur.write_bytes(r.read())
            entry['currentMask'] = packed(cur)[0]
            shas['current/' + name + '.tif'] = hashlib.sha256(cur.read_bytes()).hexdigest()
    d = domestic.get(key)
    if d:
        for f in FIELDS:
            if d.get(f): entry[f] = sorted(set(entry.get(f, []) + d[f])) if f.endswith('Regions') else d[f]
    return entry


entries, shas = [], {}
for family, types in TAXA.items():
    for t, name in types.items():
        path = fetch(name)
        mask, cells = packed(path)
        if cells == 0: raise SystemExit(f'{name}: empty range')
        shas[name + '.tif'] = hashlib.sha256(path.read_bytes()).hexdigest()
        entries.append(add1318({'family': family, 'type': t, 'taxon': name.replace('_', ' '), 'mask': mask}, family + '-' + t))
        print(f'{family}-{t}: {name} ({cells} cells)')
for key, (taxon, boxes) in BOXES.items():
    family, t = key.split('-')
    entries.append(add1318({'family': family, 'type': t, 'taxon': taxon, 'envelopes': boxes}, key))
# "Chickens everywhere" (decision 0054): every region people could keep them in, so not Antarctica.
entries.append(add1318({'family': 'chicken', 'taxon': 'Gallus gallus (red junglefowl; box, not in PHYLACINE)', 'envelopes': CHICKEN, 'everywhereExcludedRegions': ['ANT']}, 'chicken'))
# Ranges proposal, step 2: butterflies have a range (every region but Antarctica, through Earth's region index), and every
# entry carries its altitude limit as data: the warmest month at the spawn's real elevation must reach "minWarmMonth" (°C):
# goats (wild goats, ibex, tur, muskox and the breeds gone feral) on any ground with a thawing summer (0: not on ice caps or
# the highest summits), animals of alpine meadows and fell-fields up to the snow line (0.5), the rest up to the tree line (6).
entries.append({'family': 'butterfly', 'taxon': 'Lepidoptera (butterflies and moths occur on every continent but Antarctica)', 'excludedRegions': ['ANT']})
ALPINE = {'sheep', 'hare', 'fox', 'wolf', 'bear', 'butterfly', 'cat-leopardsnow', 'cat-puma', 'deer-caribou', 'deer-taruca', 'deer-guemal'}


def key_of(e): return e['family'] + ('-' + e['type'] if 'type' in e else '')


def trimmed(bins, low, step, high=TRIM):
    """The values between which the land lies but for TRIM at the low end and `high` at the other, out to the edges of the bins
    they fall in."""
    total, seen, lowest = sum(w for _, w in bins), 0, None
    for b, w in bins:
        seen += w
        if lowest is None and seen > TRIM * total: lowest = low + b * step
        if seen >= (1 - high) * total: return [lowest, low + (b + 1) * step]


measured = args.climate.exists() and json.loads(args.climate.read_text(encoding='utf-8'))
unmeasured = []
for e in entries:
    key = key_of(e)
    e['minWarmMonth'] = 0 if e['family'] == 'goat' else 0.5 if e['family'] in ALPINE or key in ALPINE else 6
    if key not in HABITAT: continue
    m = measured and measured['entries'].get(key)
    if not m: unmeasured.append(key); continue
    e['climate'] = {'temp': trimmed(m['temp'], measured['tempMin'], measured['tempStep'], TRIM_FOOTHILLS if key in MOUNTAIN else TRIM), 'rain': trimmed(m['rain'], 0, measured['rainStep'])}
    e['climate']['rain'][1] = min(e['climate']['rain'][1], 255)   # (the last bin's edge lies past the scale)
    if key in FERAL:
        e['climate']['temp'][0] = max(e['climate']['temp'][0], FERAL_COLDEST)
        e['climate']['rain'][0] = max(e['climate']['rain'][0], FERAL_DRIEST)
    e['habitat'] = HABITAT[key][0]
    if key in PACK: e['pack'] = PACK[key]
    print(f"{key}: {e['climate']['temp']} °C, rain {e['climate']['rain']}, {e['habitat']}")
known = {key_of(e) for e in entries}
if known - set(HABITAT) != {'chicken', 'butterfly'}: raise SystemExit('no habitat for ' + ', '.join(known - set(HABITAT)))
missing = [k for k in list(lost) + list(domestic) if k not in known]
if missing: raise SystemExit('fauna-1318.json: no vanilla entry for ' + ', '.join(missing))
entries = animals.named(entries)
out = {'version': 4, 'source': 'PHYLACINE v1.2.1 present-natural ranges (CC0 1.0): ' + BASE + 'Data/Ranges/Present_natural/{name}.tif',
       'sha256': shas, 'entries': entries}
target = ROOT / 'assets/earth/config/fauna-vanilla.json'
target.write_text(json.dumps(out, separators=(',', ':'), ensure_ascii=False) + '\n', encoding='utf-8', newline='\r\n')
print(f'{target}: {len(entries)} entries, {target.stat().st_size} bytes')
if unmeasured: print('NOT FINISHED, no climate measured for ' + ', '.join(unmeasured) + ': run the measurement, then this again')
