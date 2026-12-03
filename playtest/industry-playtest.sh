#!/usr/bin/env bash
# Launches the Industry (E7) hand playtest: rebuilds the content pack and the game, then starts Godot in Industry mode.
# Usage (from anywhere; it finds the repository root itself):
#
#   playtest/industry-playtest.sh              a realistic realm: the stock AI plays your civilization to minute 135, then hands it to you
#   playtest/industry-playtest.sh look         the map art only: every Industry work forced onto your biggest and your coastal town (a fake realm, not a fair game)
#   playtest/industry-playtest.sh web          the research web only: every earlier project granted at once, a start-sized realm
#
# Environment:
#   SEED=20261019    the world (the same seed repeats the same map); other seeds the sample used: 20261100 to 20261139
#   MINUTE=135       realm mode: simulated minutes the AI plays before you take over. KEY-7 (the Industrial Revolution) falls near minute 137 for the
#                    stock AI (about 125 to 150), so 135 puts you in a grown realm at the door of Industry; raise it to start inside the age
#   GODOT=...        the Godot 4.7 .NET binary (default /Applications/Godot_mono.app/Contents/MacOS/Godot)
#   SKIP_BUILD=1     skip the pack and game rebuild (use when nothing has changed since the last launch)
#
# The realm mode shows a blank window for about 8 to 10 minutes while the AI plays (a Debug build); the console prints a line starting
# "autoplay:" when the hand-over happens. Console output (this terminal) is the useful part if something crashes.
set -euo pipefail

mode="${1:-realm}"
seed="${SEED:-20261019}"
minute="${MINUTE:-135}"
godot="${GODOT:-/Applications/Godot_mono.app/Contents/MacOS/Godot}"

cd "$(dirname "$0")/.."
export DOTNET_ROOT="${DOTNET_ROOT:-/opt/homebrew/opt/dotnet/libexec}"

if [ ! -x "$godot" ]; then
  echo "Godot not found at $godot (set GODOT=/path/to/Godot_mono)" >&2
  exit 1
fi

if [ -z "${SKIP_BUILD:-}" ]; then
  echo "== building the content pack"
  dotnet run --project src/CivSim.Cli -c Release -- build-pack --out civsim.pack
  echo "== building the game"
  dotnet build game/CivSim.Game.csproj -c Debug
fi

# a fresh checkout or worktree needs its art imported once
if [ ! -d game/.godot ]; then
  echo "== importing assets (first run in this folder)"
  "$godot" --headless --path game --import || true
fi

echo "== seed $seed, mode $mode"
case "$mode" in
  realm)
    echo "== the AI plays your civilization to minute $minute (blank window, 8 to 10 minutes), then it is yours"
    exec "$godot" --path game -- --chapter=industry --seed="$seed" --autoplay-start --start-minute="$minute"
    ;;
  look)
    exec "$godot" --path game -- --chapter=industry --seed="$seed" --research-era=7 --start-minute=20 --viewer=0 --dev-ind-works --dev-ind-coast --dev-outbreak
    ;;
  web)
    exec "$godot" --path game -- --chapter=industry --seed="$seed" --research-era=7
    ;;
  *)
    echo "unknown mode '$mode' (realm, look or web)" >&2
    exit 1
    ;;
esac
