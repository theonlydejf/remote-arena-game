#!/usr/bin/env bash
set -euo pipefail

root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
cd "$root"

fail() {
  printf 'Error: %s\n' "$1" >&2
  exit 1
}

state_dir="$root/.arena-local"
[[ ! -L "$state_dir" ]] || fail "$state_dir must not be a symlink."

node_is_supported() {
  "$1" -e '
    const [major, minor] = process.versions.node.split(".").map(Number);
    process.exit((major === 20 && minor >= 19) || (major === 22 && minor >= 12) || major > 22 ? 0 : 1);
  '
}

# A checkout can keep its own Node and npm under the ignored local state directory.
local_node_bin="$state_dir/node/bin"
if [[ -x "$local_node_bin/node" && -x "$local_node_bin/npm" ]] && node_is_supported "$local_node_bin/node"; then
  export PATH="$local_node_bin:$PATH"
fi
for tool in dotnet node npm curl; do
  command -v "$tool" >/dev/null || fail "$tool is required."
done
node_is_supported node || fail "Found Node.js $(node --version) at $(command -v node). Use Node.js 20.19+ in the 20.x series or Node.js 22.12+."

mkdir -p -- "$state_dir"
lock_dir="$state_dir/lock"
mkdir -- "$lock_dir" 2>/dev/null || fail "Another launcher may be running. Stop it before resetting the local database."

api_pid=""
web_pid=""
cleanup() {
  local pid
  for pid in "$web_pid" "$api_pid"; do
    [[ -z "$pid" ]] || kill "$pid" 2>/dev/null || true
  done
  for pid in "$web_pid" "$api_pid"; do
    [[ -z "$pid" ]] || wait "$pid" 2>/dev/null || true
  done
  rmdir -- "$lock_dir"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

node <<'JS'
const net = require('node:net');
for (const port of [8080, 5173]) {
  const listener = net.createServer();
  listener.once('error', (error) => {
    console.error(`Cannot use 127.0.0.1:${port}: ${error.message}`);
    process.exitCode = 1;
  });
  listener.listen(port, '127.0.0.1', () => listener.close());
}
JS

web_dir="$root/web"
vite="$web_dir/node_modules/vite/bin/vite.js"
if [[ ! -f "$vite" ]]; then
  npm --prefix "$web_dir" ci
fi

backend_dir="$state_dir/backend"
dotnet build src/RemoteArenaGame.Server/RemoteArenaGame.Server.csproj --output "$backend_dir" --nologo
server="$backend_dir/RemoteArenaGame.Server.dll"

# Only this disposable database and its SQLite sidecars are reset.
database="$state_dir/players.db"
rm -f -- "$database" "$database-wal" "$database-shm" "$database-journal"
export ARENA_CONNECTION_STRING="Data Source=\"${database//\"/\"\"}\""
export ASPNETCORE_URLS="http://127.0.0.1:8080"
export VITE_ARENA_API_URL="$ASPNETCORE_URLS"
web_url="http://127.0.0.1:5173"
export ARENA_ALLOWED_ORIGINS="$web_url,http://localhost:5173"

issue_code() {
  local output code
  output="$(dotnet "$server" admin issue-code "$1")" || return
  code="$(sed -n 's/^Access code (shown once): //p' <<< "$output")"
  [[ "$code" =~ ^RAG-[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}$ ]] || fail "Could not read the access code for $1."
  printf '%s\n' "$code"
}

test1_code="$(issue_code test1)"
test2_code="$(issue_code test2)"

(cd "$backend_dir" && exec dotnet "$server") &
api_pid=$!
(cd "$web_dir" && exec node "$vite" --host 127.0.0.1 --port 5173 --strictPort) &
web_pid=$!

wait_for_url() {
  local name="$1" pid="$2" url="$3" attempt
  for ((attempt = 0; attempt < 120; attempt++)); do
    kill -0 "$pid" 2>/dev/null || fail "$name exited during startup."
    if curl --noproxy '*' -fs --max-time 1 -o /dev/null "$url"; then
      return
    fi
    sleep 0.25
  done
  fail "$name did not respond at $url."
}

wait_for_url Backend "$api_pid" "$ASPNETCORE_URLS/health"
wait_for_url Website "$web_pid" "$web_url/"

printf '\nWebsite: %s\nBackend: %s\nDatabase: %s\n\n' "$web_url" "$ASPNETCORE_URLS" "$database"
printf 'test1: %s\ntest2: %s\n\nPress Ctrl+C to stop both services.\n' "$test1_code" "$test2_code"

while kill -0 "$api_pid" 2>/dev/null && kill -0 "$web_pid" 2>/dev/null; do
  sleep 1
done
fail "One of the services exited."
