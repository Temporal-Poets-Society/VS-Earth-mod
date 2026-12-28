"""Check 2 for both maps a metal could have: the forecast from its rock, and likely ground only where it is named. It decides NOT_FORETOLD in ores.py."""
import numpy as np

from yardstick import ORES_OF, Yardstick, odds, open_tests
from ore_levels import LIKELY

ENOUGH = 20


def main():
    yardstick, tests = Yardstick(), open_tests()
    for metal, ores in ORES_OF.items():
        far = yardstick.far_tests(tests[metal], ores)
        if metal == "coal" or len(far) < ENOUGH:
            continue
        line = []
        for foretold in (True, False):
            levels = np.max([yardstick.rules.of(ore, foretold) for ore in ores], 0)
            found, chance = (x.mean() for x in yardstick.score(levels >= LIKELY, far))
            line.append(f"{'forecast' if foretold else 'named only'} finds {found:.0%}, chance {chance:.0%}, odds {odds(found, chance):.1f}")
        print(f"{metal}: {len(far)} far | {' | '.join(line)}", flush=True)


if __name__ == "__main__":
    main()