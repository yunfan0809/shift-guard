#!/bin/sh
set -eu
docker compose up --build --wait --wait-timeout 210
docker compose run --rm --no-deps api dotnet test tests --no-build
docker compose run --rm smoke
