#!/usr/bin/env bash
# Browser tests for NetWasm.Browser. Builds the packages from HEAD with eng/build-packages.sh, then publishes the
# fixtures in tests/end-to-end/netwasm-browser against the packed NetWasm.Browser, so the package layout itself is
# under test, and runs them:
#   - the page and worker fixtures, and the page and worker suites (fixtures/SuiteShared), in Chromium, Firefox
#     and WebKit (Playwright),
#   - the node-host fixture in Node.js,
#   - an ordinary net10.0 project against the netstandard2.1 contract,
#   - the size checks in size.json.
# Usage: eng/test-browser.sh [PACKAGE_DIRECTORY]
#   NETWASM_BROWSER_TEST_BROWSERS   comma-separated browsers (default chromium,firefox,webkit)
#   NETWASM_BROWSER_TEST_SKIP_PACK  1 to reuse packages already in PACKAGE_DIRECTORY
#   NETWASM_CI_PACKAGE_SOURCE       an extra package source, as eng/test.sh takes it
# Playwright and its browsers must be installed: npm ci in tests/end-to-end/netwasm-browser/runner, then
# npx playwright install (with --with-deps on a fresh Linux runner).

set -euo pipefail

REPOSITORY_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
SUITE="${REPOSITORY_ROOT}/tests/end-to-end/netwasm-browser"
PACKAGE_DIR="${1:-${REPOSITORY_ROOT}/artifacts/packages}"
VERSION="${NETWASM_LIBRARIES_TEST_VERSION:-$(tr -d '[:space:]' < "${REPOSITORY_ROOT}/eng/NetWasm.ReleaseVersion.txt")}"
BROWSERS="${NETWASM_BROWSER_TEST_BROWSERS:-chromium,firefox,webkit}"
RESULTS="${REPOSITORY_ROOT}/artifacts/browser-test"
mkdir -p "${PACKAGE_DIR}" "${RESULTS}"
PACKAGE_DIR="$(cd "${PACKAGE_DIR}" && pwd -P)"

if [[ "${NETWASM_BROWSER_TEST_SKIP_PACK:-0}" != 1 ]]; then
  "${REPOSITORY_ROOT}/eng/build-packages.sh" --version "${VERSION}" --output "${PACKAGE_DIR}"
fi
[[ -f "${PACKAGE_DIR}/NetWasm.Browser.${VERSION}.nupkg" ]] || {
  echo "NetWasm.Browser.${VERSION}.nupkg is not in ${PACKAGE_DIR}." >&2
  exit 2
}

# A repacked version must never be satisfied from a cache: use a cache of this suite's own and drop the package.
export NUGET_PACKAGES="${NUGET_PACKAGES:-${RESULTS}/nuget}"
rm -rf "${NUGET_PACKAGES}/netwasm.browser" "${NUGET_PACKAGES}/netwasm.browser.testing"
# MSBuild reads environment variables as properties: the fixtures reference $(NetWasmBrowserTestVersion).
export NetWasmBrowserTestVersion="${VERSION}"

xml_escape() {
  printf '%s' "$1" | sed -e 's/&/\&amp;/g' -e 's/"/\&quot;/g' -e 's/</\&lt;/g' -e 's/>/\&gt;/g'
}
{
  printf '%s\n' '<?xml version="1.0" encoding="utf-8"?>' '<configuration>' '  <packageSources>' '    <clear />'
  printf '    <add key="netwasm-libraries" value="%s" />\n' "$(xml_escape "${PACKAGE_DIR}")"
  if [[ -n "${NETWASM_CI_PACKAGE_SOURCE:-}" ]]; then
    printf '    <add key="ci-artifacts" value="%s" />\n' "$(xml_escape "${NETWASM_CI_PACKAGE_SOURCE}")"
  fi
  printf '%s\n' '    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />' '  </packageSources>' '</configuration>'
} > "${SUITE}/NuGet.Config"

publish_dir() { printf '%s/fixtures/%s/bin/Release/net10.0-netwasm/publish' "${SUITE}" "$1"; }
for fixture in Page WorkerHost Node Suite SuiteWorkerHost; do
  dotnet publish "${SUITE}/fixtures/${fixture}/${fixture}.csproj" -c Release --nologo -v q
done

if [[ ! -d "${SUITE}/runner/node_modules" ]]; then
  (cd "${SUITE}/runner" && npm ci --no-audit --no-fund)
fi

# Network failures the fetch suite causes on purpose (a 404, a refused connection); the browsers log them.
EXPECTED_CONSOLE="Failed to load resource|restricted network port"
status=0
run_step() {
  local name="$1"; shift
  echo "== ${name}"
  if "$@"; then echo "   ok"; else echo "   FAILED: ${name}"; status=1; fi
}
run_step "page in ${BROWSERS}" \
  node "${SUITE}/runner/run.mjs" --dir "$(publish_dir Page)" --browsers "${BROWSERS}" --expect-ok --out "${RESULTS}/page.json"
run_step "worker in ${BROWSERS}" \
  node "${SUITE}/runner/run.mjs" --dir "$(publish_dir WorkerHost)" --browsers "${BROWSERS}" --expect-ok --out "${RESULTS}/worker.json"
run_step "page suites in ${BROWSERS}" \
  node "${SUITE}/runner/run.mjs" --dir "$(publish_dir Suite)" --browsers "${BROWSERS}" --expect-ok --timeout 180000 --routes "${SUITE}/fixtures/Suite/routes.mjs" \
  --ignore-console "${EXPECTED_CONSOLE}" --out "${RESULTS}/suite-page.json"
run_step "worker suites in ${BROWSERS}" \
  node "${SUITE}/runner/run.mjs" --dir "$(publish_dir SuiteWorkerHost)" --browsers "${BROWSERS}" --expect-ok --timeout 180000 --routes "${SUITE}/fixtures/Suite/routes.mjs" \
  --ignore-console "${EXPECTED_CONSOLE}" --out "${RESULTS}/suite-worker.json"
run_step "environment events in ${BROWSERS}" \
  node "${SUITE}/runner/run.mjs" --dir "$(publish_dir Suite)" --actions "${SUITE}/fixtures/Suite/env-events.mjs" --browsers "${BROWSERS}" --expect-ok --timeout 120000 --out "${RESULTS}/environment-events.json"
run_step "clipboard from a click in ${BROWSERS}" \
  node "${SUITE}/runner/run.mjs" --dir "$(publish_dir Suite)" --actions "${SUITE}/fixtures/Suite/clipboard.mjs" --browsers "${BROWSERS}" --expect-ok --timeout 120000 --out "${RESULTS}/clipboard.json"
run_step "files from clicks in ${BROWSERS}" \
  node "${SUITE}/runner/run.mjs" --dir "$(publish_dir Suite)" --actions "${SUITE}/fixtures/Suite/files.mjs" --browsers "${BROWSERS}" --expect-ok --timeout 180000 --out "${RESULTS}/files.json"
run_step "node host" node "${SUITE}/fixtures/Node/run-node.mjs" "$(publish_dir Node)"
run_step "net10.0 contract" \
  dotnet run --project "${SUITE}/fixtures/DesktopContract/DesktopContract.csproj" -c Release --nologo
run_step "size" node "${SUITE}/runner/size.mjs" --config "${SUITE}/size.json" --out "${RESULTS}/size.json"

if [[ "${status}" -ne 0 ]]; then
  echo "One or more NetWasm.Browser browser test steps failed." >&2
fi
exit "${status}"
