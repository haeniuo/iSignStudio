#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
cargo build --locked --manifest-path vendor/poki/Cargo.toml -p poki-setup-bridge
cargo test --locked --manifest-path vendor/poki/Cargo.toml -p poki-setup-core -p poki-setup-bridge
python3 scripts/download-test-ipa.py
export ISIGN_ENGINE="$PWD/vendor/poki/target/debug/isign-engine"
export ISIGN_TEST_IPA="$PWD/artifacts/Poki-external-0.4.2-1515.ipa"
dotnet test tests/iSignStudio.Tests --logger 'trx;LogFileName=linux.trx' --results-directory artifacts/tests
dotnet build src/iSignStudio.Desktop -p:EnableWindowsTargeting=true
