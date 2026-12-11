#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
sdk_home="${DOTNET_INSTALL_DIR:-$HOME/.dotnet}"
if [[ -x "$sdk_home/dotnet" ]]; then export PATH="$sdk_home:$PATH"; fi
has_sdk() {
  command -v dotnet >/dev/null && dotnet --list-sdks | grep -q '^8\.' &&
    dotnet --list-runtimes | grep -q '^Microsoft.AspNetCore.App 8\.'
}
web=CflWorkbench.csproj
checks=deploy/OfflineCheck/OfflineCheck.csproj
case "${1:-}" in
  setup)
    if ! has_sdk; then
      installer=$(mktemp)
      trap 'rm -f "$installer"' EXIT
      curl -fsSL --retry 3 https://dot.net/v1/dotnet-install.sh -o "$installer"
      bash "$installer" --channel 8.0 --install-dir "$sdk_home" --no-path
      export PATH="$sdk_home:$PATH"
    fi
    has_sdk || { echo 'The .NET 8 SDK and ASP.NET Core 8 runtime are required.' >&2; exit 1; }
    dotnet restore "$web"
    dotnet restore "$checks"
    ;;
  check)
    has_sdk || { echo 'Run the setup step first.' >&2; exit 1; }
    dotnet build "$web" -c Release --no-restore
    dotnet build "$checks" -c Release --no-restore
    scratch=$(mktemp -d)
    server=''
    cleanup() {
      if [[ -n "$server" ]]; then kill "$server" 2>/dev/null || true; wait "$server" 2>/dev/null || true; fi
      rm -rf -- "$scratch"
    }
    trap cleanup EXIT
    for test in --x450 --msd --pdf-names; do
      dotnet run --project "$checks" -c Release --no-build -- "$scratch" "$test"
    done
    dotnet bin/Release/net8.0/CflWorkbench.dll --urls http://127.0.0.1:0 >"$scratch/server.log" 2>&1 &
    server=$!
    url=''
    for ((i=0; i<60; i++)); do
      url=$(sed -n 's/.*Now listening on: \(http:\/\/127\.0\.0\.1:[0-9]*\).*/\1/p' "$scratch/server.log" | head -1)
      [[ -n "$url" ]] && break
      kill -0 "$server" 2>/dev/null || break
      sleep 1
    done
    [[ -n "$url" ]] || { cat "$scratch/server.log" >&2; exit 1; }
    curl -fsS "$url/api/version" | python3 -c 'import json, sys; v=json.load(sys.stdin); assert v["version"] and v["buildNumber"]; print("HTTP workbench:", v["version"], "build", v["buildNumber"])'
    ;;
  *) echo "Usage: bash scripts/cloud-workbench.sh {setup|check}" >&2; exit 2 ;;
esac
