"""The other trees a game tree stands for until a mod brings them (EA-0397: America's pines and oaks), from tree-taxa.json's "kinds" into
assets/earth/config/regionaltrees.json: kinds.py, before bake.py. One entry for each, native to the lands Kew gives it (kew.json) and to
those its line adds, which needs a note. Limits measured over its range (tree_limits.py) come back from tree-range-climate.json.
bake_tree_regions.py writes the file anew and calls this too."""
import json, os
HERE = os.path.dirname(os.path.abspath(__file__))
CONFIG = os.path.join(HERE, '..', '..', 'assets', 'earth', 'config', 'regionaltrees.json')
read = lambda *path: json.load(open(os.path.join(HERE, *path), encoding='utf-8-sig'))


def entries():
    kew, limits = read('kew.json'), read('..', 'tree-range-climate.json')
    for k in read('..', 'tree-taxa.json')['kinds']:
        generators, kind = ['game:' + g for g in k['generators'].split()], k['taxon'].lower().replace(' ', '-')
        if k.get('added') and not k.get('note'): raise ValueError(k['taxon'] + ': lands added without a note')
        measured = limits.get(generators[0] + '/' + kind)
        yield dict(provider='vanilla', generators=generators, kind=kind, taxa=[k['taxon']], taxonIds=[], regions=sorted(set(kew[k['taxon']]['native']) | set(k.get('added', []))),
                   **{f: k[f] for f in ('note', 'water', 'group', 'weightScale', 'minElevation') if f in k}, **({'ignoreHeight': True} if 'group' in k else {}),
                   **(measured or {}), climate='own range' if measured else 'native-range')


def main():
    trees = json.load(open(CONFIG, encoding='utf-8'))
    trees['entries'] = [e for e in trees['entries'] if 'kind' not in e] + list(entries())
    with open(CONFIG, 'w', encoding='utf-8', newline='\n') as f: f.write(json.dumps(trees, separators=(',', ':'), ensure_ascii=False) + '\n')
    print(sum('kind' in e for e in trees['entries']), 'kinds')


if __name__ == '__main__': main()
