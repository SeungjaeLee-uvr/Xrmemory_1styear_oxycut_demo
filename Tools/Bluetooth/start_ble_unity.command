#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
if ! command -v python3 >/dev/null 2>&1; then
  echo "Python 3.10+ is required. Install Python and run again."
  exit 1
fi
python3 -c 'import sys; assert sys.version_info >= (3, 10), "Python 3.10+ required"'
if [ ! -x .venv/bin/python ]; then
  python3 -m venv .venv
fi
if ! .venv/bin/python -c 'import importlib.metadata as m, sys; sys.exit(0 if any(d.metadata.get("Name", "").lower() == "bleak" and d.version == "3.0.2" for d in m.distributions()) else 1)'; then
  .venv/bin/python -m pip install -r requirements.txt
fi
exec .venv/bin/python ble_to_unity.py "$@"
