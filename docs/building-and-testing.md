# Building and testing

Install the .NET SDK pinned by `global.json`. Restoring `NetWasm.Sdk`
supplies the matching native build tools.

Build the source package graph in dependency order with:

```sh
eng/build-packages.sh
```

The script builds root packages first, then builds dependent packages against
the exact outputs produced earlier in the same run.

After the matching NetWasm and TUnit packages are available on NuGet.org, run:

```sh
eng/test.sh
```

The tests compare desktop behavior where applicable and execute the same suites
through the `net10.0-netwasm` target.

Set `NETWASM_LIBRARIES_TEST_SHARD=<index>/<count>` to run one part of the suite:
`2/3` runs every third test project starting with the second. CI runs the three
shards on linux-x64.

## Mirrored libraries (NetWasm.Extensions.*)

The projects in `src/NetWasm.Extensions.*` hold no library source. Each imports
the `Library.Sources.props` of the port it mirrors, and `src/MirrorSources.targets`
writes a copy of every listed file into `obj/`, with the namespaces in
`src/MirrorNames.props` renamed. Compiler errors and debugging point at the
original file. A Microsoft name with no mirror stops the build (NWMR001).

Add a file to a port in its `Library.Sources.props`, so that both packages get
it. `tests/NetWasm.Extensions.Tests` runs the ports' own suites against the
mirrors on .NET and on NetWasm, and runs its registration tests against
Microsoft's packages too, which must give the same results.

## Browser tests (NetWasm.Browser)

`NetWasm.Browser` calls browser APIs, so its tests run in real browsers. Install
Playwright and its browsers once:

```sh
(cd tests/end-to-end/netwasm-browser/runner && npm ci && npx playwright install chromium firefox webkit)
```

Then run:

```sh
eng/test-browser.sh
```

The script builds the packages with `eng/build-packages.sh`, publishes the
fixtures in `tests/end-to-end/netwasm-browser` against the packed
`NetWasm.Browser`, and runs them: a page and a worker in Chromium, Firefox and
WebKit, a Node.js host, an ordinary `net10.0` project against the
`netstandard2.1` contract, and the size checks in `size.json` (a package that is
referenced but unused must add nothing). `NETWASM_BROWSER_TEST_BROWSERS` picks
the browsers. Playwright 1.65.1 or later is needed on macOS 27: earlier Firefox
builds hang at launch there.

