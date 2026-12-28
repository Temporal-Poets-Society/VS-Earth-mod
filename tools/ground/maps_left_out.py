"""Maps of Macrostrat that Earth does not use, because their makers forbid commercial use or copying (EA-0437).

Macrostrat gives all of its maps out as CC BY 4.0, but the maker's own page decides: any non-commercial wording there keeps a map out.
Every tool that reads Macrostrat's tiles drops these with is_left_out, and every tool that reads what was made of them asks refuse first.
"""

LEFT_OUT = {
    190: "Geological Map of Africa 1:10M, CGMW and BRGM 2016: for personal, teaching, research or non-commercial use only",
    1087: "Geological Map of South America 1:5M, CGMW with the surveys of Colombia and Brazil 2019: no copying without permission",
    41: "Geologic map of South Africa 1:1M, Council for Geoscience: for personal, non-commercial use only",
    125: "Mapa Geologico de Colombia 2015, Servicio Geologico Colombiano: no copying without permission",
}


class LeftOutMapRead(Exception):
    pass


def is_left_out(source):
    return int(source) in LEFT_OUT


def refuse(sources, where):
    """Fails if any of these Macrostrat source numbers must not be used."""
    found = sorted({int(source) for source in sources} & set(LEFT_OUT))
    if found:
        raise LeftOutMapRead(f"{where} holds maps that Earth must not use: " + "; ".join(f"Macrostrat {source}, {LEFT_OUT[source]}" for source in found))
