#!/usr/bin/env python3
"""Copies content/ to a scratch directory and promotes every Era-7 draft row to numeric there (costs come from the era formula), so the stock AI can research the E7 rows.
Nothing in the real content changes. Usage:
  python3 docs/MVP/balance/tools/e7_promote_scratch.py SCRATCH_DIR
  dotnet run --project src/CivSim.Cli -c Release -- build-pack --content SCRATCH_DIR/content   # NOTE: writes ./civsim.pack; copy it aside, then rebuild the real one
  dotnet run --project src/CivSim.Harness -c Release -- discovery-match --pack e7num.pack --mode industry --minutes 200 --seed 20261019
(WP-E7-11 diagnostic; WP-E7-13 promotes the rows for real.)"""
import glob, os, re, shutil, sys

dest = sys.argv[1]
src = os.path.join(os.path.dirname(__file__), '..', '..', '..', '..', 'content')
shutil.rmtree(dest, ignore_errors=True)
shutil.copytree(src, os.path.join(dest, 'content'))
n = 0
for f in glob.glob(os.path.join(dest, 'content', 'catalog', '*.yaml')):
    parts = re.split(r'(\n(?=  - id: ))', open(f).read())
    out = []
    for b in parts:
        if re.search(r'\n    era: 7\n', b) and '\n    status: draft\n' in b:
            b = b.replace('\n    status: draft\n', '\n    status: numeric\n', 1); n += 1
        out.append(b)
    open(f, 'w').write(''.join(out))
print('promoted', n, 'rows in', dest)
