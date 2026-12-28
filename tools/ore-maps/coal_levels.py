"""The three levels of coal. Coal lies in wide beds that surveys have outlined, so its ground comes from outlines first and rock second."""
import numpy as np

from coal_beds import CoalBeds, smooth
from coal_surveys import fields_and_basins
from known_places import is_known, known_radius
from layers import COLS, ROWS, cell_of, within
from likely_ground import CROWD_MOST
from ore_levels import BEDS_MOST, MOST_LIKELY, POSSIBLE_KM, together

FIELD_WIDEST_KM = 100              # inside a surveyed outline a named field reaches as far as named, from POSSIBLE_KM to this
REACHED_KM = 12                    # a named field is on the map when its middle lies on drawn ground or in the cell beside it
NEAR_KM = 150                      # how rich in named fields the ground is, is told by those within about this
OUTLINED_LEAST = .05               # what outlined ground is worth far from every named field, in means of the land
BED_LEAST = 2                      # beds outside every outline count from this many times likelier than chance
# Countries whose coal no map covers whole (of Germany two states are outlined, of Poland only the documented deposits): only there do beds outside every outline count.
UNMAPPED = ("ALB AND AUT BEL BGR BIH BLR CHE CZE DEU DNK ESP EST FIN FRA GEO GRC HRV HUN IRL ITA KOS LTU LUX LVA MDA MKD MNE NLD NOR POL "
            "PRT ROU SRB SVK SVN SWE TUR IDN MYS BRN THA LAO KHM VNM MMR PHL TLS PNG SGP JPN GRL ATA").split()


class CoalLevels:
    def __init__(self, layers, land, seams, likely, outlines, places):
        """seams, likely: the ores' own rules (ore_levels.py); outlines: the published ones; places: the named coalfields."""
        self.land, self.seams, self.likely = land, seams, likely
        self.places = [p for p in places if is_known(p)]
        self.beds = CoalBeds(layers, land)
        fields, basins = fields_and_basins(layers, {name: land.on_grid(outlines[name], False) for name in ("coal fields", "coal basins")})
        self.fields, self.basins, self.area = land.of(fields), land.of(basins), layers.land.area

    def known_coal(self):
        """Surveyed ground round a named field: some countries drew single fields, others a whole region of beds. Fields no survey drew are circles."""
        reached = within(self.land.on_grid(self.fields, False), REACHED_KM)
        missing = [p for p in self.places if not reached[cell_of(p["lat"], p["lon"])]]
        named = self.land.circles(self.places, lambda p: min(max(p["radius"], POSSIBLE_KM), FIELD_WIDEST_KM))
        return self.fields & named | self.land.circles(missing, known_radius)

    def _against_mean(self, values):
        return values / np.average(values, weights=self.land.area)

    def _richness_in_fields(self):
        """Named fields for the land round each cell, 1 in the mean."""
        dots = np.zeros((ROWS, COLS))
        for p in self.places:
            dots[cell_of(p["lat"], p["lon"])] += 1
        near = smooth(dots, NEAR_KM)
        near = near / (smooth(self.area, NEAR_KM) + 1e-3 * self.area.max())
        return self._against_mean(self.likely.uneven(self.land.of(near)))

    def likely_coal(self, possible):
        """The ground richest in fields: outlined ground everywhere, other beds only where no coal map was drawn, and only beds whose kind made coal."""
        near, beds = self._richness_in_fields(), self._against_mean(self.land.of(self.beds.rate(self.places)))
        unmapped = np.isin(self.land.country, [self.land.codes.index(c) for c in UNMAPPED if c in self.land.codes])
        outlined = np.where(self.basins, near + OUTLINED_LEAST, 0)
        beds = np.where(unmapped & (beds >= BED_LEAST), np.sqrt(beds * near), 0)
        lift = np.maximum(self.likely.no_region_is_all_hotspot(outlined, BEDS_MOST),
                          np.where(possible, self.likely.no_region_is_all_hotspot(beds, CROWD_MOST), 0))
        best_first = np.argsort(-lift, kind="stable")
        best_first = best_first[lift[best_first] > 0]
        chosen = np.zeros(len(self.land), bool)
        chosen[best_first[np.cumsum(self.land.area[best_first]) <= MOST_LIKELY * self.land.total]] = True
        return chosen

    def levels(self):
        known, beds = self.known_coal(), self.land.of(self.beds.possible())
        possible = beds | self.basins | known
        round_fields = self.land.circles(self.places, lambda p: min(p["radius"], POSSIBLE_KM)) & beds          # a field goes on below younger rock
        return together(self.seams, possible, self.likely_coal(possible) | round_fields, known)
