"""Known places: brings together what Claude, Codex and Gemini each named from memory. The rules are in README.md beside this file.

Writes known-places/<topic>.json, the one list of each topic. Places a written source confirms come from confirmed-places.json.
Usage: read_known_places.py [coal iron ...]
"""
import csv, io, json, math, statistics, sys

from known_places import BELT_KM, HERE, KNOWN_PLACES, is_known
from layers import RESEARCH
from ores import ORES

sys.stdout.reconfigure(encoding="utf8")

ANSWERS = RESEARCH / "ore-places-2026-12-15"          # the questions, and each model's answers
SECOND_ROUND = RESEARCH / "ore-places-2026-12-18"     # the same for Greenland, Antarctica and the small islands, which the first questions passed over
CONFIRMED = HERE / "confirmed-places.json"
TOPICS = sorted({topic for topic, *_ in ORES.values()} | {"coal"})
MODELS = ("claude", "codex", "gemini")
SAME_KM = 75                       # two middles this near are one place; large places may lie half their radii apart
# Names that a word list of the game would misread: marble "of the Red Sea hills" is not red (src/RealOres/README.md, rule 5).
RENAMED = {"Atbara and Red Sea hills marble, white grey": "Atbara and eastern hills marble, white grey"}
SURE = {"high": 0, "medium": 1, "low": 2}


def text_of(path):
    raw = path.read_bytes()
    return raw.decode("utf-16") if raw[:2] in (b"\xff\xfe", b"\xfe\xff") else raw.decode("utf-8-sig")


def read_answers(model, topic, answers=ANSWERS):
    """(places, rows that cannot be read) of one model."""
    places, unread = [], 0
    for file in sorted((answers / model).glob(f"{topic}.*.csv")):
        for row in csv.reader(io.StringIO(text_of(file)), delimiter=";"):
            row = [field.strip() for field in row]
            if not row or row[0] in ("ore", "none"):
                continue
            try:
                ore, country, _, name, lat, lon, radius, size, sure = row
                places.append({"model": model, "ore": ore, "country": country, "name": RENAMED.get(name, name), "lat": float(lat), "lon": float(lon),
                               "radius": float(radius), "size": int(size), "sure": SURE[sure]})
            except (ValueError, KeyError):
                unread += 1
    return places, unread


def kilometres(a, b):
    la, lb, lon = math.radians(a["lat"]), math.radians(b["lat"]), math.radians(a["lon"] - b["lon"])
    return 6371 * math.acos(max(-1, min(1, math.sin(la) * math.sin(lb) + math.cos(la) * math.cos(lb) * math.cos(lon))))


def is_same(a, b):
    return a["ore"] == b["ore"] and kilometres(a, b) <= max(SAME_KM, (a["radius"] + b["radius"]) / 2)


def bring_together(answers):
    """Groups of answers that mean one place: at most one of each model, all near each other. The greatest places choose first, then the surest."""
    groups = []
    for a in sorted(answers, key=lambda a: (-a["size"], a["sure"], MODELS.index(a["model"]))):
        fitting = [g for g in groups if all(b["model"] != a["model"] and is_same(a, b) for b in g)]
        if fitting:
            min(fitting, key=lambda g: kilometres(g[0], a)).append(a)
        else:
            groups.append([a])
    return groups


def who_names(group, answers):
    """The models that name this place. One wide answer, such as "Longyearbyen-Svea", names every place inside it."""
    return sorted({a["model"] for a in answers if is_same(group[0], a)} | {a["model"] for a in group})


def as_place(group, answers):
    """One place, in the middle of what its models said."""
    middle = lambda key: statistics.median(a[key] for a in group)
    lons = [a["lon"] for a in group]
    if max(lons) - min(lons) > 180:                        # 179.9 and -179.9 meet at 180, not at 0
        lons = [lon % 360 for lon in lons]
    lon = statistics.median(lons)
    return {"ore": group[0]["ore"], "country": group[0]["country"], "name": group[0]["name"], "lat": round(middle("lat"), 2),
            "lon": round(lon - 360 if lon > 180 else lon, 2), "radius": round(middle("radius")), "size": round(middle("size")),
            "models": who_names(group, answers), "sure": min(a["sure"] for a in group)}


def with_second_round(places, answers):
    """Known places of the second round that the first has not got. They take the place of what one model alone said of the same place."""
    for new in [p for p in (as_place(g, answers) for g in bring_together(answers)) if is_known(p)]:
        if not any(is_known(p) and is_same(p, new) for p in places):
            places = [p for p in places if is_known(p) or p["radius"] > BELT_KM or not is_same(p, new)] + [new]
    return places


def with_confirmed(places, confirmed):
    """A written source outranks what one model said of the same place; what two models say stands beside it."""
    for c in confirmed:
        places = [p for p in places if is_known(p) or p["radius"] > BELT_KM or not is_same(p, c)] + [{**c, "models": ["source"], "sure": 0}]
    return places


def main():
    confirmed = json.loads(CONFIRMED.read_text(encoding="utf8"))["places"]
    unknown = set(sys.argv[1:]) - set(TOPICS)
    if unknown:
        sys.exit(f"no topic {', '.join(unknown)}; topics are {', '.join(TOPICS)}")
    for topic in sys.argv[1:] or TOPICS:
        answers = []
        for model in MODELS:
            places, unread = read_answers(model, topic)
            print(f"{topic}, {model}: {len(places)} places, {unread} rows unreadable")
            answers += places
        own = {row["ore"] for row in answers}
        places = with_second_round([as_place(g, answers) for g in bring_together(answers)], [a for model in MODELS for a in read_answers(model, topic, SECOND_ROUND)[0]])
        places = with_confirmed(places, [c for c in confirmed if c["ore"] in own])
        places.sort(key=lambda p: (p["ore"], p["country"], p["name"], p["lat"], p["lon"]))
        KNOWN_PLACES.mkdir(exist_ok=True)
        lines = ",\n".join(json.dumps(p, ensure_ascii=False) for p in places)
        (KNOWN_PLACES / f"{topic}.json").write_text(f'{{"source": "named from memory by Claude, Codex and Gemini, December 2026; model \\"source\\": confirmed by a written source", "places": [\n{lines}\n]}}\n',
                                                    encoding="utf8", newline="\n")
        print(f"{topic}: {sum(map(is_known, places))} known places, {len(places) - sum(map(is_known, places))} named by one")


if __name__ == "__main__":
    main()
