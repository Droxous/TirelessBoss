#!/usr/bin/env bash
# Builds the plugin with all of its modules and puts it into out/latest.zip. DALAMUD_HOME has to point to the files of Dalamud.
set -euo pipefail
cd "$(dirname "$0")/.."

options=(-c Release -p:EnableWindowsTargeting=true)
# the module packs are built by a step of the plugin itself, which doesn't fetch their packages
for project in BossMod BossMod.Autorotation BossMod.Modules BossMod.Ultimate; do
  dotnet restore "$project" -p:Configuration=Release -p:EnableWindowsTargeting=true
done
dotnet publish BossMod/BossMod.csproj "${options[@]}" --no-restore

archive=$(find BossMod/bin -path '*publish*' -name latest.zip | head -n 1)
[ -n "$archive" ] || { echo "latest.zip is missing" >&2; exit 1; }
contents=$(unzip -Z1 "$archive")
for file in TirelessBoss.dll TirelessBoss.json BossMod.Autorotation.dll BossMod.Modules.dll BossMod.Ultimate.dll; do
  grep -qx "$file" <<< "$contents" || { echo "$file is missing in latest.zip" >&2; exit 1; }
done
mkdir -p out
cp "$archive" out/latest.zip
echo "out/latest.zip is ready"
