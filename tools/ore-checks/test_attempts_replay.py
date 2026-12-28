"""Puts known faults back and sees the replay find them; the arithmetic against a plain draw-by-draw loop."""
import random, sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).parent))
import attempts_replay as r
import game_json

failed = 0


def check(what, ok, seen=""):
    global failed
    failed += not ok
    print(("ok   " if ok else "FAIL ") + what + (f" ({seen})" if seen != "" else ""))


def deposit(tries, **other):
    return {"code": "test", "tries": tries, "map": False, "contrast": 1.0, "sub": 0.0, "height_scaled": True, "vanilla": False, **other}


draw = random.Random(7)
for wanted in (0.004, 0.31, 1.37, 12.5):
    chunks, made = 300_000, 0
    for _ in range(chunks):
        tries = int(wanted)
        tries += draw.randrange(100) < 100 * (wanted - tries)
        made += tries
    want = float(r.tries_made(wanted))
    check(f"{wanted} tries: the formula is the loop's mean", abs(made / chunks / want - 1) < 0.03, f"{made / chunks:.4f}, {want:.4f}")

bad = r.replay([deposit(0.004)], True)[0]
check("FAULT whole-percent rounding: 0.004 tries become 0.01", not bad["ok"] and abs(bad["ratio"] - 2.5) < 0.01, f"{bad['ratio']:.2f}")
check("... but vanilla's own rounding is kept as vanilla's total", r.replay([deposit(0.004, vanilla=True)], True)[0]["ok"])
bad = r.replay([deposit(5.0)], False)[0]
check("FAULT world height: four times the ore at 1:10", not bad["ok"] and bad["style"] == "1:10" and abs(bad["ratio"] - 4) < 0.01, f"{bad['ratio']:.2f}")
check("... and Earth's depth rule takes it out", r.replay([deposit(5.0)], True)[0]["ok"])
bad = r.replay([deposit(0.1, map=True)], True)[0]
check("FAULT a rare deposit on an ore map rounds up most in poor land", not bad["ok"] and bad["ratio"] > 1, f"{bad['ratio']:.2f} at {bad['land']}")

mean = [(r.ore_map(rate, 1.0, 0.0) * np.arange(256) / 255).sum() for rate in (0.25, 1, 4)]
check("the map's mean follows the land's rate", abs(mean[0] / mean[1] - 0.25) < 0.03 and abs(mean[2] / mean[1] - 4) < 0.15,
      ", ".join(f"{m:.4f}" for m in mean))

loose = game_json.loads("[ { code: \"a//b\", // note\n triesPerChunk: 1.5, x: ['p', 'q',], /* , } */ }, ]")
check("the game's loose JSON is read", loose == [{"code": "a//b", "triesPerChunk": 1.5, "x": ["p", "q"]}], loose)
print(f"{'FAILED' if failed else 'passed'}: {failed} failed")
sys.exit(1 if failed else 0)
