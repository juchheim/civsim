#!/usr/bin/env bash
# Builds an opt-in Modern playtest pack by promoting all 66 E8 rows in a scratch content copy.
# The repository content stays draft. Usage: PACK_OUT=/tmp/modern.pack playtest/make-modern-pack.sh
set -euo pipefail
export DOTNET_ROOT="${DOTNET_ROOT:-/opt/homebrew/opt/dotnet/libexec}"
scratch="$(mktemp -d)"
trap 'rm -rf "$scratch"' EXIT
cp -R content "$scratch/content"
python3 - "$scratch/content/catalog" <<'PY'
import glob, re, sys

flipped = 0
for path in glob.glob(sys.argv[1] + '/*.yaml'):
    lines = open(path, encoding='utf-8').read().split('\n')
    starts = [i for i, line in enumerate(lines) if re.match(r'  - id: ', line)] + [len(lines)]
    for start, end in zip(starts, starts[1:]):
        if any(re.match(r'    era: 8\s*$', line) for line in lines[start:end]):
            for i in range(start, end):
                if re.match(r'    status: draft\s*$', lines[i]):
                    lines[i] = '    status: numeric'
                    flipped += 1
    with open(path, 'w', encoding='utf-8') as stream:
        stream.write('\n'.join(lines))

if flipped != 66:
    raise SystemExit(f'expected to promote 66 draft E8 rows in the scratch copy, found {flipped}')
print(f'promoted {flipped} E8 rows in the scratch copy')
PY

dotnet run --project src/CivSim.Cli -c Release -- build-pack-e8-scratch --content "$scratch/content" --out "${PACK_OUT:-playtest/modern-numeric-e8.pack}"
