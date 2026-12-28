"""Which rocks can hold each ore, and why; and the rules that hold for some ores only, each with its reason."""

# Families of rock are those of read_rock_kinds.py; a group is the question the models were asked.
# "mixed" is sandstone, shale and limestone by turns, so whatever both of those hold, it holds.
YOUNG, LIFE = ("Mesozoic", "Cenozoic"), ("Neoproterozoic", "Paleozoic", "Mesozoic", "Cenozoic")
MELT, LAVA = "granite gabbro-diorite", "andesite rhyolite-tuff basalt"
BEDS, ALTERED = "sandstone-shale mixed limestone chalk", "schist-slate gneiss metamorphic marble greenstone"
HARD = f"{MELT} {LAVA} {BEDS} {ALTERED}"
ORES = {
    # metals
    "porphyry": ("copper", f"{MELT} {LAVA}", None, "shallow granite bodies under volcanoes and the lavas round them"),
    "volcanic": ("copper", f"{LAVA} greenstone schist-slate metamorphic ocean-floor", None, "hot springs on old sea floors, in their lavas"),
    "sediment": ("copper", f"{BEDS} evaporite", None, "red sandstone and black shale in old basins"),
    "vein": ("copper", HARD, None, "cracks in any hard rock near a granite"),
    "nativecopper": ("copper", "basalt flood-basalt greenstone ocean-floor", None, "gas holes and cracks in thick basalt"),
    "magnetite": ("iron", f"{MELT} {LAVA} iron-formation limestone marble gneiss metamorphic greenstone layered-intrusion", None, "iron formation, limestone against granite, dark melts"),
    "hematite": ("iron", f"iron-formation sandstone-shale mixed {ALTERED} rhyolite-tuff", None, "iron formation and iron-rich beds"),
    "limonite": ("iron", f"iron-formation {BEDS} {ALTERED} loose ocean-floor wet-ground", None, "weathered iron rock, ironstone beds and bogs"),
    "cassiterite": ("tin", f"granite schist-slate metamorphic gneiss rhyolite-tuff sandstone-shale mixed limestone", None, "last melts of granite and the rock round them"),
    "wolframite": ("tin", f"granite schist-slate metamorphic gneiss limestone marble sandstone-shale mixed", None, "as tin, and limestone against granite"),
    "bismuthinite": ("tin", f"granite schist-slate metamorphic gneiss rhyolite-tuff andesite limestone sandstone-shale mixed", None, "with tin and tungsten"),
    "placertin": ("tin", "loose sandstone-shale granite", None, "river gravel below tin granite"),
    "galena": ("lead", HARD + " evaporite", None, "limestone, shale basins, cracks near granite"),
    "sphalerite": ("lead", HARD + " evaporite", None, "as lead, and sea-floor lavas"),
    "silver": ("lead", HARD, None, "with lead, and in cracks in young lavas"),
    "gold": ("gold", f"{HARD} iron-formation old-ultramafic", None, "greenstone, slate, young volcanoes, Archean gravel"),
    "placergold": ("gold", "loose sandstone-shale mixed schist-slate metamorphic granite greenstone", None, "river gravel below gold rock"),
    "platinum": ("gold", "layered-intrusion ocean-floor old-ultramafic gabbro-diorite flood-basalt basalt loose", None, "layered dark melts, dunite and gravel below it"),
    "rhodochrosite": ("nickel", f"{BEDS} {ALTERED} {LAVA} iron-formation", None, "manganese beds of old seas"),
    "ilmenite": ("nickel", "gabbro-diorite layered-intrusion gneiss metamorphic loose sandstone-shale basalt", None, "dark melts, and beach sand"),
    "chromite": ("nickel", "ocean-floor old-ultramafic layered-intrusion greenstone", None, "pieces of old ocean floor, layered dark melts"),
    "pentlandite": ("nickel", "layered-intrusion old-ultramafic gabbro-diorite flood-basalt greenstone gneiss metamorphic", None, "dark melts that took up sulphur"),
    "nickellaterite": ("nickel", "ocean-floor old-ultramafic", None, "ocean floor rock weathered in the tropics"),
    "cinnabar": ("nickel", f"{LAVA} {BEDS} ocean-floor schist-slate metamorphic loose", ("Paleozoic",) + YOUNG, "hot springs of young belts"),
    "malachite": ("weathered", HARD + " ocean-floor", None, "weathered copper ore"),
    "tetrahedrite": ("weathered", HARD, None, "copper and silver veins"),
    "cerussite": ("weathered", HARD, None, "weathered lead ore"),
    "smithsonite": ("weathered", HARD, None, "weathered zinc ore, in limestone above all"),
    "wulfenite": ("weathered", HARD, None, "weathered lead ore in dry country"),
    "vanadinite": ("weathered", HARD, None, "weathered lead ore in dry country"),
    "pyrite": ("bauxite", HARD + " evaporite iron-formation", None, "shale, sea-floor lavas, veins"),
    "bauxite": ("bauxite", f"loose limestone basalt flood-basalt {BEDS} granite gneiss metamorphic schist-slate tropical-ground", None, "rock weathered in the tropics, hollows in limestone"),
    # salts and beds
    "halite": ("salts", f"evaporite {BEDS} loose salt-ground", LIFE, "dried-up seas and salt lakes"),
    "gypsum": ("salts", f"evaporite {BEDS} loose salt-ground", LIFE, "dried-up seas and salt lakes"),
    "sylvite": ("salts", f"evaporite {BEDS} loose salt-ground", LIFE, "the last brine of dried-up seas"),
    "phosphorite": ("minerals", f"{BEDS} loose evaporite gabbro-diorite", None, "sea beds rich in life, and guano"),
    "fluorite": ("minerals", HARD, None, "veins near granite and in limestone"),
    "graphite": ("minerals", f"{ALTERED} granite sandstone-shale", None, "coal and black mud baked in mountain belts"),
    "sulfur": ("minerals", f"{LAVA} evaporite {BEDS} loose", YOUNG, "volcanoes, and gypsum eaten by microbes"),
    "alum": ("minerals", f"{LAVA} {BEDS} schist-slate loose", LIFE, "acid volcanic springs, black shale"),
    "borax": ("minerals", f"loose evaporite {LAVA} mixed sandstone-shale limestone salt-ground", ("Cenozoic",), "dry lakes fed by volcanic springs"),
    "saltpeter": ("minerals", f"loose evaporite {BEDS} salt-ground", ("Paleozoic",) + YOUNG, "desert crusts and dry caves"),
    "lapis": ("minerals", "marble limestone gneiss metamorphic schist-slate granite", None, "marble baked by granite"),
    # gems and stones
    "quartz": ("gems", f"{HARD}", None, "veins and pegmatite"),
    "garnet": ("gems", f"{ALTERED} granite limestone loose", None, "schist, gneiss and baked limestone"),
    "beryl": ("gems", f"granite gneiss schist-slate metamorphic rhyolite-tuff", None, "pegmatite"),
    "diamond": ("gems", f"{HARD} loose", None, "kimberlite pipes in the oldest crust, and gravel"),
    "tourmaline": ("gems", "granite gneiss schist-slate metamorphic", None, "pegmatite"),
    "sapphire": ("gems", f"basalt flood-basalt {ALTERED} loose granite", None, "young basalt, marble, syenite"),
    "ruby": ("gems", f"basalt flood-basalt {ALTERED} loose ocean-floor", None, "marble, young basalt, dark gneiss"),
    "topaz": ("gems", "granite rhyolite-tuff gneiss schist-slate metamorphic", None, "pegmatite, rhyolite"),
    "peridot": ("gems", "basalt flood-basalt ocean-floor", None, "basalt with pieces of the mantle"),
    "emerald": ("gems", f"schist-slate gneiss metamorphic old-ultramafic greenstone granite sandstone-shale mixed limestone", None, "pegmatite against dark schist; Colombia's black shale"),
    "spinel": ("gems", f"marble gneiss metamorphic limestone loose", None, "marble of mountain roots"),
    "marble": ("stones", "marble limestone metamorphic schist-slate gneiss", None, "limestone baked in mountain belts"),
    "kaolin": ("stones", "granite rhyolite-tuff sandstone-shale mixed loose gneiss metamorphic tropical-ground", None, "rotted granite and the clay washed from it"),
    "flint": ("stones", "chalk limestone mixed", ("Paleozoic",) + YOUNG, "chalk and limestone"),
    "kyanite": ("stones", "schist-slate gneiss metamorphic", None, "mountain roots under high pressure"),
    "travertine": ("stones", f"limestone loose mixed {LAVA} marble", None, "warm springs from limestone"),
    "obsidian": ("stones", "rhyolite-tuff andesite", ("Cenozoic",), "young rhyolite; glass does not last"),
}

# Rules that hold for some ores only.
# Copper basins of the Proterozoic have been baked a little since, and the world map calls such beds metamorphic: the Copperbelt, the Kalahari, Udokan.
# Copper in beds is named there 3.3 (Neoproterozoic) and 1.4 times (older) as often as by chance, on beds nobody calls baked 1.4 times (EA-0438).
BAKED_SINCE = {"sediment": ("metamorphic schist-slate marble", ("older Proterozoic", "Neoproterozoic"))}
NOT_UNDER_ICE = ("nickellaterite",)        # the tropical soil that holds it was scraped off by the last ice sheets
OLD_CRUST = ("diamond",)                   # pipes that carry diamonds rose only through crust unbroken for a thousand million years
OLD_CRUST_LAST_BROKEN = ("Cratonic", "Grenvillian", "Picuris", "Yavapai", "Trans Hudson", "Wopmay", "Birimian", "Limpopo")
WASHED_OUT = ("placertin", "placergold", "platinum", "garnet", "sapphire", "ruby", "spinel")     # loose ground holds it only below rock that does
WASHED_KM = 60                             # as far as rivers carry heavy grains in any amount; the side they flow to is not looked at
SMALL_BODIES = ("chromite", "pentlandite", "nickellaterite", "platinum", "beryl", "tourmaline", "topaz", "emerald")     # held by bodies often too small for any map
SMALL_BODIES_KM = 30                       # so the ground this near a mapped one may hold them too
FRIENDS = {"silver": ("galena", "gold"), "platinum": ("chromite",)}          # mostly found in the same ore or the same rock: their places count half
IN_BEDS = ("halite", "gypsum", "phosphorite")          # beds of a whole sea lie under whole regions, so more of a region may be likely
ONLY_A_PATTERN = ("sylvite",)              # potash falls out last, so most salt beds hold none: without two known places near, the rock makes nothing likely
ASKS_ITS_REGION = ("cassiterite", "placertin")          # tin keeps to a few provinces of the world, though granite of the same name and age lies everywhere: a searched region without tin speaks against it. For other ores it hid real belts (CHECKS.md)
NOT_FORETOLD = ("bauxite", "diamond", "kaolin", "saltpeter", "vanadinite", "lapis")          # their rock does not tell where they are (CHECKS.md): likely only where named

NO_ROCK_TELLS = ("meteoriciron",)          # it fell from the sky: it has named places but no map


def holds(ore, family, era):
    """Can rock of this family and era hold the ore?"""
    _, families, eras, _ = ORES[ore]
    baked, baked_eras = BAKED_SINCE.get(ore, ("", ()))
    return family in families.split() and (eras is None or era in eras) or family in baked.split() and era in baked_eras
