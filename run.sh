#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT"

if ! command -v docker >/dev/null 2>&1; then
  echo "Error: Docker is not installed." >&2
  exit 1
fi
if ! docker compose version >/dev/null 2>&1; then
  echo "Error: Docker Compose is not available." >&2
  exit 1
fi

if ! docker info >/dev/null 2>&1; then
  context="$(docker context show)"
  if [[ "$context" == "colima" ]] && command -v colima >/dev/null 2>&1; then
    echo "==> Starting Colima"
    colima start
  else
    echo "Error: Docker is not running. Start the Docker engine and try again." >&2
    docker info >&2 || true
    exit 1
  fi
fi

docker compose up -d --build

echo "==> Waiting for the game server"
ready=false
for ((attempt = 1; attempt <= 30; attempt++)); do
  if docker compose exec -T arena-web wget -q -O /dev/null http://arena-server:8080/health 2>/dev/null; then
    ready=true
    break
  fi
  sleep 1
done
if [[ "$ready" != true ]]; then
  echo "Error: game server did not become ready. Check: docker compose logs arena-server arena-web" >&2
  exit 1
fi

echo "Game is running at http://localhost:3000"
echo "For other devices, use http://<this-computer-ip>:3000 on a trusted network."
echo "To stop the game: docker compose down"
