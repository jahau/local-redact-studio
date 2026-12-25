#!/bin/sh
# Rebuilds the synthetic example files with the code the application uses.
set -eu
cd "$(dirname "$0")/.."
dotnet run --project tools/LocalRedactStudio.DevTools -c Release -- examples examples
