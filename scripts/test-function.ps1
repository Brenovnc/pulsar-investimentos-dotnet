# Runs the Pulsar Function's pytest suite in a container (same Python as the runtime in apachepulsar/pulsar:4.0.14),
# so no local Python is needed:  ./scripts/test-function.ps1
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\pulsar_function' | Resolve-Path
docker run --rm -v "${source}:/src:ro" -w /src -e PYTHONDONTWRITEBYTECODE=1 python:3.14-alpine `
    sh -c "pip install -q --disable-pip-version-check --root-user-action=ignore pytest==8.4.2 && python -m pytest -q -p no:cacheprovider tests"
exit $LASTEXITCODE
