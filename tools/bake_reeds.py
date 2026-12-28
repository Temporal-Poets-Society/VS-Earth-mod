"""Where each kind of the game's reeds lives: assets/earth/config/reeds.json (src/Reeds, decision 0136).

The botanical countries are those Kew's World Checklist (WCVP, CC BY) calls the plants below native to, fetched as tools/ranges/kew.py
does it; only plant names are sent. The checklist has gaps: 'also' adds the countries where GBIF has a plant's finds and the checklist does
not call it introduced (23 December 2026). The limits of warmth are set here, each with its reason.

  python tools/bake_reeds.py [--lands <file>]

--lands keeps the fetched lists in a file, and takes from it those already there.
"""
import argparse, json, sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / 'assets/earth/config/reeds.json'

KINDS = [
    dict(name='Cattail and common reed', block='game:tallplant-coopersreed-',
         plants=['Typha latifolia', 'Typha angustifolia', 'Typha domingensis', 'Typha orientalis', 'Typha capensis', 'Typha laxmannii',
                 'Phragmites australis', 'Phragmites karka', 'Phragmites mauritianus'],
         also=['BZE', 'BZL', 'BZS', 'MAG', 'CPV', 'EQG'], alsoReason='GBIF: 290, 176 and 156 finds of cattail in Brazil\'s north-east, south-east and south, 11 in Magadan, '
                'reed and cattail 55 in the Caprivi Strip, reed 4 in Equatorial Guinea',
         minWarmMonth=13, orMinMean=6,
         reason='both reach Lapland, Fairbanks and Yakutsk, where winters are the hardest there are and July has 13 to 19 C, and stop short of the '
                'tundra; under the equator they stand on high lakes that no month warms so far'),
    dict(name='Papyrus and giant papyrus', block='game:tallplant-papyrus-', plants=['Cyperus papyrus', 'Cyperus giganteus'],
         also=['BZS', 'CMN'], alsoReason='GBIF: 35 finds of giant papyrus in southern Brazil, 12 of papyrus in Cameroon',
         minColdMonth=9, reason='frost kills it: it stands in the Hula valley (January about 11 C) and in the Nile delta, not north of them'),
    dict(name='Bulrushes (tule)', block='game:tallplant-tule-',
         plants=['Schoenoplectus acutus', 'Schoenoplectus californicus', 'Schoenoplectus lacustris', 'Schoenoplectus tabernaemontani',
                 'Schoenoplectus litoralis', 'Schoenoplectus triqueter', 'Schoenoplectus americanus', 'Schoenoplectus pungens',
                 'Schoenoplectus scirpoides', 'Schoenoplectiella corymbosa'],
         also=['BZE', 'BZL'], alsoReason='GBIF: 9 finds of the totora in Brazil\'s north-east, 5 of bulrushes in its south-east',
         minWarmMonth=13, orMinMean=6,
         reason='as the cattail: to Lapland and the Mackenzie; and the totora of Lake Titicaca, with a yearly mean of 8 C and no warm month'),
    dict(name='Sedges', block='game:tallplant-brownsedge-',
         plants=['Carex aquatilis', 'Carex rostrata', 'Carex riparia', 'Carex acutiformis', 'Carex disticha', 'Carex appressa', 'Carex lacustris',
                 'Carex stricta', 'Carex vesicaria', 'Carex lasiocarpa', 'Carex acuta', 'Carex dispalata', 'Carex appendiculata', 'Carex schmidtii',
                 'Carex pseudocyperus', 'Carex darwinii', 'Carex chordorrhiza', 'Carex saxatilis', 'Carex emoryi', 'Carex lurida', 'Carex secta',
                 'Cyperus articulatus', 'Cyperus digitatus', 'Cyperus alopecuroides', 'Cyperus longus', 'Cyperus laevigatus',
                 'Cyperus polystachyos', 'Cyperus eragrostis'],
         also=['CHQ'], alsoReason='GBIF: 2,556 finds of sedges on the plateau of Qinghai, whose wet meadows are made of them',
         minWarmMonth=4, reason='water sedge lines the ponds of the tundra to Ellesmere Island, where July has 4 to 6 C'),
]

p = argparse.ArgumentParser()
p.add_argument('--lands', type=Path)
args = p.parse_args()
lands = json.loads(args.lands.read_text(encoding='utf-8')) if args.lands and args.lands.exists() else {}
missing = [n for k in KINDS for n in k['plants'] if n not in lands]
if missing:
    sys.dont_write_bytecode = True
    sys.path.insert(0, str(ROOT / 'tools/ranges'))
    from kew import lands as fetch
    with ThreadPoolExecutor(4) as pool: lands.update((n, l) for n, l in pool.map(fetch, missing) if l)
    if args.lands: args.lands.write_text(json.dumps(lands, indent=0), encoding='utf-8')
if missing := [n for k in KINDS for n in k['plants'] if n not in lands]: raise SystemExit('ERROR: not in the checklist: ' + ', '.join(missing))

known = {r['code'] for r in json.loads((ROOT / 'assets/earth/config/treeregions.json').read_text(encoding='utf-8'))['regions']}
text = []
for k in KINDS:
    checklist = set().union(*(lands[n]['native'] for n in k['plants'])) & known
    if not known.issuperset(k['also']) or checklist & set(k['also']): raise SystemExit('ERROR: also of ' + k['name'] + ': ' + ', '.join(sorted(set(k['also']) & checklist or k['also'])))
    regions = sorted(checklist | set(k['also']))
    print(k['name'], len(regions), 'of', len(known), 'botanical countries')
    text.append(json.dumps(dict(k, regions=regions), ensure_ascii=False))
OUT.write_text('{"version": 1, "source": "WCVP (Royal Botanic Gardens Kew, CC BY), native lands; tools/bake_reeds.py",\n "kinds": [\n  '
               + ',\n  '.join(text) + '\n]}\n', encoding='utf-8', newline='\n')
