"""The highest shoreline after the ice age over Fennoscandia and the Baltic, for ground rules 3's ice retreat event
(ground columns 3, phase 2: old shorelines, sea and ice-lake clay below them).

Source: SGU's shore-displacement model (Strandförskjutningsmodell, öppna data; Påsse & Daniels 2015; CC BY 4.0), one
GeoPackage table per century from 19,000 to 100 years before 1950 (issjohav_<BP>, SWEREF99 TM): sea (code 1), ice-dammed
lakes such as the Baltic Ice Lake (2), filled hollows (4, "very approximate", not used) and the ice sheet (5). Built on a
50 m height model in Sweden, 1 km in Norway and coarser elsewhere.

The highest shoreline (Swedish "högsta kustlinjen") is the highest level the sea or an ice-dammed lake reached at a place
after the ice left it; below it the ground lay under water, where clay settled in the deeper and quieter parts and waves
washed the till on the shores. Its height is a smooth surface (up to about 290 m in Ångermanland, near the present shore
in Skåne), so it is baked as a coarse field and the game compares a place's own height with it.

    python -I tools/ground/bake_shoreline.py water <cache folder>
        reads the tables of 19,000 to 9,000 years ago (the ice had left all of Sweden's lowlands by then) straight from
        SGU's server (GDAL's /vsicurl; about 1.6 GB read, nothing kept but the rasters), rasterised on a 200 m SWEREF99 TM
        grid: for each cell the youngest century it was still water (0: never) and still ice. -> <cache>/water-200m.npz
    python -I tools/ground/bake_shoreline.py fit <cache folder> <heights.bin> <out .egt> [report folder]
        <heights.bin>: GLO-90 heights on a latitude/longitude grid (GroundCheck heights). In each 0.05° cell the height
        that best splits the cells once under water from those never under water is the shoreline there; cells with both
        give samples, which are interpolated, smoothed and held to the cells' own evidence (a cell all under water has its
        shoreline above its highest ground, one never under water below its lowest). Written as an EGT1 tile, field
        "shoreline_m" (metres above today's sea level, 1 m steps), 0.05°, nodata beyond 40 km of a sample.
"""
import os, sys, time, struct, json
import numpy as np

URL = "/vsicurl/https://resource.sgu.se/data/oppnadata/jord/strandforskjutningsmodell/strandforskjutning_{}.gpkg"
FILES = ["9000_9900", "10000_10900", "11000_11900", "12000_12900", "13000_13900", "14000_14900", "15000_15900",
         "16000_16900", "17000_17900", "18000_19000"]
X0, X1, Y0, Y1, RES = -120000, 1220000, 5840000, 8000000, 200
CELL = 0.05
WEST, EAST, SOUTH, NORTH = -3.0, 36.0, 52.0, 73.0


def water(cache):
    import pyogrio, shapely
    from rasterio import features
    from affine import Affine
    nx, ny = (X1 - X0) // RES, (Y1 - Y0) // RES
    tr = Affine(RES, 0, X0, 0, -RES, Y1)
    water_young = np.zeros((ny, nx), np.uint8)   # youngest century (BP / 100) still sea or ice lake; 0 never
    ice_young = np.zeros((ny, nx), np.uint8)     # youngest century still under the ice; 0 never (in these tables)
    tables = []
    t0 = time.time()
    for f in FILES:
        url = URL.format(f)
        for layer, _ in pyogrio.list_layers(url):
            tables.append((int(layer.split("_")[1]), url, layer))
    tables.sort(reverse=True)   # oldest first: younger tables overwrite
    for bp, url, layer in tables:
        meta, fid, geom, fields = pyogrio.raw.read(url, layer=layer, columns=["code"], where="code IN (1, 2, 5)")
        if meta["crs"] not in ("EPSG:3006",):
            raise SystemExit(f"{layer}: unexpected CRS {meta['crs']}")
        code = fields[0]
        g = shapely.from_wkb(geom)
        century = bp // 100
        for want, target in (((1, 2), water_young), ((5,), ice_young)):
            sel = [x for x, c in zip(g, code) if c in want and x is not None]
            if not sel:
                continue
            m = features.rasterize(((x, 1) for x in sel), out_shape=(ny, nx), transform=tr, fill=0, dtype="uint8", all_touched=False)
            target[m == 1] = century
        print(f"  {layer}: {len(g)} outlines, {time.time() - t0:.0f} s", flush=True)
    os.makedirs(cache, exist_ok=True)
    np.savez_compressed(os.path.join(cache, "water-200m.npz"), water_young=water_young, ice_young=ice_young,
                        grid=np.array([X0, Y1, RES, nx, ny], dtype=np.float64), tables=np.array([t[0] for t in tables]))
    print(f"water: {len(tables)} tables, {np.count_nonzero(water_young)} cells ever water, {np.count_nonzero(ice_young)} ever ice")


def read_heights(path):
    b = open(path, "rb").read()
    if b[:4] != b"EHGT":
        raise SystemExit("not a GroundCheck heights grid")
    west, north, step = struct.unpack_from("<ddd", b, 4)
    nx, ny = struct.unpack_from("<ii", b, 28)
    h = np.frombuffer(b, dtype="<i2", offset=36, count=nx * ny).reshape(ny, nx)
    return west, north, step, h


def fit(cache, heights_path, out, report=None):
    from pyproj import Transformer
    from scipy import ndimage, interpolate
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import tiles
    z = np.load(os.path.join(cache, "water-200m.npz"))
    wy = z["water_young"]
    x0, y1, res, nx, ny = z["grid"]
    nx, ny = int(nx), int(ny)
    hw, hn, hs, H = read_heights(heights_path)
    cx = int(round((EAST - WEST) / CELL)); cy = int(round((NORTH - SOUTH) / CELL))
    t = Transformer.from_crs(3006, 4326, always_xy=True)
    # every 200 m cell: its place, GLO-90's height there, whether it was ever under water, and its 0.05° cell
    keys, hts, wet = [], [], []
    xs = x0 + (np.arange(nx) + .5) * res
    for j0 in range(0, ny, 400):
        j1 = min(ny, j0 + 400)
        ys = y1 - (np.arange(j0, j1) + .5) * res
        X, Y = np.meshgrid(xs, ys)
        lon, lat = t.transform(X.ravel(), Y.ravel())
        lon = np.asarray(lon); lat = np.asarray(lat)
        hi = np.floor((lon - hw) / hs).astype(np.int64); hj = np.floor((hn - lat) / hs).astype(np.int64)
        ok = (hi >= 0) & (hi < H.shape[1]) & (hj >= 0) & (hj < H.shape[0])
        h = np.full(lon.shape, -32768, np.int32)
        h[ok] = H[hj[ok], hi[ok]]
        ci = np.floor((lon - WEST) / CELL).astype(np.int64); cj = np.floor((NORTH - lat) / CELL).astype(np.int64)
        ok &= (h > -32768) & (ci >= 0) & (ci < cx) & (cj >= 0) & (cj < cy)
        keys.append((cj * cx + ci)[ok]); hts.append(h[ok]); wet.append(wy[j0:j1].ravel()[ok] > 0)
    keys = np.concatenate(keys); hts = np.concatenate(hts); wet = np.concatenate(wet)
    print(f"fit: {len(keys)} cells of 200 m with heights, {wet.mean():.1%} ever under water")
    # in each 0.05° cell, the height splitting wet from dry with the fewest exceptions
    order = np.lexsort((hts, keys))
    keys, hts, wet = keys[order], hts[order], wet[order]
    starts = np.flatnonzero(np.r_[True, keys[1:] != keys[:-1]])
    ends = np.r_[starts[1:], len(keys)]
    n_wet = np.add.reduceat(wet.astype(np.int64), starts)
    n = ends - starts
    dry_before = np.cumsum(~wet) - np.repeat(np.r_[0, np.cumsum(~wet)[ends[:-1] - 1]], n)  # dry cells at or below
    wet_before = np.cumsum(wet) - np.repeat(np.r_[0, np.cumsum(wet)[ends[:-1] - 1]], n)
    # a threshold just above sorted position k: exceptions = dry at or below k + wet above k
    errors = dry_before + (np.repeat(n_wet, n) - wet_before)
    best = np.minimum.reduceat(errors, starts)
    cell = keys[starts]
    hk = np.full(cx * cy, np.nan); weight = np.zeros(cx * cy)
    all_wet = np.zeros(cx * cy, bool); all_dry = np.zeros(cx * cy, bool)
    hmax = np.full(cx * cy, np.nan); hmin = np.full(cx * cy, np.nan)
    hmax[cell] = hts[ends - 1]; hmin[cell] = hts[starts]
    all_wet[cell] = n_wet == n; all_dry[cell] = n_wet == 0
    is_best = errors == np.repeat(best, n)
    first = np.minimum.reduceat(np.where(is_best, np.arange(len(keys)), len(keys)), starts)
    mixed = (n_wet >= 10) & (n - n_wet >= 10) & (best <= 0.2 * np.minimum(n_wet, n - n_wet))
    level = hts[first] + 0.5
    hk[cell[mixed]] = level[mixed]
    weight[cell[mixed]] = np.minimum(n_wet, n - n_wet)[mixed]
    print(f"fit: {mixed.sum()} cells with a clear shoreline, {all_wet.sum()} all under water, {all_dry.sum()} never")
    # interpolate the samples over the grid, smooth, hold to each cell's own evidence
    jj, ii = np.divmod(np.flatnonzero(~np.isnan(hk)), cx)
    vals = hk[~np.isnan(hk)]
    gj, gi = np.mgrid[0:cy, 0:cx]
    lin = interpolate.griddata((jj, ii), vals, (gj, gi), method="linear")
    near = interpolate.griddata((jj, ii), vals, (gj, gi), method="nearest")
    surf = np.where(np.isnan(lin), near, lin)
    surf = ndimage.gaussian_filter(surf, 1.5)
    dist = ndimage.distance_transform_edt(np.isnan(hk.reshape(cy, cx)))
    km = dist * CELL * 111 * 0.5  # cells to km, at about the east-west size of a cell at 60° N
    surf = surf.ravel()
    aw = all_wet & ~np.isnan(hmax); ad = all_dry & ~np.isnan(hmin)
    surf[aw] = np.maximum(surf[aw], hmax[aw] + 1)
    surf[ad] = np.minimum(surf[ad], hmin[ad] - 1)
    surf = surf.reshape(cy, cx)
    # kept near a sample, and wherever the ground itself was once under water: lowlands drowned whole (Uppland, Finland's
    # coast) have no cell half under water for tens of kilometres, but lie below the shoreline all the same
    ever_wet = np.zeros(cx * cy, bool)
    ever_wet[cell] = n_wet > 0
    near_wet = ndimage.distance_transform_edt(~ever_wet.reshape(cy, cx)) * CELL * 111 * 0.5
    surf[(km > 40) & (near_wet > 10)] = np.nan
    surf = np.maximum(surf, 0)   # a shoreline below today's sea level puts nothing on land
    stored = np.where(np.isnan(surf), -32768, np.round(surf)).astype("<i2")
    tiles.write(out, "sgu-shoreline", "SGU Strandförskjutningsmodell (Påsse & Daniels 2015), highest water level after the ice; GLO-90 heights",
                "CC BY 4.0 (SGU)", WEST, NORTH, CELL, [tiles.field("shoreline_m", stored, type="i16", scale=1.0, nodata=-32768)])
    print(f"fit: {out}: {np.count_nonzero(stored > -32768)} cells, highest shoreline {np.nanmax(surf):.0f} m")
    if report:
        os.makedirs(report, exist_ok=True)
        np.save(os.path.join(report, "shoreline.npy"), surf)
        from PIL import Image
        v = np.nan_to_num(surf, nan=-1)
        img = np.zeros((cy, cx, 3), np.uint8)
        q = np.clip(v / 300, 0, 1)
        img[..., 0] = (255 * q).astype(np.uint8); img[..., 2] = (255 * (1 - q)).astype(np.uint8)
        img[v < 0] = 40
        Image.fromarray(img).resize((cx * 2, cy * 2), Image.NEAREST).save(os.path.join(report, "shoreline.png"))


if __name__ == "__main__":
    what = sys.argv[1]
    if what == "water":
        water(sys.argv[2])
    elif what == "fit":
        fit(sys.argv[2], sys.argv[3], sys.argv[4], sys.argv[5] if len(sys.argv) > 5 else None)
    else:
        raise SystemExit(__doc__)
