#!/usr/bin/env python3
"""WP-E7-14 large sample: many stock-AI Industry matches in parallel, then the acceptance numbers.
  python3 docs/MVP/balance/tools/e7_sample.py FIRST_SEED COUNT MINUTES OUT_DIR [WORKERS]
Runs `discovery-match --mode industry --e7-stats` on civsim.pack for seeds FIRST_SEED .. FIRST_SEED+COUNT-1 (four AI civilizations a seed), keeps each match's output in OUT_DIR,
and prints the aggregate: KEY-7 to KEY-8 minutes (N-T1), unfinished seats, pollution's share of deaths (N-T5), epidemic share (N-T7), strikes, busts, secessions (N-T6),
dry coal camps (N-T2), tick time and figures (B7-12). Build Release first."""
import concurrent.futures, os, re, statistics, subprocess, sys

first, count, minutes, out = int(sys.argv[1]), int(sys.argv[2]), sys.argv[3], os.path.abspath(sys.argv[4])
workers = int(sys.argv[5]) if len(sys.argv) > 5 else 9
root = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..', '..'))
os.makedirs(out, exist_ok=True)
env = dict(os.environ, DOTNET_ROOT='/opt/homebrew/opt/dotnet/libexec')

def run(seed):
    path = os.path.join(out, f'seed{seed}.txt')
    if not os.path.exists(path) or 'e7stats dominion' not in open(path).read():
        res = subprocess.run(['dotnet', 'run', '--project', os.path.join(root, 'src/CivSim.Harness'), '-c', 'Release', '--no-build', '--', 'discovery-match', '--pack', os.path.join(root, 'civsim.pack'),
                              '--mode', 'industry', '--minutes', minutes, '--seed', str(seed), '--e7-stats'], env=env, cwd=root, capture_output=True, text=True)
        open(path, 'w').write(res.stdout)
    return seed

with concurrent.futures.ThreadPoolExecutor(workers) as pool:
    for done in pool.map(run, range(first, first + count)):
        print('done', done, flush=True)

mins, unfinished, seats = [], 0, 0
share, epi, strikes, busts, secs, dry, camps, firedamp = [], [], [], [], [], 0, 0, []
mspt, maxfig, winners = [], [], 0
for seed in range(first, first + count):
    text = open(os.path.join(out, f'seed{seed}.txt')).read()
    for m in re.finditer(r'\s+civ(\d) \w+: KEY-5 s(-?\d+) KEY-6 s(-?\d+) KEY-7 s(-?\d+) KEY-8 s(-?\d+)', text):
        seats += 1
        k7, k8 = int(m.group(4)), int(m.group(5))
        if k7 >= 0 and k8 >= 0: mins.append((k8 - k7) / 4.0)
        else: unfinished += 1
    for m in re.finditer(r'e7stats civ\d: deaths=(\d+) Endemic=(\d+) Epidemic=(\d+) .*?share=([\d.]+) %.*?\| strikes=(\d+) firedamp=(\d+) busts=(\d+) secessions=(\d+) .*?coalCamps=(\d+) dry=(\d+)', text):
        deaths, epidemic = int(m.group(1)), int(m.group(3))
        if deaths: epi.append(epidemic / deaths)
        share.append(float(m.group(4)) / 100); strikes.append(int(m.group(5))); firedamp.append(int(m.group(6))); busts.append(int(m.group(7))); secs.append(int(m.group(8)))
        camps += int(m.group(9)); dry += int(m.group(10))
    p = re.search(r'msPerTick=([\d.]+).*maxFigures=(\d+)', text)
    if p: mspt.append(float(p.group(1))); maxfig.append(int(p.group(2)))
    if re.search(r'e7stats dominion: winner=[0-9]', text): winners += 1

def line(name, xs, fmt='{:.2f}'):
    if not xs: return f'{name}: none'
    xs = sorted(xs)
    return f'{name}: n={len(xs)} mean {fmt.format(statistics.mean(xs))} median {fmt.format(xs[len(xs)//2])} min {fmt.format(xs[0])} p10 {fmt.format(xs[len(xs)//10])} p90 {fmt.format(xs[(len(xs)*9)//10])} max {fmt.format(xs[-1])}'
print(f'\nmatches {count}, seats {seats}, finished {len(mins)}, unfinished {unfinished}')
print(line('N-T1 KEY-7 to KEY-8 minutes', mins, '{:.1f}'))
print('N-T1 share inside 30 to 35 minutes: {:.0%}; inside 25 to 40: {:.0%}'.format(sum(30 <= x <= 35 for x in mins) / max(1, len(mins)), sum(25 <= x <= 40 for x in mins) / max(1, len(mins))))
print(line('N-T5 pollution deaths share of a civilization\'s deaths', share, '{:.3%}'))
print(line('N-T7 epidemic share of deaths', epi, '{:.2%}'))
print(line('N-T6 strikes per civilization', strikes, '{:.1f}'))
print(line('N-T6 busts per civilization', busts, '{:.1f}'))
print(line('N-T6 firedamp events per civilization', firedamp, '{:.1f}'))
print(line('N-T6 secessions per civilization', secs, '{:.2f}'))
print(f'N-T2 coal camps {camps}, run dry {dry}')
print(line('B7-12 mean ms per tick (whole match, four civilizations, stats on)', mspt, '{:.2f}'))
print(line('B7-12 peak figures', maxfig, '{:.0f}'))
print(f'N-T10 matches ended by a Dominion winner: {winners}')
