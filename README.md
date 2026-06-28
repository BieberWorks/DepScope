# DepScope

> ⚠️ **Work in progress / Pre-release (0.x).** APIs, schema and findings may change.

A generic **.NET solution dependency viewer**. Point it at any `.sln`/`.slnx` or folder and
DepScope maps **who references whom** — your own projects, first-party packages, and third-party
NuGet — to spot **redundant or problematic references**.

It is split in two halves that talk through a single JSON snapshot:

```
[ local scanner CLI ]  →  depscope.json  →  [ WASM viewer (GitHub Pages) ]
   runs on your machine,      import via         static, client-side only —
   reads the code             drag & drop        no server, nothing uploaded
```

The viewer never sees your code — you run the scanner locally and import the JSON into the
viewer in your browser. Nothing leaves your machine.

## Live viewer

https://bieberworks.github.io/DepScope/ — import a `depscope.json` you generated locally.

## What it shows

- **Dependency graph** — nodes coloured/shaped by origin (internal project · first-party · third-party),
  edges by kind (project reference · package), transitive edges behind a toggle. Filter, focus
  (dependents/dependencies of), cluster by folder.
- **Findings** — structural issues:
  - `cycle`, `version-divergence`, `mixed-reference`, `test-ref-in-production`, `floating-version`, `duplicate-reference`
  - With a restored project (`project.assets.json`): `redundant-transitive` (a direct reference
    already pulled in transitively), `version-override`, `downgrade-conflict`.
- **Project detail** — direct vs. transitive dependencies, declared vs. resolved versions, who uses it.

## Real-world layouts handled

- **Central Package Management** (`Directory.Packages.props`) — versions resolved centrally.
- **Artifacts output** (`UseArtifactsOutput` / custom `ArtifactsPath`) — `project.assets.json`
  located wherever it actually lives (with a discovery fallback for any folder name).
- Classic per-project `obj/`.

## Usage

```bash
# 1) scan locally (CLI)
dotnet run --project src/Scanner -- scan path/to/YourSolution.slnx -o depscope.json

#    options:
#      --recurse                 scan a folder tree instead of a solution
#      --firstparty <prefix>     mark a package prefix as first-party (repeatable; default: BieberWorks.)

# 2) open the viewer (live link above, or run it locally)
dotnet run --project src/Web
#    then drag depscope.json onto the page
```

For transitive/redundancy analysis, `dotnet restore` the target solution first so a
`project.assets.json` exists.

## Status

0.x, single `main` branch. The viewer deploys to GitHub Pages on every push. A published CLI
package will follow at 1.0.

## License

MIT — see [LICENSE](LICENSE).
