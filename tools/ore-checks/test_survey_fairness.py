"""Puts survey bias back and sees the check find it. No data files needed: a made-up world of 8 countries."""
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).parent))
import survey_fairness as f
from land_grid import COLS, ROWS, Land

failed = 0


def check(what, ok, seen=""):
    global failed
    failed += not ok
    print(("ok   " if ok else "FAIL ") + what + (f" ({seen})" if seen != "" else ""))


# Eight countries side by side, two to a continent; the first of each pair was searched, the second was not.
codes = [None] + [f"C{i}" for i in range(8)]
country = np.zeros((ROWS, COLS), int)
for i in range(8):
    country[600:1100, 200 + 300 * i:500 + 300 * i] = i + 1
land = Land(country, codes, {f"C{i}": f.CONTINENTS[i // 2] for i in range(8)})
searched = (country % 2 == 1) & (country > 0)
strips = f.border_strips(searched, land)
check("every border has its searched side first", len(strips) == 7 and all(int(n[1]) % 2 == 0 for n, _, _ in strips), len(strips))

draw = np.random.default_rng(7)
geology = np.round(draw.random((ROWS, COLS)), 1) * (1 + country % 3)          # countries differ in their geology
fair = f.measure(3 * geology + 1, geology, searched, strips, land)
check("a map drawn from geology alone passes, though its countries differ", f.verdict(fair) == "pass", f.verdict(fair))

biased = f.measure((3 * geology + 1) * (1 + 0.3 * searched), geology, searched, strips, land)
check("FAULT 30 % more ore where people searched fails", "searched land" in f.verdict(biased) and "borders" in f.verdict(biased),
      f"{biased['searched']:.2f}, borders {biased['middle_border']:.2f}")

moved = (3 * geology + 1) * np.where(searched & (draw.random((ROWS, COLS)) < 0.5), 1.8, np.where(searched, 0.2, 1))
check("finds that only move ore about inside searched land pass", f.verdict(f.measure(moved, geology, searched, strips, land)) == "pass")

rich = (3 * geology + 1) * np.where((country == 1) | (country == 2), 1.3, 1)
seen = f.verdict(f.measure(rich, geology, searched, strips, land))
check("FAULT a continent favoured as a whole fails", "North America" in seen, seen)
print(f"{'FAILED' if failed else 'passed'}: {failed} failed")
sys.exit(1 if failed else 0)
