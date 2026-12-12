#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
mkdir -p Content/Art
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
g++ -std=c++20 -O3 -fopenmp Tools/Art/miniatures.cpp -lpng -lembree4 -o "$work/bake"
OMP_NUM_THREADS=8 "$work/bake"
g++ -std=c++20 -O2 Tools/Art/engraving.cpp -lcairo -o "$work/engrave"
"$work/engrave"
