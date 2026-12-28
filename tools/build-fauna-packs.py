"""Puts the animals of tools/fauna-packs.json into assets/earth/config/fauna-species.json, in place of what it had of these packs.
build-fauna-catalog.py, which writes the other packs' animals, ends with the same step (add)."""
import json, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent))
import animals
ROOT = Path(__file__).resolve().parents[1]
FILE = ROOT/'assets/earth/config/fauna-species.json'
# what a species' entry in a catalogue says of it, and not of the mod
FACTS = ('taxon', 'extinct', 'water', 'apart', 'regions', 'excludedRegions', 'envelopes', 'minElevation', 'maxElevation', 'maxDepth', 'period', 'quarantined', 'note',
         'mask', 'currentMask', 'lost1318Regions', 'lost1318Envelopes', 'evidence1318', 'evidence')
SOURCES = {'place': 'Place set by hand (tools/ranges/known.json): ', 'map': 'GARD 1.7 range map (CC0)', 'squares': 'PHYLACINE 1.2.1 present-natural range (CC0)', 'kept': 'Where people kept it around 1318',
           'envelopes': 'Set by hand', 'finds': 'GBIF finds under CC0 and CC BY, home drawn around them'}


def add(catalogue):
    packs = json.loads((ROOT/'tools/fauna-packs.json').read_text(encoding='utf-8'))
    known = json.loads((ROOT/'tools/ranges/known.json').read_text(encoding='utf-8'))
    by_hand = {v['species']: v['why'] for v in known['places'] + known['splits'] if v['species'].startswith('animal/') and 'finds' not in v}
    ours = {p['id'] for p in packs['providers']}
    catalogue['providers'] = [p for p in catalogue['providers'] if p['id'] not in ours] + packs['providers']
    animals.check_providers(p['id'] for p in catalogue['providers'])
    catalogue['entries'] = [e for e in catalogue['entries'] if e['provider'] not in ours]
    catalogue['entries'] = animals.named(catalogue['entries'])
    facts = {e['species']: e for e in packs['species']}
    # a species the game or another mod brings already is known
    vanilla = json.loads((ROOT/'assets/earth/config/fauna-vanilla.json').read_text(encoding='utf-8-sig'))['entries']
    elsewhere = {e['species']: e for e in catalogue['entries'] + vanilla if 'species' in e}
    for provider, code, species in [(p['id'], c, s) for p in packs['providers'] for c, s in animals.of(p['id']).items()]:
        if species not in facts:
            e = {'extinct': False, 'water': 'land', 'evidence': 'As the game\'s own animal of its species (fauna-vanilla.json)'} | elsewhere[species]
            own = {k: e[k] for k in FACTS if k in e}
            # (its lands as around 1318 in the game's catalogue are lists of what it lost and won besides; a mod's animal has the outcome)
            if 'range1318Regions' in e: own = {k: own[k] for k in ('taxon', 'extinct', 'water', 'evidence')} | {'regions': e['range1318Regions']}
            catalogue['entries'].append({'provider': provider, 'tokens': code.split('-')} | own)
            continue
        e = facts[species]
        why = by_hand.get('animal/' + species)
        source = SOURCES['place'] + why if why else SOURCES[next((k for k in ('squares', 'kept', 'envelopes') if k in e), 'map' if 'maps' in e else 'finds')] + (': ' + e['why'] if 'why' in e else '')
        catalogue['entries'].append({'provider': provider, 'taxon': e['taxon'], 'tokens': code.split('-'), 'extinct': e.get('extinct', False), 'water': e.get('water', 'land'),
            **{k: e[k] for k in FACTS[3:] if k in e}, 'evidence': source})
    catalogue['entries'] = animals.named(catalogue['entries'])
    return catalogue


if __name__ == '__main__':
    made = add(json.loads(FILE.read_text(encoding='utf-8')))
    FILE.write_text(json.dumps(made, separators=(',', ':'), ensure_ascii=False) + '\n', encoding='utf-8', newline='\n')
    print(len(made['entries']), 'animals of', len(made['providers']), 'packs')
