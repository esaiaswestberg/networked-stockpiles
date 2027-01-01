#!/bin/bash
# Builds the mod, then plays the storage scenario in a separate, headless copy of RimWorld.
# It uses its own data folder, so your saves and settings are not touched.
set -euo pipefail
cd "$(dirname "$0")/.."
app="${RIMWORLD_APP:-$HOME/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorld.app}"
data="${SPIKE_DATA:-$(mktemp -d)}"
./package.sh >/dev/null
dotnet build dev/SpikeTest/Source -c Release -v q
# Link the two mods into the game, and afterwards remove only the links made here.
links=()
cleanup() { for l in "${links[@]:-}"; do [ -L "$l" ] && rm "$l"; done; return 0; }
trap cleanup EXIT
link() { [ -e "$2" ] || { ln -s "$1" "$2"; links+=("$2"); }; }
link "$PWD/dist/NetworkedStockpiles" "$app/Mods/NetworkedStockpiles"
link "$PWD/dev/SpikeTest" "$app/Mods/NetworkedStockpilesSpikeTest"
version="$(cat "$app/Version.txt")"
play() { # scenario
  local d="$data/$1" pid
  local mods=""; [[ "$1" == *+mods* ]] && mods="${EXTRA_MODS:-}"
  mkdir -p "$d/Config"; rm -f "$d/spike-result.txt"
  {
    echo "<?xml version=\"1.0\" encoding=\"utf-8\"?><ModsConfigData><version>$version</version><activeMods>"
    for m in brrainz.harmony ludeon.rimworld $mods esaiaswestberg.networkedstockpiles esaiaswestberg.networkedstockpiles.spiketest; do echo "<li>$m</li>"; done
    echo "</activeMods></ModsConfigData>"
  } > "$d/Config/ModsConfig.xml"
  # "look" takes pictures, so it needs a window. Its display settings go into the test folder too.
  local view=(-headless)
  if [[ "$1" == look* ]]; then 
    view=(-screen-fullscreen 0 -screen-width 2560 -screen-height 1600); export CFFIXED_USER_HOME="$d"
    printf '<?xml version="1.0" encoding="utf-8"?><PrefsData><volumeMaster>0</volumeMaster><screenWidth>2560</screenWidth><screenHeight>1600</screenHeight><fullscreen>False</fullscreen><scaleRelativeToSystem>False</scaleRelativeToSystem><windowedSizeLogical>False</windowedSizeLogical><adaptiveTrainingEnabled>False</adaptiveTrainingEnabled><runInBackground>True</runInBackground></PrefsData>' > "$d/Config/Prefs.xml"
  fi
  NS_SPIKE_SCENARIO="${1%%[+#]*}" "$app/Contents/MacOS/RimWorld" "${view[@]}" -quicktest "-savedatafolder=$d" > "$d/stdout.txt" 2>&1 &
  pid=$!
  for _ in $(seq "${SPIKE_TIMEOUT:-150}"); do kill -0 $pid 2>/dev/null || break; sleep 1; done
  if kill -0 $pid 2>/dev/null; then echo "$1 timed out, stopping test game $pid"; kill $pid; fi
}
# Up to five scenarios run at the same time. "control" is vanilla shelves, for comparison.
# "food+mods" also loads the Workshop mods listed in EXTRA_MODS. "food#2" is a second run of the
# same scenario: colonists are random, so repeats catch problems that one run misses.
read -r -a scenarios <<< "${SCENARIOS:-storage food leisure feeding control build rules travel supply cells network bench interface threats extras wireless raids machines modules planner drones quantum care othermods}"
for ((i = 0; i < ${#scenarios[@]}; i += 5)); do
  pids=()
  for n in "${scenarios[@]:i:5}"; do play "$n" & pids+=($!); done
  wait "${pids[@]}"
done
ok=0
for n in "${scenarios[@]}"; do
  echo "== $n ($data/$n)"
  cat "$data/$n/spike-result.txt" 2>/dev/null || echo "FAIL no result written"
  { grep -q '^DONE' "$data/$n/spike-result.txt" && ! grep -q '^FAIL' "$data/$n/spike-result.txt"; } 2>/dev/null || ok=1
done
exit $ok
