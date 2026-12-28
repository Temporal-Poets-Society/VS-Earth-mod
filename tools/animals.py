"""tools/animals.json: which animal of the game and of each mod is which species. Earth's range maps (ranges.bin, animal/<species>) know
species alone; adding, changing or dropping a mod is a matter of this list."""
import json
from pathlib import Path

ANIMALS = json.loads((Path(__file__).resolve().parent/'animals.json').read_text(encoding='utf-8'))['animals']


def codes(by): return [by] if isinstance(by, str) else by


def of(provider):
    """The animals of one mod (the domain of its entities) or of the game: the part of their code that names them, and their species."""
    return {code: species for species, by in ANIMALS.items() for p, its in by.items() if p == provider for code in codes(its)}


def check_providers(ids):
    """Stops at a mod in the list that the catalogue of all packs (their ids) doesn't have: a slip of the pen would leave its animals out."""
    strange = {p for by in ANIMALS.values() for p in by} - {'game', *ids}
    if strange: raise SystemExit('tools/animals.json names a mod the catalogue does not have: ' + ', '.join(sorted(strange)))


def named(entries):
    """The entries of a built catalogue, each with its species; all the list's animals of these providers must be there."""
    out, used = [], set()
    lists = {}
    for e in entries:
        provider = e.get('provider', 'game')
        code = '-'.join(e['tokens']) if 'provider' in e else e['family'] + ('-' + e['type'] if 'type' in e else '')
        species = lists.setdefault(provider, of(provider)).get(code)
        if species is None: raise SystemExit(f'tools/animals.json: which species is {provider}:{code}?')
        used.add((provider, code))
        out.append({k: v for k in e if k != 'species' for k, v in ([(k, e[k]), ('species', species)] if k == 'taxon' else [(k, e[k])])})
    left = [f'{p}:{c}' for p, codes in lists.items() for c in codes if (p, c) not in used]
    if left: raise SystemExit('tools/animals.json lists animals the catalogue does not have: ' + ', '.join(left))
    return out