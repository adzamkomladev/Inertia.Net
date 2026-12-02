#!/bin/sh
# Container entrypoint: start Inertia's SSR server when BENCH_SSR=1 (and tell the app to use it), then serve on port 8080.
set -e
if [ "${BENCH_SSR:-0}" = 1 ]; then
  export INERTIA_SSR=true
  node bootstrap/ssr/app.js &
fi
exec ./app
