"""Writes assets/earth/config/species.json: every species with a range map, its names, family and group (src/Species).

    python -I tools/species/build.py          writes it; stops at a species without exactly one family and group
    python -I tools/species/build.py check    only says whether the file is what this would write

Reads taxonomy.json beside it (by hand), the names of the species in the catalogues, and which ranges there are (ranges.bin)."""
import json, struct, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CONFIG = ROOT/'assets/earth/config'
OUT = CONFIG/'species.json'
KINDS = {'animal': 'animals', 'plant': 'plants', 'tree': 'trees'}


def config(name): return json.loads((CONFIG/name).read_text(encoding='utf-8'))


def range_keys():
    """The species in ranges.bin, in its order (tools/ranges/pack.py describes the format), but for the maps only our own tree mod
    uses (tree-maps.json): nothing in the game brings those trees yet."""
    b = (CONFIG/'ranges.bin').read_bytes()
    at = 4 + 4 + 4 * 4
    count, map_length = struct.unpack_from('<ii', b, at)
    at += 8 + map_length
    keys = []
    for _ in range(count):
        n = b[at]
        keys.append(b[at + 1:at + 1 + n].decode('ascii'))
        at += 1 + n + 8 * 4 + 2 * 4
    ours = {k for list in ('tree-maps.json', 'bush-maps.json') for k in config(list)['maps'].values()} - set(catalogue_names())
    return [k for k in keys if k not in ours]


def catalogue_names():
    """Per range: the scientific names and, where the catalogue has one, the everyday name."""
    out = {}
    for t in config('placement.json')['taxa']:
        out['plant/' + t['id']] = (t['scientific'] or [t['id'].capitalize().replace('-', ' ')], t['name'])
    for r in config('regionalplants.json')['rules']:
        out['plant/' + r['id']] = (r.get('taxa') or [r.get('packTaxon')], r['name'])
    for e in config('regionaltrees.json')['entries']:
        out['tree/' + e['generators'][0] + ('/' + e['kind'] if e.get('kind') else '')] = (e['taxa'], None)
    for e in config('fauna-vanilla.json')['entries'] + config('fauna-species.json')['entries']:
        if e.get('species'): out.setdefault('animal/' + e['species'], ([e['taxon'].split(' (')[0]], None))
    return out


def build():
    tax = json.loads((Path(__file__).parent/'taxonomy.json').read_text(encoding='utf-8'))
    wrong = []
    family = {}
    for f, genera in tax['families'].items():
        for g in genera:
            if g in family: wrong.append(f'the genus {g} is in two families, {family[g]} and {f}')
            family[g] = f
    parent = {}
    for g in tax['groups']:
        if g['id'] in parent: wrong.append(f'two groups {g["id"]}')
        if 'in' in g and g['in'] not in parent: wrong.append(f'the group {g["id"]} comes before the one it is in')
        parent[g['id']] = g.get('in')

    def top(g): return g if parent[g] is None else top(parent[g])
    member = {}
    for g in tax['groups']:
        for m in g.get('members', []):
            if (top(g['id']), m) in member: wrong.append(f'{m} is in two groups, {member[top(g["id"]), m]} and {g["id"]}')
            if m not in family and m not in tax['families']: wrong.append(f'the group {g["id"]} has {m}, which is no family or genus here')
            member[top(g['id']), m] = g['id']

    def genus(name):
        first = name.split()[0].capitalize()
        # New Zealand's birds have their two names in one word
        return first if first in family else max((g for g in family if first.startswith(g) and ' ' not in name), key=len, default=first)

    names, known, species, used = tax['names'], catalogue_names(), {}, set()
    for key in range_keys():
        kind = KINDS[key.split('/')[0]]
        scientific, name = known[key]
        families, groups = set(), set()
        tidy = []
        for s in scientific:
            g = genus(s)
            tidy.append(s if ' ' in s or s.capitalize() == g else g + ' ' + s[len(g):])
            f = family.get(g)
            group = member.get((kind, g)) or member.get((kind, f))
            if f is None: wrong.append(f'{key}: which family is {g}?')
            elif group is None: wrong.append(f'{key}: which group of {kind} is {f} in?')
            else: families.add(f); groups.add(group)
            used |= {(kind, g), (kind, f), g}
        if key in tax['mixed']:
            used.add(('mixed', key))
            if len(groups) < 2 or tax['mixed'][key] not in groups: wrong.append(f'{key} needs no group by hand, or another: {sorted(groups)}')
            groups = {tax['mixed'][key]}
        if len(groups) != 1:
            wrong.append(f'{key} is in {len(groups)} groups: {sorted(groups)}')
            continue
        by_hand = [k for k in (key, tidy[0] if len(tidy) == 1 and kind == 'trees' else None) if k in names]
        used |= {('name', k) for k in by_hand}
        # one entry for a species that several catalogues or several shapes of a tree have; one that is a tree and a plant of a pack (the
        # oak and its acorns' plant) stands among the trees, by the tree's name
        one = key if kind == 'animals' else tuple(sorted(tidy))
        if kind == 'trees' and one in species and not any(k.startswith('tree/') for k in species[one]['ranges']):
            plant = species.pop(one)['ranges']
        else: plant = []
        e = species.setdefault(one, {'name': None, 'scientific': tidy, 'family': ' and '.join(sorted(families)), 'group': groups.pop(), 'ranges': []})
        e['name'] = e['name'] or (names[by_hand[0]] if by_hand else name)
        e['ranges'] += [key] + plant
    wrong += [f'no species is in {m[1]}, a member of {g}' for m, g in member.items() if m not in used]
    wrong += [f'no species is of the genus {g}' for g in family if g not in used]
    wrong += [f'a name for {k}, which has no range' for k in names if ('name', k) not in used]
    wrong += [f'a group by hand for {k}, which has no range' for k in tax['mixed'] if ('mixed', k) not in used]
    if wrong: raise SystemExit('tools/species/taxonomy.json:\n  ' + '\n  '.join(wrong))

    order = {g['id']: i for i, g in enumerate(tax['groups'])}
    entries = sorted(species.values(), key=lambda e: (order[e['group']], (e['name'] or e['scientific'][0]).casefold(), e['scientific']))
    lines = [json.dumps({k: v for k, v in e.items() if v is not None}, ensure_ascii=False) for e in entries]
    groups = [json.dumps({k: v for k, v in g.items() if k != 'members'}, ensure_ascii=False) for g in tax['groups']]
    return ('{\n "about": "Made by tools/species/build.py of tools/species/taxonomy.json, which names the sources.",\n "groups": [\n  ' + ',\n  '.join(groups)
            + '\n ],\n "species": [\n  ' + ',\n  '.join(lines) + '\n ]\n}\n')


text = build()
if sys.argv[1:] == ['check']:
    if not OUT.exists() or OUT.read_text(encoding='utf-8').replace('\r\n', '\n') != text: raise SystemExit('species.json is not what tools/species/build.py makes: run it')
    print('species.json is up to date')
else:
    OUT.write_text(text, encoding='utf-8', newline='\n')
    print(f'{OUT.name}: {text.count(chr(34) + "scientific")} species, {len(text) // 1024} KB')
