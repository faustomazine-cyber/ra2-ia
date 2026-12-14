#!/bin/sh
# Baixa a engine do OpenRA pela tag via git (alternativa ao download .zip do fetch-engine.sh).
set -e
cd "$(dirname "$0")"
. ./mod.config
if [ -f engine/VERSION ] && [ "$(cat engine/VERSION)" = "${ENGINE_VERSION}" ]; then
	echo "Engine ${ENGINE_VERSION} já presente."
	exit 0
fi
rm -rf engine
git clone --depth 1 --branch "${ENGINE_VERSION}" https://github.com/OpenRA/OpenRA engine
echo "${ENGINE_VERSION}" > engine/VERSION
