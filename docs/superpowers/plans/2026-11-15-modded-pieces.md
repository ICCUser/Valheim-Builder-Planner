# Modded Pieces Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The planner automatically finds the building mods installed on the player's PC and lets their pieces be placed (shape, snapping, stability), with no dependency on any particular mod.

**Architecture:** The shared game-data library learns to read any Unity bundle that contains `Piece` + `WearNTear` prefabs, and to decode Unity compressed meshes. The app detects bundles at launch (file listing + 8-byte signature), reads new ones on a background thread into a per-mod cache, and merges them into the existing catalog and mesh library. UI additions hang off that merged catalog.

**Tech Stack:** C# / .NET 8, Godot 4.7.2 .NET, AssetsTools.NET 3.0.5 (already used). No new dependency.

**Spec:** `docs/superpowers/specs/2026-11-15-modded-pieces-design.md`

## Global Constraints

- No network access. Never execute or load a mod's DLL. Mod files are opened read-only.
- Nothing mod-related on screen, and no extra work beyond a file listing, when no mod bundle is found.
- No per-mod code, no list of supported mods.
- A failure reading one mod, or one piece, never propagates: it is caught, recorded as that mod's `Problem`, and the rest continues. It can never block launch.
- No game or mod data in the repo or the release: test bundles live under `research/mods/` (gitignored).
- All new UI texts are English msgids through `Loc.T/F/N`, with French in `tools/i18n/make_fr.ps1` → `app/i18n/fr.po` (then Godot `--import`).
- Version becomes `1.1.0` (`app/src/AppInfo.cs`, `app/project.godot`, `app/export_presets.cfg`).
- Commits end with the `Co-Authored-By` line in use for this repo. Do not push or tag: the user decides when to release.

## Test setup (once)

Test bundle: `research/mods/CoreWoodExtras/plugins/corewood_new` (CoreWoodExtras 2.4.6 from Thunderstore, unzipped; 320 pieces). The repo has no unit-test project; checks are console runs of `tools/Extractor` and the app's `--selftest`, each with an exact expected line.

- Extractor: `dotnet run --project tools/Extractor -c Release -- <verb> …`
- App self-test: Godot console exe, `--headless --path app -- --selftest` (kill after output, as in CI).

## Review Focus

1. A file in `plugins` that starts with `UnityFS` but is truncated/corrupt → skipped, Mods panel shows the problem, app starts. (Task 3 test)
2. A mod bundle with zero pieces (textures/audio only) → cached as "no pieces", never reopened, not listed. (Task 3 test)
3. Two mods (or a mod and vanilla) define the same prefab name → vanilla wins, then first mod wins; the duplicate is counted in that mod's `Skipped`. (Task 5 test)
4. A saved plan / autosave containing modded pieces opened while the mod is absent, then saved again → the pieces survive the round trip unchanged. (Task 7 test)
5. The same mod present in the game folder and in two mod-manager profiles → read once, listed once with all sources. (Task 3 test)

---

### Task 1: Shared piece reader

**Files:**
- Create: `shared/GameData/PieceReader.cs`
- Modify: `shared/GameData/GameExtractor.cs` (remove `ReadPiece`, the data records and `SnapTag`/`MaterialNames`; call `PieceReader`)

**Interfaces:**
- Produces (namespace `ValheimPlanner.GameData`, all `public`):
  - `sealed class PieceData` (moved as is, plus `string? Mod`, `bool CostUnknown`), `ResourceData`, `SnapData`, `ColliderData`, `StabilityData` (moved as is)
  - `static class PieceReader`:
    - `PieceData? Read(AssetsManager am, AssetsFileInstance afi, AssetTypeValueField rootGo)` — same result as today's `ReadPiece`; returns null when the GameObject has no `Piece` component. Component kind is detected from field names (the existing fallback), no script-index table needed from the caller.
    - `static readonly JsonSerializerOptions Json` — the camelCase / ignore-null options used for `pieces.json`.

- [ ] **Step 1: Record the reference output.** Run `Extractor "<Valheim>" research/out_before`; keep `pieces.json` and `meshes.bin`.
- [ ] **Step 2: Move the code** into `PieceReader` and make `GameExtractor.Run` use it.
- [ ] **Step 3: Verify no change.** Run `Extractor "<Valheim>" research/out_after`. Expected: `pieces.json` identical except the `extracted` timestamp; `meshes.bin` byte-identical (`fc /b`).
- [ ] **Step 4: Commit** `refactor: share the piece reader between game and mod extraction`.

### Task 2: Unity compressed meshes

**Files:**
- Create: `shared/GameData/PackedMesh.cs`
- Modify: `shared/GameData/MeshExtract.cs` (`AddMesh`, `MeshVerts`, the skinned vertex count in the LOD loop)
- Modify: `tools/Extractor/Program.cs` (verb `meshcheck`)

**Interfaces:**
- Produces: `static class PackedMesh` with
  - `static bool TryDecode(AssetTypeValueField mesh, out Vector3[] positions, out Vector3[]? normals, out int[] triangles)` — reads `m_CompressedMesh` (`m_Vertices`, `m_Normals` + `m_NormalSigns`, `m_Triangles`); false when the field is absent or `m_Vertices.m_NumItems == 0`.
  - `static int VertexCount(AssetTypeValueField mesh)` — `m_VertexData.m_VertexCount`, or `m_CompressedMesh.m_Vertices.m_NumItems / 3` when the former is 0.
- `MeshExtract.AddMesh`: when `m_MeshCompression != 0`, use `TryDecode`; sub-meshes then index `triangles` by `firstByte / 2` (compressed meshes store 16-bit-equivalent index positions) and `indexCount`; missing normals are computed per face. Vertex-budget checks use `PackedMesh.VertexCount`.

Unity packed formats (the part signature and test do not determine):
```
PackedBitVector float: m_NumItems, m_Range (float), m_Start (float), m_Data (bytes), m_BitSize (byte)
  value[i] = bits(i) / ((1 << m_BitSize) - 1) * m_Range + m_Start      // bits are packed LSB-first, m_BitSize each
PackedBitVector int:   m_NumItems, m_Data, m_BitSize;  value[i] = bits(i)
Positions: 3 floats per vertex from m_Vertices.
Normals: 2 floats (x, y) per vertex from m_Normals; z = sqrt(max(0, 1 - x² - y²)), negated when the matching
         entry of the int vector m_NormalSigns is 0. If m_Normals.m_NumItems == 0 → normals = null.
Triangles: ints from m_Triangles (vertex indices, 3 per triangle).
```

- [ ] **Step 1: Add the failing check.** `Extractor meshcheck <bundle> <meshName>` prints `<meshName>: compression <c> vertices <n> triangles <t> bounds <min> <max>`. Run on `corewood_new` `plank_logs.004`. Expected now: `vertices 0`.
- [ ] **Step 2: Implement `PackedMesh`** and wire it into `MeshExtract`.
- [ ] **Step 3: Verify.** Same command. Expected: `compression 3`, `vertices > 0`, `triangles > 0`, and bounds inside the mesh's own `m_LocalAABB` (center ± extent, tolerance 0.01) — `meshcheck` prints `AABB OK` or `AABB MISMATCH`. Expected `AABB OK`.
- [ ] **Step 4: Vanilla regression.** Re-run the Task 1 comparison: `meshes.bin` still byte-identical.
- [ ] **Step 5: Commit** `feat: decode Unity compressed meshes`.

### Task 3: Finding and reading mods (shared)

**Files:**
- Create: `shared/GameData/ModScanner.cs`, `shared/GameData/ModExtractor.cs`, `shared/GameData/ModNames.cs`
- Modify: `tools/Extractor/Program.cs` (verbs `mods`, `mod`)

**Interfaces:**
- Produces:
  - `sealed record ModBundle(string Path, long Size, DateTime TimeUtc)`
  - `sealed record ModCandidate(string Id, string Name, List<string> Sources, ModBundle Bundle, string ModDir)`
    - one candidate per distinct bundle (same file name + size + time found in several places = one candidate, several `Sources`)
    - `Name`: `name` from the nearest `manifest.json` at or above the bundle (stopping at `plugins`), else the first folder under `plugins`, else the bundle file name
    - `Id`: file-system-safe `Name` + `_` + bundle file name
    - `Sources` labels: `"Valheim"`, `"r2modman: <profile>"`, `"Thunderstore: <profile>"`
  - `static class ModScanner`
    - `static List<(string Label, string PluginsDir)> PluginDirs(string? gameDir)` — `<game>/BepInEx/plugins` plus each profile's `BepInEx/plugins` under `%APPDATA%/r2modmanPlus-local/Valheim/profiles` and `%APPDATA%/Thunderstore Mod Manager/DataFolder/Valheim/profiles`; only existing folders
    - `static bool IsUnityBundle(string path)` — first 7 bytes are ASCII `UnityFS`; false on any IO error
    - `static List<ModCandidate> Find(string? gameDir)` and `Find(IEnumerable<(string Label, string PluginsDir)> dirs)` — recursive file listing, files ≥ 1 KiB, `IsUnityBundle` only
  - `sealed record ModInfo(int Version, string Id, string Name, string Bundle, long Size, DateTime TimeUtc, int Pieces, int Shapes, int Skipped, string? Problem)`
  - `static class ModExtractor`
    - `const int FormatVersion = 1`
    - `static ModInfo Run(ModCandidate mod, string outDir)` — writes `pieces.json` (same schema as vanilla, `categories` empty, each piece with `mod` and `costUnknown: true`, `resources` empty, `enabled: true`), `meshes.bin`, `extract_info.json`. A piece = root GameObject (Transform without father) with `Piece` and `WearNTear`. A piece that throws is counted in `Skipped`. A bundle with 0 pieces still writes `extract_info.json` (`Pieces = 0`) and no other file. Throws only if the bundle itself cannot be opened; the caller turns that into `Problem`.
    - `static ModInfo? ReadInfo(string outDir)`; `static bool IsCurrent(ModInfo info, ModBundle b)` (version, size, time)
  - `static class ModNames`
    - `static Dictionary<string, Dictionary<string, string>> Load(string modDir)` — token (without `$`) → game language name → text, from every `Translations/<Language>/*.json` under `modDir` (searched up to 4 levels deep); `<Language>` kept only if it is one of the game's language names; flat JSON string properties only; unreadable files ignored
    - `static string Pretty(string prefab)` — fallback English name: drop a leading `piece_` / 2–3 letter author prefix followed by `_`, replace `_` with spaces, capitalise the first letter (e.g. `mm_corewood_planks_4x4` → `Corewood planks 4x4`)
- Extractor verbs: `mods [gameDir]` prints one line per candidate `Id | Name | Sources | Size`; `mod <bundlePath> <outDir>` runs `ModExtractor.Run` and prints `<Name>: <Pieces> pieces, <Shapes> shapes, <Skipped> skipped, <seconds> s`.

- [ ] **Step 1: Failing checks.** `Extractor mod research/mods/CoreWoodExtras/plugins/corewood_new research/out_cwe` → unknown verb.
- [ ] **Step 2: Implement** scanner, names, extractor, verbs.
- [ ] **Step 3: Verify reading.** Same command. Expected: `CoreWoodExtras: 320 pieces, S shapes, K skipped` with `S ≥ 300` and `K ≤ 5`; `pieces.json` has French and English names for `mm_corewood_planks_4x4`, 4 snap points for it, `"material":"HardWood"`.
- [ ] **Step 4: Verify scanning** with a temp folder laid out as two fake profiles containing a copy of the mod, a `.dll`, a text file renamed `fake.bundle`, a 2 KiB file starting with `UnityFS` followed by zeros, and a copy of the game's own smallest piece-less bundle if one is handy: `Extractor mods` on it lists CoreWoodExtras **once** with two sources and the truncated file as a candidate; `Extractor mod` on the truncated file exits non-zero with a one-line error and no crash dump.
- [ ] **Step 5: Commit** `feat: find and read piece mods from asset bundles`.

### Task 4: Catalog and shapes accept mods (app, no UI)

**Files:**
- Modify: `app/src/PieceCatalog.cs`, `app/src/MeshLibrary.cs`

**Interfaces:**
- `PieceDef`: add `string? Mod { get; init; }`, `bool CostUnknown { get; init; }`, `bool Missing { get; init; }`.
- `PieceCatalog`:
  - `int AddMod(string json, string modName)` — parses a mod `pieces.json` with the same code path as `Load` (extract the per-piece parsing into a private method), sets `Mod`/`CostUnknown`, skips prefabs already in `ByPrefab`; returns the number skipped.
  - `PieceDef Placeholder(string prefab)` — returns (and caches in a private dictionary, not in `Pieces`/`ByPrefab`) a `Missing` def: one fake box 1×1×1 centred at y 0.5, `Names = null`, category −2, no snaps.
  - `List<string> Mods` — distinct mod names in load order.
- `MeshLibrary`: `Load()` unchanged in effect; add `static void AddFile(string absPath)` merging another `VPM1` file (existing prefabs are not replaced).

- [ ] **Step 1: Failing check.** Add to `SelfTest()` a block that runs only when `--modtest=<dir>` is passed: `AddMod(File.ReadAllText(dir/pieces.json), "T")`, `MeshLibrary.AddFile(dir/meshes.bin)`, then prints `MODTEST: added {n} skipped {s} shapes {MeshLibrary.Count - before} mods {string.Join(",", _cat.Mods)}`.
- [ ] **Step 2: Implement.**
- [ ] **Step 3: Verify.** `--selftest --modtest=<abs research/out_cwe>` prints `MODTEST: added 320 skipped 0 shapes ≥300 mods T`; calling `AddMod` a second time in the test prints `skipped 320`. The existing self-test lines are unchanged (compare with a run before this task).
- [ ] **Step 4: Commit** `feat: catalog and mesh library accept mod data`.

### Task 5: Automatic detection and background reading (app)

**Files:**
- Create: `app/src/Mods.cs`
- Modify: `app/src/Main.cs` (`StartApp`, plus a `_Process` hook or `CallDeferred` for results), `app/src/Setup.cs` only if `DataDir` needs exposing (it is already `Setup.DataDir`)

**Interfaces:**
- Produces `sealed class ModEntry { string Id, Name; List<string> Sources; int Pieces, Shapes, Skipped; string? Problem; bool Hidden; bool Loaded; }`
- `sealed class ModLibrary`
  - `ModLibrary(string dataDir, string? gameDir)`; cache root `<dataDir>/mods/<Id>/`
  - `List<ModEntry> Entries` (only mods with pieces or a problem)
  - `void Start(PieceCatalog cat, Action changed)` — on the calling (main) thread: `ModScanner.Find`; if empty, return. Candidates with a current cache are merged immediately (`cat.AddMod`, `MeshLibrary.AddFile`). The others are read on one background `Task`, one at a time, each in try/catch; each finished mod is merged on the main thread (queue drained from `Main._Process`), then `changed()` is invoked.
  - `bool Busy`, `string? CurrentName` (for the status line)
  - hidden mod ids are stored in `user://settings.json` under `hiddenMods` (keep the existing `language` key: read-modify-write)
  - `bool IsHidden(PieceDef def)`
  - Test hook: environment variable `VBP_MOD_DIRS` (`;`-separated plugin folders) replaces `ModScanner.PluginDirs` when set.
- `Main`: field `ModLibrary? _mods`; created in `StartApp` after `MeshLibrary.Load()` and before the autosave is loaded; skipped entirely in `_testMode` unless `VBP_MOD_DIRS` is set. `changed` → `RefreshList(); UpdateTally();` plus the Task 6/7 refreshes.

- [ ] **Step 1: Failing check.** With `VBP_MOD_DIRS=<abs research/mods/CoreWoodExtras/plugins>`, `--selftest --modwait` waits (max 120 s) for `!_mods.Busy` then prints `MODS: {entries} mods, {pieces} modded pieces, problems {n}`.
- [ ] **Step 2: Implement.**
- [ ] **Step 3: Verify first run.** Delete `<DataDir>/mods`; run. Expected `MODS: 1 mods, 320 modded pieces, problems 0`.
- [ ] **Step 4: Verify cache.** Run again; expected same line, and the log shows the mod was merged from cache (print `Mod <name>: cache`), with total start-up time within 1 s of a run without `VBP_MOD_DIRS`.
- [ ] **Step 5: Verify robustness.** Point `VBP_MOD_DIRS` at the Task 3 temp folder (truncated bundle + duplicate). Expected `MODS: 2 mods, 320 modded pieces, problems 1`, exit normally. (Duplicate prefab names are covered by Task 4's double `AddMod`.)
- [ ] **Step 6: Verify vanilla.** Unset the variable on a machine state with no BepInEx folder: no `Mod` line in the log, `_mods.Entries.Count == 0`.
- [ ] **Step 7: Commit** `feat: detect installed piece mods at launch and read them in the background`.

### Task 6: Mods in the interface

**Files:**
- Create: `app/src/Main.Mods.cs` (partial `Main`)
- Modify: `app/src/Main.cs` (`BuildUi`, `RefreshList`, `SelectPiece`, `UpdateTally`, `LevelReport`, `OnLanguageChanged`), `app/src/BuildSteps.cs` (`Export`), `app/src/Thumbs.cs` only if its cache key is not the prefab name

**Interfaces / decisions:**
- Everything below is created hidden and shown only when `_mods.Entries.Count > 0`.
- Piece panel: an `OptionButton _modFilter` above the search box: `All`, `Vanilla`, then one item per mod name. `RefreshList` applies it and always excludes hidden mods and `Missing` defs. Modded items get the tooltip suffix `\n` + `Loc.F("From mod: {0}", mod)` and a small gold `◆ ` prefix before the label.
- Top bar: button `UiTheme.Btn("Mods")` after the export menu, opening a `Window`/`AcceptDialog` built in `Main.Mods.cs`: one row per `ModEntry` — checkbox (shown = not hidden), name, `Loc.N("{0} piece", "{0} pieces", n)`, sources joined by `, `, and the problem in the warning colour when set. Toggling saves and refreshes. While `_mods.Busy`, a line `Loc.F("Reading mod: {0}…", name)` is shown there and in the status bar.
- `SelectPiece` info text for a modded piece: cost line replaced by `Loc.T("Cost: unknown (modded piece)")`, station line omitted, plus `Loc.F("From mod: {0}", def.Mod)`.
- `UpdateTally` / `LevelReport` / `BuildSteps.Export`: after the vanilla material totals, when any placed piece has `CostUnknown`, a block titled `Loc.T("Modded pieces (cost not known):")` listing `count × label` per modded piece, most numerous first.
- Mod notice: when any placed piece has `Mod != null` or is `Missing`, the tally starts with a gold line `Loc.F("This plan uses mods: {0}. It needs them in the game, and Valheim turns achievements off while mods are loaded.", names)`; missing pieces add `Loc.N("{0} piece from a mod that is not installed", "{0} pieces from a mod that is not installed", n)`.

- [ ] **Step 1: Failing check.** Extend the `--modwait` self-test: place 3 `mm_corewood_planks_4x4` next to the demo house, call `UpdateTally()`, print `MODTALLY:` + the tally text.
- [ ] **Step 2: Implement.**
- [ ] **Step 3: Verify text.** Expected in the output: the notice line naming `CoreWoodExtras`, `Modded pieces (cost not known):`, `3 ×` followed by the piece's French name (self-test runs in `fr`), and unchanged vanilla totals.
- [ ] **Step 4: Verify visually.** Screenshots with `VBP_MOD_DIRS` set: `--screenshot=… --modshot=panel` (Mods window open), `--modshot=list` (filter on the mod, a modded piece selected), `--modshot=build` (demo house + a few modded pieces, mesh shapes visible). Look at each image: real shapes (not boxes), badge visible, no clipped text in French.
- [ ] **Step 5: Verify vanilla UI.** A screenshot without mods is pixel-comparable to one taken before this task (no Mods button, no filter).
- [ ] **Step 6: Commit** `feat: mods panel, filter, cost and achievements notice`.

### Task 7: Plans and blueprints with modded pieces

**Files:**
- Modify: `app/src/Main.cs` (`LoadPlan`, the mods `changed` handler, piece visuals for `Missing`), `app/src/Main.Export.cs` (`ImportBlueprint`), `app/src/PieceVisuals.cs` if the grey placeholder look belongs there

**Decisions:**
- `LoadPlan`: an unknown prefab becomes `AddPiece(_cat.Placeholder(prefab), …)` instead of being dropped. Placeholders render as a translucent grey box, are selectable/removable/copyable like any piece, take no part in snapping search as snap sources, and have no material (stability: treated as supported, never "falls").
- Save keeps `Def.Prefab`, so placeholders round-trip unchanged.
- When a mod finishes loading (`changed`), every placed `Missing` piece whose prefab is now in `ByPrefab` is swapped for the real def at the same position/rotation, without touching undo history; then `Restabilize()`.
- `ImportBlueprint`: unknown prefabs are imported as placeholders too; the message becomes `Loc.N("{0} piece from a mod that is not installed", …)` instead of "skipped".
- PlanBuild export: unchanged code; placeholders and modded pieces are written with their prefab name.

- [ ] **Step 1: Failing check.** Self-test block (always on): write a plan file with the demo house plus one piece `zz_unknown_mod_piece`, `LoadPlan`, `SavePlan` to a second file, print `MISSING: loaded {count} placeholders {n} saved-has-prefab {bool} falls {n}`.
- [ ] **Step 2: Implement.**
- [ ] **Step 3: Verify.** Expected `MISSING: loaded 34 placeholders 1 saved-has-prefab True falls 0`; the existing `IMPORT .blueprint` line now reports 34 pieces (33 identical layout + 1 placeholder) and its message mentions 1 piece from a mod that is not installed.
- [ ] **Step 4: Verify the swap.** With `VBP_MOD_DIRS` set and an empty mod cache, `--selftest --modwait --load=<plan containing mm_corewood_planks_4x4>` prints `SWAP: before {missing>0} after 0`.
- [ ] **Step 5: Commit** `feat: keep modded and missing pieces in plans and blueprints`.

### Task 8: Texts, version, documentation

**Files:**
- Modify: `tools/i18n/make_fr.ps1`, `app/i18n/messages.pot`, `app/i18n/fr.po` (regenerated), `app/src/AppInfo.cs`, `app/project.godot`, `app/export_presets.cfg`, `CHANGELOG.md`, `README.md`, `docs/README.txt`, `docs/nexus/description_en.bbcode`, `docs/nexus/description_fr.bbcode`

- [ ] **Step 1:** Run `tools/i18n/make_pot.ps1`; add the French for every new msgid in `make_fr.ps1`; run it; Godot `--import`.
- [ ] **Step 2: Verify.** `msgfmt`-free check: a script line counting empty `msgstr` in `fr.po` prints 0; a French screenshot of the Mods panel shows no English.
- [ ] **Step 3:** Version `1.1.0` in the three files. CHANGELOG entry `1.1.0`. README / README.txt / Nexus texts: a short "Modded pieces" section — found automatically, shapes + snapping + stability, costs not known, mods needed in game so achievements off, nothing shipped, nothing sent anywhere.
- [ ] **Step 4: Full run.** Vanilla self-test (no env var) and the mod self-test both pass with the expected lines of Tasks 4–7; export the exe locally (`build/`) and launch it once with and without `VBP_MOD_DIRS`.
- [ ] **Step 5: Commit** `docs: modded pieces, version 1.1.0`. Do not tag.
