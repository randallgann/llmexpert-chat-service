#!/usr/bin/env bash
# Lightweight static docs server. No build step, no dependencies beyond python3.
#
#   ./docs-site/serve.sh          # http://localhost:842
#   PORT=9000 ./docs-site/serve.sh
set -euo pipefail

PORT="${PORT:-842}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

echo "docs → http://localhost:${PORT}"
echo "ctrl-c to stop"
exec python3 -m http.server "${PORT}" --directory "${ROOT}"
