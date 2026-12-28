"""From lift to likely ground: which of the ground that can hold an ore is marked likely. One rule, one method."""
from functools import cached_property

import numpy as np
from scipy.ndimage import distance_transform_edt, map_coordinates

from layers import COLS, ROWS

CROWD_MOST = .35                   # no more of a region than this is likely ground, or finding it means nothing
FAIR = .6                          # little-searched land gets at least this much of the best-known land's share of fitting rock
UNEVEN_KM = 30                     # on even rock the ground of an ore without a forecast swells and thins, by up to twice, over about this far
GIVE_LEAST, HALVINGS = .5, 6       # the best ground gives up at most half its share; how much is found by halving, to less than 1 %: in steps of 10 % a hair more land moved an ore by a whole step everywhere
BLOCK = 10                         # cells to a block of one degree; a region is three by three of them
BLOCK_ROWS, BLOCK_COLS = ROWS // BLOCK, COLS // BLOCK
BLENDS = 2                         # a blended seam can leave a new one beside it: times the lift is blended at the seams its own likely ground shows
WELL_KNOWN = 2                     # the best-known third of the land; 0 and 1 are the others


class LikelyGround:
    def __init__(self, land, lift, seams):
        self.land, self.seams = land, seams
        order = np.argsort(lift.fame, kind="stable")
        self.third = np.zeros(len(land), np.int8)          # thirds of the land by how well known they are
        self.third[order] = np.minimum(2, np.cumsum(land.area[order]) / land.total * 3)
        self._sample = np.random.default_rng(3).permutation(len(land))[:150000]

    def best_ground(self, lift, share):
        """The ground with the highest lift, this share of all land. The limit is read from a sample."""
        order = self._sample[np.argsort(-lift[self._sample], kind="stable")]
        sums = np.cumsum(self.land.area[order])
        limit = lift[order][min(len(order) - 1, np.searchsorted(sums, share * sums[-1]))]
        return lift >= max(limit, 1e-6)

    @cached_property
    def _blocks(self):
        """The block of each land cell."""
        return self.land.cell // COLS // BLOCK * BLOCK_COLS + self.land.cell % COLS // BLOCK

    def _limit_of_region(self, lift, most):
        """For each land cell the lift above which lies the best 'most' of the region round it, read off smoothly between blocks."""
        order = np.lexsort((-lift, self._blocks))
        starts = np.searchsorted(self._blocks[order], np.arange(BLOCK_ROWS * BLOCK_COLS))
        ends = np.r_[starts[1:], len(order)]
        limit = np.full((BLOCK_ROWS, BLOCK_COLS), np.nan)
        for block in np.flatnonzero(ends > starts):
            row, col = divmod(block, BLOCK_COLS)
            round_it = [r * BLOCK_COLS + c % BLOCK_COLS for r in (row - 1, row, row + 1) if 0 <= r < BLOCK_ROWS for c in (col - 1, col, col + 1)]
            cells = np.concatenate([order[starts[b]:ends[b]] for b in round_it])
            best_first = np.argsort(-lift[cells], kind="stable")
            sums = np.cumsum(self.land.area[cells][best_first])
            limit[row, col] = lift[cells][best_first][min(len(cells) - 1, np.searchsorted(sums, most * sums[-1]))]
        limit = limit[tuple(distance_transform_edt(np.isnan(limit), return_distances=False, return_indices=True))]
        at = [(self.land.cell // COLS + .5) / BLOCK - .5, (self.land.cell % COLS + .5) / BLOCK - .5 + 1]
        return map_coordinates(np.concatenate([limit[:, -1:], limit, limit[:, :1]], 1), at, order=1, mode="nearest")

    def no_region_is_all_hotspot(self, lift, most=CROWD_MOST):
        """In any region a player can roam only the best ground can be likely: below the region's best 'most' of its land the lift no longer counts.
        Lowering crowded regions by a factor instead would lower the middle of a rich district below its edges, and leave a ring."""
        return np.where(lift >= self._limit_of_region(lift, most), lift, 0)

    def fair_to_little_searched(self, lift, allowed, can, share, rock_alone):
        """The best ground for this share of the land, with a least share for each third of the land by how well it is known.
        Little-searched land is judged by its rock alone: near searched land the lift falls away from the places, and choosing by it drew rings."""
        area, third = self.land.area, self.third

        def chosen_when(give):
            """What little-searched land gets is taken from the rest: the best ground keeps this much of the share."""
            chosen = self.best_ground(lift, share * give) & allowed
            most = area[chosen & (third == WELL_KNOWN)].sum() / max(area[can & (third == WELL_KNOWN)].sum(), 1)
            for t in (0, 1):
                need, has = FAIR * most * area[can & (third == t)].sum(), area[chosen & (third == t)].sum()
                if has < need:
                    free = np.flatnonzero(can & (third == t) & (lift > 0) & ~chosen)
                    best_first = free[np.lexsort((-lift[free], -rock_alone[free]))]
                    chosen[best_first[np.cumsum(area[best_first]) <= need - has]] = True
            return chosen
        whole = chosen_when(1)
        if self.land.share(whole) <= share:
            return whole
        fits, too_much = GIVE_LEAST, 1
        best = chosen_when(fits)
        for _ in range(HALVINGS):
            middle = (fits + too_much) / 2
            chosen = chosen_when(middle)
            if self.land.share(chosen) <= share:
                fits, best = middle, chosen
            else:
                too_much = middle
        return best

    @cached_property
    def swelling(self):
        """A half to 2, wandering from place to place."""
        noise = self.land.smooth(np.random.default_rng(12).standard_normal(len(self.land)), UNEVEN_KM)
        return 2 ** np.clip(noise / noise.std() / 1.5, -1, 1).astype(np.float32)

    def uneven(self, lift):
        """On even rock only the distance to a named place shapes its ground, and that draws a disc. So the lift swells and thins from place to place.
        For ores without a forecast, and for coal, whose outlines are wide and even. In the other ores it hid real deposits (CHECKS.md)."""
        return lift * self.swelling

    def doubted(self, lift, lift_in_region, share, crowd_most=CROWD_MOST):
        """Ground that is among the best of the world by its rock, but not by what the wide region has shown of that rock.
        It is taken away and given to nobody: that Patagonia holds little tin makes Peru's coast no richer."""
        best = self.best_ground(self.no_region_is_all_hotspot(lift, crowd_most), share)
        limit = lift[best].min() if best.any() else 0
        return (lift >= limit) & (lift_in_region < limit)

    def choose(self, lift, rock_alone, can, share, crowd_most=CROWD_MOST):
        """The rules in order. can: the cells whose rock can hold the ore."""
        for turn in range(BLENDS + 1):
            chosen = self.fair_to_little_searched(self.no_region_is_all_hotspot(lift, crowd_most), lift >= 1, can, share, rock_alone)
            if turn < BLENDS:
                lift = np.where(can, self.seams.blended(lift, chosen), 0)
        return chosen & can
