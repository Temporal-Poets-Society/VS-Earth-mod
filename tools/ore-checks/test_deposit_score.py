"""Puts known faults back and sees the deposit score find them. No data files needed: a made-up world of 40 countries."""
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).parent))
import deposit_score as s

failed = 0


def check(what, ok, seen=""):
    global failed
    failed += not ok
    print(("ok   " if ok else "FAIL ") + what + (f" ({seen})" if seen != "" else ""))


# Land between 50 N and 50 S: 40 countries in a 10 x 4 block pattern; one belt per country is richer.
codes = [None] + [f"C{i:02d}" for i in range(40)]
country = np.zeros((s.ROWS, s.COLS), int)
for i in range(40):
    r, c = 400 + 250 * (i // 10), 300 * (i % 10)
    country[r:r + 250, c:c + 300] = i + 1
land = s.Land(country, codes, {c: "Elsewhere" for c in codes if c})
belt = np.zeros((s.ROWS, s.COLS), bool)
belt[:, ::10] = True                                   # a tenth of every country
draw = np.random.default_rng(7)


def deposits(per_country, on_belt):
    """Deposits in every country, on its belt or anywhere."""
    out = []
    for i in range(40):
        r, c = 400 + 250 * (i // 10), 300 * (i % 10)
        for _ in range(per_country):
            col = c + (10 * draw.integers(0, 30) if on_belt else draw.integers(0, 300))
            out.append({"lat": 90 - (r + draw.integers(0, 250) + 0.5) / 10, "lon": (col + 0.5) / 10 - 180})
    return out


known = deposits(12, on_belt=True)
right = s.measure(belt * 1.0, known, land)
check("a map that shows the belt scores 0.95", abs(right["test"] - 0.95) < 0.001, f"{right['test']:.3f}")
check("... and passes", s.verdict(right, 0.5) == "pass", s.verdict(right, 0.5))

blind = s.measure(draw.random((s.ROWS, s.COLS)), known, land)
check("FAULT a random map scores chance and fails", abs(blind["test"] - 0.5) < 0.05 and "score" in s.verdict(blind, None), f"{blind['test']:.3f}")
flat = s.measure(np.ones((s.ROWS, s.COLS)), known, land)
check("FAULT one value everywhere scores exactly chance, not better by its ties", abs(flat["test"] - 0.5) < 1e-9, f"{flat['test']:.3f}")
check("FAULT a map upside down fails", "score" in s.verdict(s.measure(1.0 - belt, known, land), None))
check("FAULT a map no better than host rock fails", "not better than host rock" in s.verdict(right, right["test"] - 0.05))

# A recipe fitted to the countries it was worked on: it knows their deposits and nothing of the others.
fitted = np.zeros((s.ROWS, s.COLS))
for row, col, code in s.cells_of(known, land):
    if not s.is_test_country(code):
        fitted[row, col] = 1
learnt = s.measure(fitted, known, land)
check("FAULT a map learnt from its own deposits is found out by the test countries", learnt["work"] > 0.95 and "score" in s.verdict(learnt, None),
      f"work {learnt['work']:.2f}, test {learnt['test']:.2f}")

# One country with 3,000 deposits on its belt, the others anywhere: it must not carry the type.
big = next(i for i in range(40) if s.is_test_country(codes[i + 1]))
r, c = 400 + 250 * (big // 10), 300 * (big % 10)
many = [{"lat": 90 - (r + draw.integers(0, 250) + 0.5) / 10, "lon": (c + 10 * draw.integers(0, 30) + 0.5) / 10 - 180} for _ in range(3000)]
lopsided = s.measure(belt * 1.0, deposits(12, on_belt=False) + many, land)
check("FAULT one country's 3,000 deposits do not carry a type", "score" in s.verdict(lopsided, None), f"{lopsided['test']:.2f}")

few = [d for d in known if s.cells_of([d], land)[0][2] in [c for c in codes[1:] if s.is_test_country(c)][:4]]
check("four test countries are too few to judge", s.verdict(s.measure(belt * 1.0, few, land), None) == "too few to judge")

home = s.WELL_KNOWN
s.WELL_KNOWN = {"Home": {codes[big + 1]}}
missed = belt.copy()
missed[country == big + 1] = False                     # the map forgets one well-known region
check("FAULT a map that is blank in a well-known region fails there", "richest tenth in Home" in s.verdict(s.measure(missed * 1.0, known, land), None))
s.WELL_KNOWN = home

halves = sum(s.is_test_country(c) for c in codes[1:])
check("the split leaves work and test countries", 10 < halves < 30, halves)
print(f"{'FAILED' if failed else 'passed'}: {failed} failed")
sys.exit(1 if failed else 0)
