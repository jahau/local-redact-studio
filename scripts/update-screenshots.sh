#!/bin/sh
# Rebuilds the examples and the screenshots. The screenshots show the real window, rendered on Avalonia's
# headless platform with Skia. The log view uses a monospace font of the system, so they vary a little.
set -eu
cd "$(dirname "$0")/.."
sh scripts/update-examples.sh
dotnet run --project tools/LocalRedactStudio.DevTools -c Release -- screenshots examples docs/screenshots
