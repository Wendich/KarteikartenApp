#!/usr/bin/env bash
set -eu
projekt="$(cd "$(dirname "$0")" && pwd)"
exec /bin/bash "$projekt/start-kartei-app.sh"
