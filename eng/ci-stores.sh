#!/usr/bin/env bash
# On disposable GitHub runners, start only the stores this job needs. A services: pull
# runs before checkout, so it cannot fall back when a registry throttles the runner.
set -euo pipefail

for store in "$@"; do
  options=()
  case "$store" in
    redis) tag=redis:8.2-alpine; port=6379; ready=(redis-cli ping) ;;
    mongo) tag=mongo:8.0; port=27017; ready=(mongosh --quiet --eval 'db.runCommand({ping: 1})') ;;
    postgres)
      tag=postgres:18-alpine
      port=5432
      options=(-e POSTGRES_PASSWORD=postgres)
      ready=(pg_isready -h 127.0.0.1 -U postgres)
      ;;
    *) echo "Unknown store: $store" >&2; exit 1 ;;
  esac

  image="public.ecr.aws/docker/library/$tag"
  if ! docker pull "$image"; then
    image="docker.io/library/$tag"
    docker pull "$image"
  fi
  id=$(docker run --pull=never -d --rm -p "127.0.0.1:$port:$port" "${options[@]}" "$image")
  for attempt in {1..20}; do
    if timeout 5 docker exec "$id" "${ready[@]}" >/dev/null 2>&1; then break; fi
    if (( attempt == 20 )); then
      echo "$store did not become ready" >&2
      docker logs "$id"
      exit 1
    fi
    sleep 2
  done
done
