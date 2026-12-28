"""Ore blocks and deposit hosts for Earth's added rocks, copied from the vanilla rock each one stands in for.

Earth adds full vanilla-family rocks (patches ground-*-rock.json) that vanilla's ores and deposits do not know. A rock
gets exactly what its stand-in has, so a region keeps the ores it had when it used the stand-in:

    gneiss    <- slate        (regional geology showed gneiss as slate before)
    schist    <- phyllite     (likewise)
    quartzite <- sandstone
    dolostone <- limestone    (its ore blocks in ground-dolostone-ores.json)

Writes assets/earth/patches/ground-rocks-ores.json (ore, loose ore and crystallized ore variants) and
ground-rocks-deposits.json (each vanilla deposit whose host list names the stand-in also names the rock, with the
same grades). Deposits that name a single host rock (marble in slate) are left alone.

Also writes galena-crystalline-ores.json: galena and its silver in crystalline rock, which vanilla's galena never names
as a host (EA-0174, decision 0102). Granite, slate, phyllite, gneiss and schist get galena's ore, loose-ore and item
variants, copied from shale's, with the grades vanilla gives sphalerite, galena's companion ore, in the same rock (gneiss
and schist: their stand-ins'); its silver keeps vanilla's two grades. Only the blocks and items: the deposit hosts are
added while the game runs, in the worlds whose rules say so (src/Ores/VanillaOreHosts.cs).

And malachite-copper-ores.json: malachite in sandstone, shale, conglomerate, granite and andesite (sediment-hosted and
porphyry copper, EA-0189, decision 0120), copied from limestone's, with the grades vanilla gives malachite in marble (poor
to rich). Likewise blocks and items only; VanillaOreHosts adds the hosts.

And real-ores-rocks.json: the ore blocks that the real ores need (src/RealOres, assets/earth/config/ore-types) in rocks that have
none of that ore yet, copied from a rock that has it in most of the kind's grades. Made apart, with the word real-ores, after
the other files; run it again when a kind gets a new host.

    python -P tools/make_rock_ore_patches.py [vanilla assets dir]   (default %APPDATA%/Vintagestory/assets)
    python -P tools/make_rock_ore_patches.py real-ores [vanilla assets dir]
"""
import fnmatch, glob, itertools, json, os, re, sys
import json5

ROCKS = {"gneiss": "slate", "schist": "phyllite", "quartzite": "sandstone", "dolostone": "limestone"}
GUARD = {
    "dolostone": [{"modid": "geoaddons", "invert": True}],
    "_": [{"modid": "geoaddons", "invert": True}, {"modid": "advancedgeology", "invert": True}],
}
# travertine lies in limestone alone; Earth lets the second, rarer of its two deposits lie in dolostone too (1.23 port, P3f)
TRAVERTINE = ("worldgen/deposits/rock/travertine.json", "/1/attributes")
# where rock is regional Earth lays its own tuff and refuses the game's (decision 0120); elsewhere there are no rocks of Earth to host it
NOT_HOSTED = ["worldgen/deposits/rock/tuff.json"]
# what the stand-in hosts but the rock cannot: quartzite is metamorphosed sandstone, so no coal
EXCLUDE = {"quartzite": ("coal", "lignite", "anthracite")}
ORE_FILES = ["blocktypes/stone/ore-graded.json", "blocktypes/stone/ore-ungraded.json", "blocktypes/stone/ore-gem.json",
             "blocktypes/stone/looseores.json", "itemtypes/resource/ore-graded.json", "itemtypes/resource/crystalizedore-graded.json"]
# galena in crystalline rock (decision 0102); the order is VanillaOreHosts.Galena.Rocks'
GALENA_ROCKS = ["granite", "slate", "phyllite", "gneiss", "schist"]
GALENA_TEMPLATE = "shale"
# malachite in copper rock (decision 0120); the order is VanillaOreHosts.Malachite.Rocks'
MALACHITE_ROCKS = ["sandstone", "shale", "conglomerate", "granite", "andesite"]
MALACHITE_TEMPLATE = "limestone"
MALACHITE_GRADES_FROM = "rock-whitemarble"
GRADES = ["poor", "medium", "rich", "bountiful"]
COVERS = ["free", "snow"]


# the files an ore block and what it drops are named in; Earth's own ores are in the same folders of Earth's assets
REAL_ORE_FILES = ["blocktypes/stone/ore-graded.json", "blocktypes/stone/ore-ungraded.json", "blocktypes/stone/ore-gem.json",
                  "itemtypes/resource/ore-graded.json", "itemtypes/resource/crystalizedore-graded.json"]


def real_ores(survival, earth):
    """For each kind and each of its hosts without a block of the ore: the variants of a rock that has the most of its grades."""
    out, missing = [], {}
    for path in sorted(glob.glob(os.path.join(earth, "config", "ore-types", "*.json"))):
        kind = json.load(open(path, encoding="utf-8"))
        if "{rock}" not in kind["ore"]: continue
        domain, code = kind["ore"].split(":"); ore = code.replace("ore-", "", 1).replace("*-", "").replace("-{rock}", "")
        base = survival if domain == "game" else earth
        whole = {f: json5.load(open(os.path.join(base, f), encoding="utf-8")) for f in REAL_ORE_FILES if os.path.exists(os.path.join(base, f))}
        files = {f: list(whole[f].get("allowedVariants") or []) for f in whole}
        for name in glob.glob(os.path.join(earth, "patches", "*-ores.json")):
            for patch in json.load(open(name, encoding="utf-8")):
                file = patch["file"].split(":")
                if file[0] == domain and file[1] in files and patch["path"].startswith("/allowedVariants/"): files[file[1]].append(patch["value"])
        blocks = [v for f, codes in files.items() if f.startswith("blocktypes") for v in codes]
        grades = kind.get("grades") or [None]
        name = lambda grade, rock: "-".join(p for p in ("ore", grade, ore, rock) if p)
        has = lambda rock: [g for g in grades if any(fnmatch.fnmatch(name(g, rock), v) for v in blocks)]
        bare = [r for r in kind["hosts"] if not has(r)]
        if not bare: continue
        template = max(sorted({v.split("-")[-1] for v in blocks if ore in v.split("-")}), key=lambda rock: len(has(rock)))
        for rock in bare:
            for file, codes in files.items():
                # Earth's own files name the rocks they know; the game's know all
                for i, group in enumerate(whole[file].get("variantgroups", ())):
                    if group["code"] == "rock" and "states" in group and rock not in group["states"] and any(ore in v.split("-") for v in codes):
                        group["states"].append(rock)
                        patch = {"op": "add", "file": f"{domain}:{file}", "path": f"/variantgroups/{i}/states/-", "value": rock, "dependsOn": guard(rock)}
                        if patch not in out: out.append(patch)  # once for all kinds: the game refuses a block it makes twice
                for value in codes:
                    parts = value.split("-")
                    if ore not in parts or template not in parts or grades[0] and not set(parts) & {"*", *grades}: continue
                    patch = {"op": "add", "file": f"{domain}:{file}", "path": "/allowedVariants/-", "value": swap(value, template, rock), "dependsOn": guard(rock)}
                    if patch not in out: out.append(patch)
            missing.setdefault(ore, set()).add(rock)
    print("real ores:", len(out), "variants;", "; ".join(f"{o} in {', '.join(sorted(r))} " for o, r in missing.items()))
    return out


def variants(survival, file):
    """The file's allowed variants by name: game 1.23 lists the loose ores as patterns, "@looseores-alum-(claystone|shale)-.*", whose
    end is the cover, free or snow."""
    out = []
    for code in json5.load(open(os.path.join(survival, file), encoding="utf-8"))["allowedVariants"]:
        if not code.startswith("@"):
            out.append(code)
            continue
        if not re.fullmatch(r"@looseores-\w+-\([\w|]+\)-\.\*", code): sys.exit(f"{file}: a pattern of a new form, {code}")
        parts = code[1:].replace(".*", "(" + "|".join(COVERS) + ")").split("-")
        out += ["-".join(p) for p in itertools.product(*(p.strip("()").split("|") for p in parts))]
    return out


def guard(rock):
    return GUARD.get(rock, GUARD["_"])


def swap(code, src, dst):
    parts = code.split("-")
    return "-".join(dst if p == src else p for p in parts) if src in parts else None


def main():
    real_only = "real-ores" in sys.argv
    if real_only: sys.argv.remove("real-ores")
    assets = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.environ["APPDATA"], "Vintagestory", "assets")
    survival = os.path.join(assets, "survival")
    here = os.path.dirname(os.path.abspath(__file__))
    patches = os.path.join(here, "..", "assets", "earth", "patches")

    def write(name, items):
        with open(os.path.join(patches, name), "w", encoding="utf-8", newline="\n") as out:
            out.write("[\n" + ",\n".join("  " + json.dumps(p, ensure_ascii=False) for p in items) + "\n]\n")

    if real_only:
        write("real-ores-rocks.json", real_ores(survival, os.path.join(here, "..", "assets", "earth")))
        return

    ores, dolostone = [], []
    for f in ORE_FILES:
        allowed = variants(survival, f)
        for rock, src in ROCKS.items():
            for code in allowed:
                new = swap(code, src, rock)
                if new is None or new in allowed or any(x in new for x in EXCLUDE.get(rock, ())):
                    continue
                if rock == "dolostone": dolostone.append(("game:" + f, new))
                else: ores.append({"op": "add", "file": "game:" + f, "path": "/allowedVariants/-", "value": new, "dependsOn": guard(rock)})
    # dolostone's keep their own file: Geology Additions brings the rock itself
    write("ground-dolostone-ores.json", [{"op": "add", "file": f, "path": "/allowedVariants/-", "value": new, "dependsOn": guard("dolostone")} for f, new in dolostone])

    deposits, skipped = [], []
    for path in sorted(glob.glob(os.path.join(survival, "worldgen", "deposits", "**", "*.json"), recursive=True)):
        rel = os.path.relpath(path, survival).replace("\\", "/")
        if rel in NOT_HOSTED: continue
        data = json5.load(open(path, encoding="utf-8"))

        def walk(node, pointer):
            if isinstance(node, dict):
                inb = node.get("inblock")
                if isinstance(inb, dict):
                    hosts = inb.get("allowedVariants")
                    if isinstance(hosts, list):
                        for rock, src in ROCKS.items():
                            if src in hosts and rock not in hosts and not any(x in rel for x in EXCLUDE.get(rock, ())):
                                deposits.append({"op": "add", "file": "game:" + rel, "path": pointer + "/inblock/allowedVariants/-", "value": rock, "dependsOn": guard(rock)})
                    elif (rel, pointer) == TRAVERTINE:
                        deposits.append({"op": "add", "file": "game:" + rel, "path": pointer + "/inblock", "value": {"code": "rock-*", "name": "rock", "allowedVariants": ["limestone", "dolostone"]}, "dependsOn": guard("dolostone")})
                    elif inb.get("code", "").startswith("rock-") and inb["code"][5:] in ROCKS.values():
                        skipped.append(f"{rel}{pointer}: only {inb['code']}")
                for key, value in node.items():
                    for rock, src in ROCKS.items():
                        if key == "rock-" + src and "rock-" + rock not in node and not any(x in rel for x in EXCLUDE.get(rock, ())):
                            deposits.append({"op": "add", "file": "game:" + rel, "path": pointer + "/rock-" + rock, "value": value, "dependsOn": guard(rock)})
                    walk(value, pointer + "/" + key)
            elif isinstance(node, list):
                for i, value in enumerate(node):
                    walk(value, pointer + "/" + str(i))
        walk(data, "")

    write("ground-rocks-ores.json", ores)
    write("ground-rocks-deposits.json", deposits)

    # galena and its silver in crystalline rock: shale's variants, galena's grades from sphalerite in the same rock
    sphal = json5.load(open(os.path.join(survival, "worldgen", "deposits", "metalore", "sphalerite.json"), encoding="utf-8"))
    sphal_grades = sphal[0]["attributes"]["placeblock"]["allowedVariantsByInBlock"]
    galena = []
    for rock in GALENA_ROCKS:
        grades = sphal_grades["rock-" + ROCKS.get(rock, rock)]
        for f in ORE_FILES:
            allowed = variants(survival, f)
            for code in allowed:
                parts = code.split("-")
                if GALENA_TEMPLATE not in parts or not ({"galena", "galena_nativesilver"} & set(parts)):
                    continue
                if "galena" in parts and any(g in parts for g in GRADES) and not any(g in parts for g in grades):
                    continue
                new = swap(code, GALENA_TEMPLATE, rock)
                if new in allowed:
                    sys.exit(f"vanilla already has {new}: decision 0102 needs a look")
                galena.append({"op": "add", "file": "game:" + f, "path": "/allowedVariants/-", "value": new, "dependsOn": guard(rock)})
    write("galena-crystalline-ores.json", galena)

    # malachite in copper rock: limestone's variants, the grades vanilla gives malachite in marble
    mal = json5.load(open(os.path.join(survival, "worldgen", "deposits", "metalore", "malachite.json"), encoding="utf-8"))
    mal_grades = mal[0]["attributes"]["placeblock"]["allowedVariantsByInBlock"][MALACHITE_GRADES_FROM]
    malachite = []
    for rock in MALACHITE_ROCKS:
        for f in ORE_FILES:
            allowed = variants(survival, f)
            for code in allowed:
                parts = code.split("-")
                if MALACHITE_TEMPLATE not in parts or "malachite" not in parts:
                    continue
                if any(g in parts for g in GRADES) and not any(g in parts for g in mal_grades):
                    continue
                new = swap(code, MALACHITE_TEMPLATE, rock)
                if new in allowed:
                    sys.exit(f"vanilla already has {new}: decision 0120 needs a look")
                malachite.append({"op": "add", "file": "game:" + f, "path": "/allowedVariants/-", "value": new, "dependsOn": guard(rock)})
    write("malachite-copper-ores.json", malachite)
    print(f"ore variants: {len(ores)}; deposit hosts: {len(deposits)} ({', '.join(f'{r} {sum(1 for p in deposits if p['value'] == r or p['path'].endswith(r))}' for r in ROCKS)})")
    per_rock = {r: sum(1 for p in galena if r in p["value"].split("-")) for r in GALENA_ROCKS}
    print("galena in crystalline rock:", len(galena), "variants", per_rock)
    print("malachite in copper rock:", len(malachite), "variants", {r: sum(1 for p in malachite if r in p["value"].split("-")) for r in MALACHITE_ROCKS})
    for s in skipped:
        print("left alone:", s)


if __name__ == "__main__":
    main()
