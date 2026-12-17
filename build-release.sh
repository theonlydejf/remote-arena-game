#!/usr/bin/env bash
# pomoc
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT"

usage() {
  cat <<'EOF'
Usage: ./build-release.sh [--output DIRECTORY]

Build release attachments for the current package version. DIRECTORY must not
already exist (default: release/vVERSION). Set PYTHON to select the interpreter
and VITE_ARENA_API_URL to configure the web build for a separate API origin.

Requires .NET 10, Python 3.10+ with the 'build' module, Node.js matching
web/package.json, npm, zip, and the dependencies installed by npm ci.
EOF
}

output=""
while (($#)); do
  case "$1" in
    -h|--help) usage; exit 0 ;;
    -o|--output)
      if (($# < 2)) || [[ -z "$2" || "$2" == -* ]]; then
        echo "Error: --output requires a directory." >&2
        exit 2
      fi
      output="$2"
      shift 2
      ;;
    *) echo "Error: unknown argument: $1" >&2; usage >&2; exit 2 ;;
  esac
done

python_bin="${PYTHON:-python3}"
for tool in dotnet "$python_bin" node npm zip; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    echo "Error: required command '$tool' was not found." >&2
    exit 1
  fi
done

if ! "$python_bin" -c 'import sys; sys.exit(sys.version_info < (3, 10))'; then
  echo "Error: Python 3.10 or later is required." >&2
  exit 1
fi
if ! "$python_bin" -m build --version >/dev/null; then
  echo "Error: the Python build tool is unavailable or cannot run. Install it in your environment: $python_bin -m pip install build" >&2
  exit 1
fi
if ! node -e 'const [major, minor] = process.versions.node.split(".").map(Number); process.exit((major === 20 && minor >= 19) || (major === 22 && minor >= 12) || major > 22 ? 0 : 1)'; then
  echo "Error: web/package.json requires Node.js ^20.19.0 or >=22.12.0." >&2
  exit 1
fi
if [[ ! -x web/node_modules/.bin/vite || ! -x web/node_modules/.bin/tsc ]]; then
  echo "Error: install web dependencies first: npm --prefix web ci" >&2
  exit 1
fi

version="$("$python_bin" - <<'PY'
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

project = Path("pyproject.toml").read_text(encoding="utf-8")
match = re.search(r'(?m)^version\s*=\s*"([^"]+)"\s*$', project)
if not match or not re.fullmatch(r"[0-9A-Za-z][0-9A-Za-z.+-]*", match.group(1)):
    sys.exit("Error: could not determine a safe version from pyproject.toml.")
version = match.group(1)
for path in ("src/RemoteArenaGame.Core/RemoteArenaGame.Core.csproj",
             "src/RemoteArenaGame.Client/RemoteArenaGame.Client.csproj"):
    actual = ET.parse(path).findtext("./PropertyGroup/Version")
    if actual != version:
        sys.exit(f"Error: {path} version {actual!r} does not match Python version {version!r}.")
print(version)
PY
)"

output="${output:-release/v$version}"
if [[ -e "$output" || -L "$output" ]]; then
  echo "Error: output already exists: $output. Choose a new directory." >&2
  exit 1
fi
mkdir -p "$output"
output="$(cd "$output" && pwd)"
mkdir -p "$output/attachments" "$output/publish/server" "$output/publish/console"
attachments="$output/attachments"

echo "==> Testing .NET and Python"
dotnet test RemoteArenaGame.slnx --configuration Release
PYTHONPATH="$ROOT/py-lib" "$python_bin" -m unittest discover -s tests/python -v
dotnet build examples/csharp/01-connect-and-move/ConnectAndMove.csproj --configuration Release

echo "==> Publishing portable .NET applications"
dotnet publish src/RemoteArenaGame.Server/RemoteArenaGame.Server.csproj \
  --configuration Release --no-self-contained -p:UseAppHost=false -p:Version="$version" \
  --output "$output/publish/server"
dotnet publish src/RemoteArenaGame.ConsoleVisualizer/RemoteArenaGame.ConsoleVisualizer.csproj \
  --configuration Release --no-self-contained -p:UseAppHost=false -p:Version="$version" \
  --output "$output/publish/console"
(cd "$output/publish/server" && zip -qr "$attachments/remote-arena-server-v$version.zip" .)
(cd "$output/publish/console" && zip -qr "$attachments/remote-arena-console-v$version.zip" .)

echo "==> Building C# SDK DLLs"
dotnet build src/RemoteArenaGame.Client/RemoteArenaGame.Client.csproj \
  --configuration Release --output "$output/publish/csharp-sdk"
sdk_files=(
  RemoteArenaGame.Client.dll RemoteArenaGame.Client.xml
  RemoteArenaGame.Core.dll RemoteArenaGame.Core.xml
)
for file in "${sdk_files[@]}"; do
  if [[ ! -f "$output/publish/csharp-sdk/$file" ]]; then
    echo "Error: C# SDK build did not produce $file." >&2
    exit 1
  fi
done
(cd "$output/publish/csharp-sdk" && zip -q "$attachments/remote-arena-csharp-sdk-v$version.zip" "${sdk_files[@]}")

echo "==> Building NuGet and Python packages"
dotnet pack src/RemoteArenaGame.Core/RemoteArenaGame.Core.csproj \
  --configuration Release --output "$attachments"
dotnet pack src/RemoteArenaGame.Client/RemoteArenaGame.Client.csproj \
  --configuration Release --output "$attachments"
"$python_bin" -m build --sdist --wheel --outdir "$attachments"

echo "==> Building web frontend"
npm --prefix web run build
(cd web/dist && zip -qr "$attachments/remote-arena-web-v$version.zip" .)

echo "==> Building documentation"
if ! dotnet tool run docfx --version >/dev/null 2>&1; then
  dotnet tool restore
fi
dotnet tool run docfx docs/docfx.json
(cd docs/_site && zip -qr "$attachments/remote-arena-docs-v$version.zip" .)

echo "==> Packaging examples"
(cd examples && zip -qr "$attachments/remote-arena-examples-v$version.zip" . \
  -x '*/bin/*' '*/obj/*' '*/__pycache__/*' '*.pyc' '.DS_Store' '*/.DS_Store')

echo
echo "Release attachments are ready in: $attachments"
printf '  %s\n' "$attachments"/*
echo "The server requires ASP.NET Core Runtime 10; the console requires .NET Runtime 10."
