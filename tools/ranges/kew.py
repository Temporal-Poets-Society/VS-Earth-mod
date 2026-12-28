"""The lands Kew calls each plant and tree native to, and those people brought it to: kew.py. Writes kew.json beside it, from the World
Checklist of Vascular Plants (WCVP, Royal Botanic Gardens Kew, CC BY) as GBIF keeps it, by botanical country. A name already in the
file is not asked again; a name the checklist doesn't have (lichens, mosses, some subspecies) is left out. Only names are sent."""
import json, os, sys, urllib.parse
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from finds import get

CHECKLIST = 'f382f0ce-323a-4091-bb9f-add557f3a9a2'
FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'kew.json')


def lands(name):
    """Of the plants that bear the name, the one native to most lands: others are synonyms of it or namesakes."""
    best = None
    for plant in get(f'/v1/species?datasetKey={CHECKLIST}&limit=20&name=' + urllib.parse.quote(name))['results']:
        if plant.get('taxonomicStatus') != 'ACCEPTED': continue
        native, every = set(), set()
        for d in get(f"/v1/species/{plant['key']}/distributions?limit=600")['results']:
            code = (d.get('locationId') or d.get('locality') or '?').split(':')[-1]
            every.add(code)
            if (d.get('establishmentMeans') or 'NATIVE').upper().startswith('NATIVE'): native.add(code)
        if best is None or len(native) > len(best['native']): best = dict(native=sorted(native), introduced=sorted(every - native))
    return name, best


if __name__ == '__main__':
    known = json.load(open(FILE, encoding='utf-8')) if os.path.exists(FILE) else {}
    from bake import species
    names = {n for j in species() if 'animal' not in j for n in j['scientific']}
    with ThreadPoolExecutor(4) as pool: known.update((n, l) for n, l in pool.map(lands, sorted(names - known.keys())) if l)
    with open(FILE, 'w', encoding='utf-8', newline='\n') as f:
        f.write('{\n' + ',\n'.join(f' {json.dumps(n)}: {json.dumps(l)}' for n, l in sorted(known.items())) + '\n}\n')
    print(len(known), 'names;', 'not in the checklist:', ', '.join(sorted(names - known.keys())))
