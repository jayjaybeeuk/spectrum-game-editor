"""Runs verify_scroll.py with the enemies at every height, in parallel, and reports the worst case.

usage: sweep_heights.py LABEL PROJECT.json GAME.sym SNAPSHOT [verify_scroll options]"""
import os
import re
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor

CHECK = os.path.join(os.path.dirname(os.path.abspath(__file__)), "verify_scroll.py")


def run(y):
    out = subprocess.run([sys.executable, CHECK, *sys.argv[2:], "--enemy-y", str(y), "--steps", "9"],
                         capture_output=True, text=True)
    text = out.stdout + out.stderr
    margin = re.search(r"beam returns: (-?\d+)", text)
    problem = None if out.returncode == 0 else next((l.strip() for l in text.splitlines() if "FAIL" in l), text[-200:])
    return y, int(margin[1]) if margin else None, problem


with ThreadPoolExecutor(int(os.environ.get("SWEEP_WORKERS", 0)) or max(2, (os.cpu_count() or 4) - 2)) as pool:
    results = list(pool.map(run, range(0, 89, 2)))
bad = [r for r in results if r[2]]
margins = [(m, y) for y, m, _ in results if m is not None]
print(f"{sys.argv[1]}: {len(results) - len(bad)} of {len(results)} heights pass, least margin {min(margins)[0]} T at height {min(margins)[1]}"
      if margins else f"{sys.argv[1]}: no results")
for y, _, problem in bad[:4]:
    print(f"   height {y}: {problem}")
sys.exit(bool(bad))
