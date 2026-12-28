"""The trees of our own tree mod and the species each stands in for: own_trees.py [species.csv stand-ins.csv shapes.json] writes
tools/ranges/own-trees.json. Reads the suite's species list (overview/proposals/2026-12-20-own-trees-species.csv), its stand-ins
(-map-stand-ins.csv, written by the tree mill's standins.py) and the mill's shape patterns.

A tree is placed unless the mill drew it as another one ("same look (both on the list)"). A placed tree's map covers its own species
and every species it stands in for, of every kind: a look the mill fused into it, a species taken off the list, another mod's tree,
a species joined to its genus (the author, 21 December 2026: "combined map shall take both or all habitats. as one is cosplaying
other ingame"). A species fused into a tree that is itself fused into another ends at the last one. --without-asked leaves out the stand-ins the author has yet to decide ("ask the author"). A stand-in that names several
trees ("A or B") is listed as `either`; the bake wants it settled in the table first. Rows without a tree (ginkgo, the plane trees, shrubs) get no map."""
import csv, json, os, sys

HUB = r'C:\VS mods'
DEFAULT = (HUB + r'\overview\proposals\2026-12-20-own-trees-species.csv', HUB + r'\overview\proposals\2026-12-20-own-trees-map-stand-ins.csv',
           HUB + r'\data\earth-research\own-trees-2026-12-20\shapes.json')
FUSED = 'same look (both on the list)'
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'own-trees.json')


def read(species_csv, standins_csv, shapes, without_asked=False):
    listed = [r['species'] for r in csv.DictReader(open(species_csv, encoding='utf-8'))]
    rows = list(csv.DictReader(open(standins_csv, encoding='utf-8')))
    if without_asked:
        for r in rows:
            if r['sure'].startswith('ask'): r['kept species (placed in game)'] = ''
    fused = {r['stands in for'] for r in rows if r['kind'] == FUSED}
    placed = [s for s in listed if s not in fused]
    plays = {}
    for r in rows:
        if r['kept species (placed in game)'].strip():
            plays.setdefault(r['stands in for'], []).append(([c.strip() for c in r['kept species (placed in game)'].split(' or ')], r['kind']))

    def ends(sp, seen=()):
        """The placed trees a species ends at, through fused trees that are fused themselves."""
        if sp in placed: return {sp}
        if sp in seen: raise SystemExit('a loop of stand-ins at ' + sp)
        return set().union(*(ends(c, seen + (sp,)) for cands, _ in plays.get(sp, []) for c in cands))

    trees = {p: dict(pattern=shapes.get(p), plays={}) for p in placed}
    either, nobody = {}, []
    for other in sorted({r['stands in for'] for r in rows} - set(placed)):
        heads, kinds = sorted(ends(other)), '; '.join(sorted({k for _, k in plays.get(other, [])}))
        if not heads: nobody.append(other)
        elif len(heads) == 1: trees[heads[0]]['plays'][other] = kinds
        else: either[other] = dict(trees=heads, kind=kinds)
    return dict(note=__doc__.split('\n\n')[1].replace('\n', ' '), trees=trees, either=either, nobody=nobody)


if __name__ == '__main__':
    a = [v for v in sys.argv[1:] if v != '--without-asked'] or DEFAULT
    d = read(a[0], a[1], json.load(open(a[2], encoding='utf-8'))['species'], '--without-asked' in sys.argv)
    json.dump(d, open(OUT, 'w', encoding='utf-8', newline='\n'), indent=1, ensure_ascii=False)
    print(len(d['trees']), 'placed trees,', sum(len(t['plays']) for t in d['trees'].values()), 'species they stand in for,', len(d['either']), 'for one of several,', len(d['nobody']), 'for none')
