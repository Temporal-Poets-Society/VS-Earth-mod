"""Writes assets/earth/config/freshwater-fish.json: which of the game's freshwater fish live in which river basins (src/Fauna).

    python -I tools/fish/build.py [<data-to-figshare.zip>]

Source: Tedesco, P.A., et al. (2017): A global database on freshwater fish species occurrence in drainage basins. Scientific Data 4, 170141 (CC0).
A fish lives in the basins its species is native to. A basin with none of them, such as Australia's, gets the game's fish nearest to
what swims there (RELATIVES), so that no river is empty that has fish. Basins with the same fish are one land in the file."""
import base64, collections, csv, io, json, sys, tempfile, zipfile, zlib
from pathlib import Path
import numpy as np, rasterio.features, rasterio.transform, shapefile, shapely
from scipy import ndimage

ROOT = Path(__file__).resolve().parents[2]
SOURCE = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT/'rawdata/tedesco-fish-basins-2017/data-to-figshare.zip'
PER_DEGREE = 4
REACH = 12              # cells (3 degrees): land without data goes by the nearest basin so far away; islands farther out have no fish
FISH = {
    'alewife-shad': 'Alosa pseudoharengus, Alosa sapidissima, Alosa alosa, Alosa fallax', 'chub-river': 'Squalius cephalus, Semotilus atromaculatus',
    'crappie-black': 'Pomoxis nigromaculatus', 'crappie-white': 'Pomoxis annularis', 'perch-european': 'Perca fluviatilis', 'perch-yellow': 'Perca flavescens',
    'piranha-black': 'Serrasalmus rhombeus', 'piranha-red': 'Pygocentrus nattereri', 'trout-brown': 'Salmo trutta', 'trout-rainbow': 'Oncorhynchus mykiss',
    'bass-largemouth': 'Micropterus salmoides', 'bass-smallmouth': 'Micropterus dolomieu', 'bass-peacock': 'Cichla ocellaris, Cichla temensis, Cichla monoculus',
    'carp-common': 'Cyprinus carpio, Cyprinus rubrofuscus', 'carp-grass': 'Ctenopharyngodon idella', 'carp-labeoblack': 'Labeo coubie, Labeo calbasu, Labeo chrysophekadion',
    'catfish-blue': 'Ictalurus furcatus', 'catfish-channel': 'Ictalurus punctatus', 'pickerel-chain': 'Esox niger', 'salmon-coho': 'Oncorhynchus kisutch',
    'tilapia-nile': 'Oreochromis niloticus', 'tilapia-red': 'Tilapia zillii', 'walleye-common': 'Sander vitreus', 'knifefish-clown': 'Chitala ornata, Chitala chitala',
    'knifefish-ghost': 'Apteronotus albifrons', 'pike-northern': 'Esox lucius', 'arapaima-arapaima': 'Arapaima gigas', 'arapaima-gigas': 'Arapaima gigas',
    'sheatfish-black': 'Silurus glanis, Silurus asotus', 'sheatfish-white': 'Silurus glanis, Silurus asotus', 'gar-alligator': 'Atractosteus spatula',
    'perchnile-common': 'Lates niloticus', 'tigerfish-goliath': 'Hydrocynus goliath'}
# The table calls these introduced: the monks' ponds had carried the carp west by 1318 and it stays there; in China and Japan both are at home.
KEPT = {'carp-common': ('Cyprinus carpio', {'France', 'Germany', 'Belgium', 'Netherlands', 'Switzerland', 'Italy', 'Poland', 'China', 'Japan'}),
        'carp-grass': ('Ctenopharyngodon idella', {'China'})}
# (but not in China's far west)
WEST = {'Tarim', 'Bosten', 'Ulungur'}
# and this one it calls native in Nicaragua
WRONG = {('Oreochromis niloticus', 'San.Juan.Nicaragua')}
# Islands the source leaves out, with fish of their own: Cuba's gar (Atractosteus tristoechus) and the cichlids Nandopsis of Cuba and Hispaniola
ISLANDS = [((-85, 19.7, -74.1, 23.4), ('gar-alligator', 'bass-peacock')), ((-74.6, 17.5, -68.2, 20.2), ('bass-peacock',))]
RELATIVES = {
    'tilapia-red': 'Tilapia Oreochromis Sarotherodon Ptychochromis Paretroplus', 'perchnile-common': 'Lates',
    'perch-yellow': 'Percichthys Macquaria Maccullochella Leiopotherapon Bidyanus Orestias', 'trout-brown': 'Salvelinus Thymallus Hucho Galaxias',
    'carp-common': 'Barbus Capoeta Carassius Tor Schizothorax Schizopygopsis Gymnodiptychus Diptychus', 'chub-river': 'Algansea Gila Ptychocheilus Leuciscus Tribolodon Squalius Rutilus',
    'sheatfish-black': 'Silurus Wallago Ompok', 'catfish-channel': 'Clarias Heteropneustes Rhamdia Neosilurus Tandanus Neoarius', 'knifefish-clown': 'Notopterus',
    'bass-peacock': 'Cichlasoma Crenicichla Geophagus Australoheros Caquetaia Amphilophus'}


def main():
    with zipfile.ZipFile(SOURCE) as z, tempfile.TemporaryDirectory() as folder:
        table = lambda name: csv.DictReader(io.TextIOWrapper(z.open(name), 'latin-1'), delimiter=';')
        country = {r['1.Basin.Name']: r['2.Country'] for r in table('Drainage_Basins_Table.csv')}
        native, brought = collections.defaultdict(set), collections.defaultdict(set)
        for r in table('Occurrence_Table.csv'):
            if r['7.Occurrence.Status'] == 'valid': (native if r['3.Native.Exotic.Status'] == 'native' else brought)[r['6.Fishbase.Valid.Species.Name'].replace('.', ' ')].add(r['1.Basin.Name'])
        for part in ('shp', 'shx', 'dbf'): z.extract('Basin042017_3119.' + part, folder)
        with shapefile.Reader(folder + '/Basin042017_3119', encoding='latin-1') as reader:
            fields = [f[0] for f in reader.fields[1:]]
            field = max(fields, key=lambda f: sum(str(r[f]) in country for r in reader.iterRecords()))
            basins = [(str(s.record[field]), s.shape.__geo_interface__) for s in reader.iterShapeRecords()]
    own = collections.defaultdict(set)
    for fish, names in FISH.items():
        for name in names.split(', '):
            if name not in native: raise SystemExit(f'{fish}: the data have no {name}')
            for b in native[name]:
                if (name, b) not in WRONG: own[b].add(fish)
    for fish, (name, lands) in KEPT.items():
        for b in brought[name]:
            if country.get(b) in lands and b not in WEST: own[b].add(fish)
    genera = collections.defaultdict(set)
    for name, where in native.items(): genera[name.split()[0]] |= where
    stands = collections.defaultdict(set)
    for fish, names in RELATIVES.items():
        for g in names.split():
            if not genera[g]: raise SystemExit(f'{fish}: the data have no {g}')
            for b in genera[g] - own.keys(): stands[b].add(fish)
    missing = [n for n, _ in basins if n not in country]
    if missing: raise SystemExit(f'{len(missing)} basins without a row in the table: {missing[:5]}')
    order = list(FISH)
    sets = {n: tuple(sorted(order.index(f) for f in own.get(n) or stands.get(n, ()))) for n, _ in basins}
    islands = [(box, tuple(sorted(order.index(f) for f in fish))) for box, fish in ISLANDS]
    lands = [()] + sorted((set(sets.values()) | {fish for _, fish in islands}) - {()})
    rows, cols = 180 * PER_DEGREE, 360 * PER_DEGREE
    # 0: no data; 1 + the land's place
    shapes = [(shapely.box(*box).__geo_interface__, 1 + lands.index(fish)) for box, fish in islands] + [(shape, 1 + lands.index(sets[n])) for n, shape in basins]
    grid = rasterio.features.rasterize(shapes, out_shape=(rows, cols),
                                       transform=rasterio.transform.from_origin(-180, 90, 1 / PER_DEGREE, 1 / PER_DEGREE), fill=0, all_touched=False, dtype='int32')
    # (a wrap past the date line, so that Chukotka's far end has neighbours)
    wide = np.concatenate([grid[:, -REACH:], grid, grid[:, :REACH]], 1)
    far, at = ndimage.distance_transform_edt(wide == 0, return_indices=True)
    grid = np.where(far <= REACH, wide[at[0], at[1]], 1)[:, REACH:-REACH] - 1
    packed = base64.b64encode(zlib.compress(grid.astype('<u2').tobytes(), 9)).decode('ascii')
    out = ROOT/'assets/earth/config/freshwater-fish.json'
    lines = [' "version": 1', ' "source": "Tedesco et al. 2017, https://doi.org/10.1038/sdata.2017.141 (CC0 1.0); made by tools/fish/build.py"', f' "perDegree": {PER_DEGREE}',
             ' "fish": [' + ', '.join(json.dumps(f) for f in order) + ']', ' "lands": [' + ', '.join('[' + ','.join(map(str, l)) + ']' for l in lands) + ']', f' "grid": "{packed}"']
    out.write_text('{\n' + ',\n'.join(lines) + '\n}\n', encoding='ascii', newline='\n')
    print(f'{len(basins)} basins ({field}), {len(own)} with their own fish, {sum(1 for n in sets if n not in own and sets[n])} by relatives, {sum(not v for v in sets.values())} with none; {len(lands)} lands, {out.stat().st_size // 1024} KB')


main()