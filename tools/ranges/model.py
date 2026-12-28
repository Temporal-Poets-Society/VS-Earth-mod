"""Where a species lives, in two layers of 0..1 on a 0.1 degree grid: its part of the world and the climate there.
Decision 0124 says why; bake.py says which species and from which source. Everything here works on `cells`, the land cells
where something can live, as flat arrays; `grid` puts such an array back on the map."""
import json, math
import numpy as np
from scipy import ndimage
from scipy.optimize import minimize
from scipy.spatial import cKDTree

ROWS, COLS, STEP = 1800, 3600, .1
KM = STEP * 111.195                      # a cell from north to south
LAPSE = .0065                            # ClimateSampler.LapsePerMetre
LAT = 90 - (np.arange(ROWS) + .5) * STEP
LON = -180 + (np.arange(COLS) + .5) * STEP
NAMES = ('cold', 'warm', 'wet', 'summer')
# How gradually each limit ends: one step outside it, nothing is left. About the spread of climate inside a cell beyond its
# heights, and no more than the fits are sure of.
SOFT = np.array([2.5, 1.5, .2, .25], np.float32)
HEIGHTS = 6
PRESENT, SURE = .2, 3                    # finds: a fifth of the usual number is a full yes; three expected and none found is a likely no
WINTER_FROM, TROPICAL_FROM = 8, 14        # LivingPlace.Tropical: the coldest month at sea level where the tropics begin to count, and where they do in full
RULED_OUT = 99                           # soft steps: a place outside the limits set by hand


class World:
    """The land and its climate, read once."""
    def __init__(self, grid, sources):
        g = lambda n: np.fromfile(f'{grid}/{n}.f32', np.float32).reshape(ROWS, COLS)
        land = np.load(f'{sources}/land.npz')
        kind, self.country = g('land'), g('region').astype(np.int16)
        self.land = kind > 0
        self.near = g('near') > 0
        self.codes, self.names = zip(*(l.rstrip('\n').split('\t') for l in open(f'{grid}/regions.txt', encoding='utf-8')))
        self.index = {c: i for i, c in enumerate(self.codes)}
        regions = {int(k): v for k, v in json.load(open(f'{sources}/regions.json')).items()}
        self.region_names = [regions.get(i, [''])[0] for i in range(max(regions) + 1)]
        biome = np.array([regions.get(i, ['', 0])[1] for i in range(max(regions) + 1)])
        nature = land['regions']
        # salt lakes, glaciers and the ice sheets (biome 11 of 'Rock and Ice' is kept out by name)
        ice = np.array([n == 'Rock and Ice' for n in self.region_names])
        self.lives = (kind > 0) & (kind < 3) & (biome[nature] > 0) & ~ice[nature]
        self.at = np.flatnonzero(self.lives)
        self.row, self.col = np.divmod(self.at, COLS)
        self.n = len(self.at)
        self.area = (KM * KM * np.cos(np.radians(LAT)))[self.row].astype(np.float32)
        self.nature = nature.ravel()[self.at].astype(int)
        self.countries = self.country.ravel()[self.at].astype(int)
        self.nature_area = np.maximum(np.bincount(self.nature, self.area, len(self.region_names)), 1)
        # the climate as PlaceClimate (src/Ranges) reads it at a block: temperatures at sea level, cooled to each sixth of the ground
        pick = lambda a: a.ravel()[self.at]
        floor = np.minimum(pick(g('elevation')), 0)
        h = self.height = np.stack([np.maximum(pick(land['heights'][i]), floor) for i in range(HEIGHTS)]).astype(np.float32)
        self.mean, self.rain = pick(g('mean')) - LAPSE * h, pick(g('rain'))[None]
        wet = np.log(np.maximum(pick(g('aridity')), .01))
        summer = np.log(3 * np.maximum(np.nan_to_num(pick(g('summerrain'))), 0) + 10)
        self.tropical = np.clip((pick(g('cold')) - WINTER_FROM) / (TROPICAL_FROM - WINTER_FROM), 0, 1).astype(np.float32)
        self.climate = (pick(g('cold')) - LAPSE * h, pick(g('warm')) - LAPSE * h, wet[None], summer[None])
        # each number's place in fine bins, for weighted percentiles without sorting
        self.low = np.array([v.min() for v in self.climate])
        self.bin = np.array([.05, .05, .01, .01])
        self.binned = [((v - lo) / b).astype(np.int32) for v, lo, b in zip(self.climate, self.low, self.bin)]
        self._both_ways_samples()

    # ------------------------------------------------------------------ maps
    def grid(self, a, fill=0):
        m = np.full(ROWS * COLS, fill, np.float32)
        m[self.at] = a
        return m.reshape(ROWS, COLS)

    def flat(self, m): return m.ravel()[self.at]

    def listed(self, codes):
        t = np.zeros(len(self.codes) + 1, bool)
        t[[self.index[c] for c in codes if c in self.index]] = True
        return t[self.countries]

    def share(self, a):
        """Of each natural region, the share of its area that `a` holds."""
        return np.bincount(self.nature, self.area * a, len(self.region_names)) / self.nature_area

    @staticmethod
    def blur(m, km):
        """Gaussian blur by a distance in km, at any latitude and across 180 degrees."""
        sigma = km / KM
        out = np.empty_like(m, np.float32)
        scale = 1 / np.maximum(np.cos(np.radians(LAT)), .05)
        steps = np.round(np.log(scale) / .1).astype(int)          # rows whose cells are equally wide within a tenth
        for s in np.unique(steps):
            rows = steps == s
            out[rows] = ndimage.gaussian_filter1d(m[rows].astype(np.float32), sigma * math.exp(.1 * s), axis=1, mode='wrap', truncate=3)
        return ndimage.gaussian_filter1d(out, sigma, axis=0, mode='nearest', truncate=3)

    def blur_on_land(self, a, km, weight=None):
        """The same for a flat array, the sea and (with `weight`) land without a value left out of the mean."""
        w = np.ones(self.n, np.float32) if weight is None else weight
        return self.flat(self.blur(self.grid(a * w), km)) / np.maximum(self.flat(self.blur(self.grid(w), km)), 1e-3)

    def distance(self, inside):
        """Kilometres to the nearest cell inside, from a half degree grid (exact within a few km)."""
        ball = lambda la, lo: np.c_[np.cos(la) * np.cos(lo), np.cos(la) * np.sin(lo), np.sin(la)] * 6371
        m = self.grid(inside) > 0
        edge = m & ~ndimage.binary_erosion(m)
        r, c = np.nonzero(edge)
        if not len(r): return np.full(self.n, 1e4, np.float32)
        tree = cKDTree(ball(np.radians(LAT[r]), np.radians(LON[c])))
        la, lo = 90 - np.arange(361) * .5, -180 + np.arange(721) * .5
        gla, glo = np.meshgrid(np.radians(la), np.radians(lo), indexing='ij')
        d = tree.query(ball(gla.ravel(), glo.ravel()), distance_upper_bound=1200, workers=1)[0].reshape(361, 721)
        d = np.minimum(d, 1200)
        at = np.stack([(90 - LAT[self.row]) / .5, (LON[self.col] + 180) / .5])
        return np.where(inside > 0, 0, ndimage.map_coordinates(d, at, order=1)).astype(np.float32)

    # ------------------------------------------------------------------ part of the world
    def from_list(self, codes):
        """Natural regions for a list of countries (from_lands)."""
        return self.from_lands(self.listed(codes), codes)

    def from_lands(self, listed, codes=(), low=.2, high=.5, near=100, far=350):
        """Natural regions for lands known only roughly (countries, boxes): whole from half of a region listed, none below a fifth;
        and none far beyond the listed lands, for not being listed is evidence too."""
        s = np.clip((self.share(listed) - low) / (high - low), 0, 1)
        for c in codes:                  # a listed country left with nothing keeps the region that is most its own
            if c not in self.index: continue
            m = self.countries == self.index[c]
            if m.any() and (self.area * (m & (s[self.nature] > 0))).sum() < .02 * self.area[m].sum():
                own = int(np.argmax(np.bincount(self.nature[m], self.area[m], len(s))))
                s[own] = max(s[own], .5)
        return s[self.nature].astype(np.float32) * np.clip((far - self.distance(listed)) / (far - near), 0, 1)

    def from_map(self, inside, km=70):
        """A map drawn in squares or boxes, its edge moved to the natural regions: along it, each region goes by how much
        of the ground around is inside. A range of small islands is all edge, and stays as it is drawn."""
        m = self.grid(inside) > 0
        n = int(2 * km / KM)
        edge = self.flat(ndimage.binary_dilation(m, iterations=n) & ~ndimage.binary_erosion(m, iterations=n)) > 0
        out = inside.astype(np.float32)
        for e in np.unique(self.nature[edge]):
            k = np.flatnonzero(self.nature == e)
            r, c = self.row[k], self.col[k]
            across = km / KM / max(.05, math.cos(math.radians(LAT[int(r.mean())])))
            pr, pc = int(3 * km / KM) + 2, int(3 * across) + 2
            r0, c0 = r.min() - pr, c.min() - pc
            z = np.zeros((r.max() - r0 + pr + 1, c.max() - c0 + pc + 1), np.float32)
            v = z.copy()
            z[r - r0, c - c0] = 1
            v[r - r0, c - c0] = inside[k]
            f = lambda a: ndimage.gaussian_filter(a, (km / KM, across), truncate=3)[r - r0, c - c0]
            s = np.clip((f(v) / np.maximum(f(z), 1e-4) - .3) / .4, 0, 1)
            near = edge[k]
            out[k[near]] = s[near]
        drawn = self.area * inside
        return out if (drawn * out).sum() > .5 * drawn.sum() else inside.astype(np.float32)

    def left_by_1318(self, natural, left):
        """What was lost before 1318 is written as countries and boxes: a natural region is lost whole when more than half of
        its part is, else not at all."""
        before, gone = self.share(natural), self.share(natural & ~left)
        return natural & ~((gone > .5 * before) & (before > 0))[self.nature]

    # ------------------------------------------------------------------ climate
    def measure(self, weight, trim, own=None):
        """The climate where the species lives, over the six heights of its cells (those that its `own` limits leave), the
        outer `trim` of each number cut off."""
        k = np.flatnonzero(weight > 0)
        w = np.broadcast_to((self.area * weight)[k], (HEIGHTS, len(k)))
        if own is not None and (w * own[:, k]).any(): w = w * own[:, k]
        fit = np.empty((4, 2))
        for i, b in enumerate(self.binned):
            h = np.bincount(b[:, k].ravel(), (w if len(b) > 1 else w.sum(0)).ravel())
            c = np.cumsum(h) / h.sum()
            at = np.searchsorted(c, (trim, 1 - trim))
            at[0] = max(at[0], np.flatnonzero(h)[0])        # (nothing cut off: from where it begins to live, not from the coldest land there is)
            fit[i] = self.low[i] + self.bin[i] * (at + .5)
        return fit

    def dry_limit(self, codes):
        """A list says in which countries a plant grows, not that it grows in their deserts: the driest land it needs to bear
        so that nine of ten of its countries still hold some for it, from hyper-arid (.05 of the drying) to the steppe's
        edge (.2)."""
        wet, best = np.exp(self.climate[2][0]), None
        lands = [self.countries == self.index[c] for c in codes if c in self.index]
        lands = [(np.minimum(.1 * self.area[m].sum(), 2e4), m) for m in lands if m.any()]
        if not lands: return None                    # islands smaller than the grid
        for least in (.05, .08, .12, .16, .2):
            if np.mean([self.area[m & (wet >= least)].sum() >= enough for enough, m in lands]) < .9: break
            best = math.log(least)
        return best

    # ------------------------------------------------------------------ finds
    def cell_of(self, points):
        """The living cell of each find (-1: none within 15 km, a find out at sea)."""
        tree = getattr(self, '_tree', None)
        ball = lambda la, lo: np.c_[np.cos(la) * np.cos(lo), np.cos(la) * np.sin(lo), np.sin(la)] * 6371
        if tree is None: tree = self._tree = cKDTree(ball(np.radians(LAT[self.row]), np.radians(LON[self.col])))
        d, i = tree.query(ball(np.radians(points[:, 0].astype(float)), np.radians(points[:, 1].astype(float))), distance_upper_bound=15)
        return np.where(np.isfinite(d), i, -1)

    def around(self, cells, km):
        """Per cell, how many of the marked squares lie around it: a square at the place itself counts 1, one at `km` .6."""
        marks = np.zeros(self.n, np.float32)
        marks[cells[cells >= 0]] = 1
        there = self.flat(self.blur(self.grid(marks), km)) * 2 * math.pi * km * km / self.area
        return np.maximum(there, 0)

    def evidence(self, cells, everyone, km, often=25):
        """What finds say of a place, two shares of 0..1: how far it is unknown (1 where hardly anybody looked for plants, 0 where
        many were found and never this one), and how far the species is there (1 where it was found at least a fifth as often as
        elsewhere: the `often`th percentile of its own squares). `everyone` is `around` of all plants' squares. A lone find where hundreds would be expected is a garden's and
        counts for little."""
        seen = self.around(cells, km)
        own = np.unique(cells[cells >= 0])
        usual = np.percentile(seen[own] / np.maximum(everyone[own], 1), often)
        expected = usual * everyone
        present = np.clip(seen / (PRESENT * np.maximum(expected, 1)), 0, 1)
        return np.exp(-expected / SURE).astype(np.float32), present.astype(np.float32)

    def measure_finds(self, cells, heights):
        """The climate at the finds themselves, each at its own height. The outermost few are cut off (1 of 20, 15 of
        1,000: gardens and mistaken places), three in a hundred at the dry end: a plant found by a desert's springs and fields
        doesn't live in the desert. Few finds say less, so their limits are wider."""
        k = cells >= 0
        c, h = cells[k], np.maximum(heights[k], 0)
        cool = LAPSE * (h - self.height[:, c].mean(0))
        fit = np.empty((4, 2))
        for i, (v, s) in enumerate(zip(self.climate, SOFT)):
            at = np.sort((v[:, c].mean(0) - cool) if i < 2 else v[0, c])
            n = len(at)
            out = int(round(.01 * n + .15 * math.sqrt(n)))
            fit[i] = at[max(out, int(.03 * n)) if i >= 2 else out], at[n - 1 - out]
            fit[i] += np.array([-s, s]) * max(0, 1 - n / 40)
        return fit

    def within(self, limits):
        """Per height: whether a place keeps the limits set by hand for a species, each with its reason in the catalogue."""
        read = dict(Temp=self.mean, Rain=self.rain, ColdMonth=self.climate[0], WarmMonth=self.climate[1], Elevation=self.height)
        ok = np.ones((HEIGHTS, self.n), bool)
        for name, v in read.items():
            if limits.get('min' + name) is not None: ok &= v >= limits['min' + name]
            if limits.get('max' + name) is not None: ok &= v <= limits['max' + name]
        return ok

    def misfit(self, fit, rain=1):
        """Per height: by how many soft steps the climate misses the limits (0 inside them). `rain` is how much it counts to be too rainy."""
        out = np.zeros((HEIGHTS, self.n), np.float32)
        for i, (v, (lo, hi), s) in enumerate(zip(self.climate, fit.astype(np.float32), SOFT)):
            np.maximum(out, np.maximum((lo - v) / s, (v - hi) / s * (rain if i >= 2 else 1)), out=out)
        return out

    def give_way(self, miss, part, units, names, keep, least=0, unseen=(), most=4., little=1.):
        """How far the limits give way, in soft steps, so that every land named as holding the species keeps its best-fitting
        `keep` of it (of the land where the species is at least `least` as sure as at its surest there). It goes `most` steps, and only `little` in the lands of
        `unseen`, which a list names and hardly a find. It fades over 150 km, so no line shows where one land needs it and the next does not. A land that the
        limits set by hand rule out altogether keeps nothing, and asks for nothing from its neighbours."""
        best = np.partition(miss, 1, axis=0)[1]                         # a third of the cell's heights fits this well
        step, named = np.zeros(self.n, np.float32), np.zeros(self.n, np.float32)
        order = np.argsort(units, kind='stable')
        for u in names:
            a, b = np.searchsorted(units, (u, u + 1), sorter=order)
            k = order[a:b]
            k = k[(part[k] > 0) & (best[k] < RULED_OUT)]
            if not len(k): continue
            named[k] = 1
            k = k[part[k] >= least * part[k].max()]
            o = k[np.argsort(best[k])]
            c = np.cumsum(self.area[o] * part[o])
            step[order[a:b]] = min(best[o[np.searchsorted(c, keep * c[-1])]], little if u in unseen else most)
        if not step.any(): return step
        smooth = self.blur_on_land(step, 150, named)
        return np.where(named > 0, np.maximum(smooth, .8 * step), smooth)

    # ------------------------------------------------------------------ the climate of a list, read both ways
    SCALE = np.array([8., 4., .6, .7])                                  # what counts as a clearly different climate
    LEAST = np.array([10., 8., .9, .7]) / SCALE                         # no species with a map is known from a narrower climate
    ENOUGH = 5                                                          # fewer listed countries say too little about the reason

    def _both_ways_samples(self, n=250):
        rng = np.random.default_rng(3)
        mass, _ = ndimage.label(self.land, np.ones((3, 3)))
        mass = self.flat(mass).astype(int)
        order = np.argsort(self.countries, kind='stable')
        self.sample, self.centre, self.size, self.mass = {}, {}, {}, {}
        for i, c in enumerate(self.codes):
            a, b = np.searchsorted(self.countries, (i, i + 1), sorter=order)
            k = order[a:b]
            if len(k) < 3: continue
            w = self.area[k]
            j = k[rng.choice(len(k), min(n, len(k)), replace=False, p=w / w.sum())]
            h = rng.integers(0, HEIGHTS, len(j))
            self.sample[c] = np.stack([v[h % len(v), j] for v in self.climate], 1) / self.SCALE
            la, lo = np.radians(LAT[self.row[j[:30]]]), np.radians(LON[self.col[j[:30]]])
            self.centre[c] = np.c_[np.cos(la) * np.cos(lo), np.cos(la) * np.sin(lo), np.sin(la)] * 6371
            self.size[c] = float(w.sum())
            self.mass[c] = np.bincount(mass[k]).argmax()

    def _could_have_walked(self, codes, km=900):
        """Unlisted countries near a listed one on the same land mass: there the climate is the likely reason. Across a sea,
        the sea may be."""
        out = []
        for m in sorted({self.mass[c] for c in codes}):
            tree = cKDTree(np.vstack([self.centre[c] for c in codes if self.mass[c] == m]))
            out += [c for c in self.centre if c not in codes and self.mass[c] == m and tree.query(self.centre[c])[0].min() < km]
        return out

    def both_ways(self, codes, start, prior=None):
        """The limits that best explain who is listed and who is not: a listed country holds some fitting land, an unlisted
        neighbour little. `start` is the measured climate; `prior` (EIVE's warmth) narrows where the fit begins."""
        inside = [c for c in codes if c in self.sample]
        outside = self._could_have_walked(inside)
        cs = inside + outside
        y = np.r_[np.ones(len(inside)), np.zeros(len(outside))]
        x = np.concatenate([self.sample[c] for c in cs])
        owner = np.repeat(np.arange(len(cs)), [len(self.sample[c]) for c in cs])
        count = np.bincount(owner)
        p0 = (start.T / self.SCALE).ravel()
        least = np.minimum(p0[4:] - p0[:4], self.LEAST)
        prior_at = p0.copy()
        if prior is not None:
            prior_at[:4] = np.fmax(p0[:4], prior[:, 0] / self.SCALE)
            prior_at[4:] = np.fmin(p0[4:], prior[:, 1] / self.SCALE)
        # a big country is more surely found to hold a species that lives there
        surer = 12 * np.clip(np.sqrt(np.array([self.size[c] for c in cs]) / 1e5), .5, 3)

        def unlikely(p):
            lo, hi = p[:4], p[4:]
            fits = 1 / (1 + np.exp(np.clip(-(x - lo) * 8, -40, 40))) / (1 + np.exp(np.clip((x - hi) * 8, -40, 40)))
            held = np.bincount(owner, fits.prod(1)) / count
            q = .03 + .94 * (1 - np.exp(-surer * held))
            return -(y * np.log(q) + (1 - y) * np.log(1 - q)).sum() + .5 * (((p - prior_at) / .35) ** 2).sum() + 20 * np.clip(lo - hi + least, 0, None).sum()
        best = min((minimize(unlikely, s, method='L-BFGS-B') for s in (p0, prior_at, (p0 + prior_at) / 2)), key=lambda r: r.fun).x
        fit = np.stack([best[:4], best[4:]], 1) * self.SCALE[:, None]
        fit[2:, 1] = np.maximum(fit[2:, 1], start[2:, 1])               # too much rain stops hardly any plant
        return fit


def warmth(eive):
    """The warmest and coldest months a European plant of this EIVE warmth lives in: fitted on the plants with a real map
    (Caudullo), each limit widened by its left-out error."""
    t, w = eive['T']
    none = (np.nan, np.nan)
    return np.array([(-26.78 + 4.74 * t - 2.55 * w - 8.0, -8.16 + 2.49 * t + .68 * w + 2.3), (6.18 + 1.74 * t - .56 * w - 2.4, 16.46 + 1.83 * t - .08 * w + 2.0), none, none])