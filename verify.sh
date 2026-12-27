#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
# Reinstall even when testing another build of the same package version.
rm -rf tests/obj/feed demo/obj/feed
dotnet pack src -c Release -o packages
bash check-readme.sh
dotnet run --project tests -c Release
dotnet run --project demo -c Release
dotnet restore integration --locked-mode
dotnet run --project integration -c Release --no-restore
