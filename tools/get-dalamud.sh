#!/usr/bin/env bash
# Downloads the files of Dalamud that the plugin is built against. Usage: tools/get-dalamud.sh folder
set -euo pipefail
curl -fsSL --retry 3 https://goatcorp.github.io/dalamud-distrib/latest.zip -o "$1.zip"
unzip -q "$1.zip" -d "$1"
