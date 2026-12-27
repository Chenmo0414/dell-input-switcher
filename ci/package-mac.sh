#!/bin/bash
# Verify the packaged binary, without starting the menu bar or enumerating devices.
set -euo pipefail
cd "$(dirname "$0")/.."
python3 ci/archive.py mac
