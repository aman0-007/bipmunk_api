#!/usr/bin/env bash
# Writes docs/openapi.json from the code. Needs the .NET SDK, but no database.
set -euo pipefail
cd "$(dirname "$0")/.."

dotnet build src/ScanAndGo.API/ScanAndGo.API.csproj -c Release -warnaserror

export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5099
export ASPNETCORE_CONTENTROOT="$PWD/src/ScanAndGo.API" # Where appsettings.json is
export HttpsRedirection__Enabled=false OrderExpiry__Enabled=false DataRetention__Enabled=false
export ConnectionStrings__DefaultConnection="Host=127.0.0.1;Database=none;Username=none;Password=none"
export Jwt__Key="only-for-writing-the-docs-0123456789-not-a-secret"
dotnet src/ScanAndGo.API/bin/Release/net10.0/ScanAndGo.API.dll > /dev/null &
api=$!
new=docs/openapi.json.new
trap 'kill "$api" 2> /dev/null || true; rm -f "$new"' EXIT

for _ in $(seq 60); do
  if curl -fs http://127.0.0.1:5099/swagger/v1/swagger.json -o "$new"; then
    mv "$new" docs/openapi.json
    echo "Wrote docs/openapi.json"
    exit 0
  fi
  kill -0 "$api" 2> /dev/null || break
  sleep 0.5
done
echo "The API did not start." >&2
exit 1
