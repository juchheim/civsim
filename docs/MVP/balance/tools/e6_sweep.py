#!/usr/bin/env python3
"""E6 refit sweep (adapted from e7_sweep.py): one stock-AI Industry match at a given Discovery (E6) era base, in a scratch copy of the content (the real content is untouched).
  python3 docs/MVP/balance/tools/e7_sweep.py BASE SEED MINUTES SCRATCH_DIR
Rewrites eras.yaml's E6 base_cost and scales every explicit E6 row cost (the eight D9 doubled late rows) by BASE over the content's current E7 base, builds a pack with `--out`, runs
`discovery-match --mode industry`, and prints each civilization's KEY-6 and KEY-7 seasons and the minutes between (four seasons make a minute).
Needs the CLI and the harness built in Release (dotnet build CivSim.slnx -c Release)."""
import glob, os, re, shutil, subprocess, sys

base, seed, minutes, scratch = int(sys.argv[1]), sys.argv[2], sys.argv[3], os.path.abspath(sys.argv[4])
root = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..', '..'))
shutil.rmtree(scratch, ignore_errors=True)
shutil.copytree(os.path.join(root, 'content'), os.path.join(scratch, 'content'))
eras = os.path.join(scratch, 'content', 'registries', 'eras.yaml')
t = open(eras).read()
current = int(re.search(r'\{id: 6, name: Discovery, base_cost: (\d+)', t).group(1))
t, n = re.subn(r'(\{id: 6, name: Discovery, base_cost: )\d+', r'\g<1>%d' % base, t)
assert n == 1
open(eras, 'w').write(t)
scale = base / float(current)   # the content's own E6 base
for f in glob.glob(os.path.join(scratch, 'content', 'catalog', '*.yaml')):
    txt = open(f).read()
    parts = re.split(r'(\n(?=  - id: ))', txt)
    out = []
    for b in parts:
        if re.search(r'\n    era: 6\n', b) and 'cost_reason:' in b:
            b = re.sub(r'(\n    cost: )(\d+)', lambda m: m.group(1) + str(int(round(int(m.group(2)) * scale))), b, count=1)
        out.append(b)
    open(f, 'w').write(''.join(out))
pack = os.path.join(scratch, 'e6.pack')
env = dict(os.environ, DOTNET_ROOT='/opt/homebrew/opt/dotnet/libexec')
subprocess.run(['dotnet', 'run', '--project', os.path.join(root, 'src/CivSim.Cli'), '-c', 'Release', '--no-build', '--', 'build-pack', '--content', os.path.join(scratch, 'content'), '--out', pack],
               check=True, env=env, cwd=root, stdout=subprocess.DEVNULL)
res = subprocess.run(['dotnet', 'run', '--project', os.path.join(root, 'src/CivSim.Harness'), '-c', 'Release', '--no-build', '--', 'discovery-match', '--pack', pack, '--mode', 'industry',
                      '--minutes', minutes, '--seed', seed], check=True, env=env, cwd=root, capture_output=True, text=True)
open(os.path.join(scratch, 'out.txt'), 'w').write(res.stdout)
rows = []
for line in res.stdout.splitlines():
    m = re.match(r'\s+civ(\d) (\w+): KEY-5 s(-?\d+) KEY-6 s(-?\d+) KEY-7 s(-?\d+) KEY-8 s(-?\d+)', line)
    if m:
        k6, k7 = int(m.group(4)), int(m.group(5))
        rows.append((int(m.group(1)), m.group(2), k6, k7, (k7 - k6) / 4.0 if k6 >= 0 and k7 >= 0 else None))
for c, name, k6, k7, mins in rows:
    print(f'base {base} seed {seed} civ{c} {name}: KEY-6 s{k6} KEY-7 s{k7} -> ' + (f'{mins:.1f} min' if mins is not None else 'unfinished'))
