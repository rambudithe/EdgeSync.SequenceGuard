#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
dotnet new console -f net8.0 --no-restore --output "$work" --name Quickstart >/dev/null
awk '/^```csharp$/{f=1; next} f && /^```$/{exit} f' README.md > "$work/Program.cs"
awk '/^```text$/{f=1; next} f && /^```$/{exit} f' README.md > "$work/expected"
test -s "$work/expected"
export NUGET_PACKAGES="$work/cache"
dotnet add "$work/Quickstart.csproj" package EdgeSync.SequenceGuard --version "$(dotnet msbuild src/EdgeSync.SequenceGuard.csproj -getProperty:Version)" --source "$PWD/packages" >/dev/null
dotnet run --project "$work" -c Release --no-restore > "$work/actual"
diff -u "$work/expected" "$work/actual"
echo "PASS: README example matches the documented output."
