# Modded building pieces — design

Date: 2026-11-15. Target version: 1.1.0. Status: approved by the user on 2026-11-15.

## Intent
A Nexus user (MagicMikeMods, author of CorewoodExtras and CorewoodFortified) asked for modded pieces in the planner.
Players who build with piece mods want to plan with those pieces too. The planner must keep its core promise: it ships no
game or mod data, and reads everything from the player's own computer.

## Goals
- Pieces from the building mods **installed on the player's computer** can be placed in the planner with their real
  shape, snap points and structural stability, next to the vanilla pieces.
- It works for any mod that stores its pieces in a Unity asset bundle with a `Piece` component (no per-mod code).
  First mods to validate: CorewoodExtras and CorewoodFortified.
- The user always knows which pieces come from a mod, and that a plan using them needs the mods in game
  (so achievements are off while playing that way).

## Non-goals (this version)
- Material costs and crafting station of modded pieces (see "Costs").
- Mods that create their pieces entirely in code (no prefab in a bundle), or that only change vanilla pieces.
- Downloading mods, or shipping any mod data with the planner.
- Custom Hammer categories added by mods.

## Anti-goals
- A user with no mods installed must see no difference: no slowdown, no new prompts, nothing mod-related.
- The planner must never depend on a particular mod: a mod that changes or breaks must not break the planner.
- Never show a guessed cost as if it were real.
- Never run a mod's code. Mod files are only parsed as data, read-only.

## What the spike showed (CoreWoodExtras 2.4.6, `plugins/corewood_new`)
- Our reader opens the bundle (Unity 6000.0.76f1, type trees present): 320 pieces, all with WearNTear
  (material type, supports), snap points with the game's tag (20000), colliders.
- Names are `$piece_…` tokens translated in the mod's `Translations/<Language>/*.json` (9 languages).
- Costs and crafting station are **not** in the bundle: the mod sets them in its DLL (Jotunn `PieceConfig`).
- 94 % of meshes use Unity mesh compression (`m_MeshCompression` ≠ 0, data in `m_CompressedMesh`), which
  `MeshExtract` currently skips: only 188 of 320 pieces got a shape.

## Approaches considered
- **A. Scan the installed mods' bundles; costs unknown.** Shapes, snapping and stability for any bundle-based mod.
  Simple and honest; no cost for modded pieces. **Chosen.**
- **B. A + read costs from the mod's DLL** by static analysis (no execution). Could give costs with no user action,
  but depends on how each author wrote their code. **To be tried as a separate spike after A**; not part of this design.
- **C. A + a small optional companion mod** that dumps exact costs from inside the game. Exact for every mod, but a
  second project to maintain and one more step for the user. Kept as a later option if B fails.

## Design

### Finding mods
Look for mods in the same places the PlanBuild export already knows (`PlanBuildExport.Targets`): the game's
`BepInEx/plugins`, and each r2modman / Thunderstore Mod Manager profile's `BepInEx/plugins`.
A "mod" is a folder (or the plugins root) containing at least one Unity asset bundle with pieces. A bundle is
recognised by its file signature (`UnityFS`), not by its name or extension.

### Speed rules
- Launch-time detection only lists files and reads the first 8 bytes of each candidate (`UnityFS` signature).
  DLL-only mods are never opened. No network access, ever (no Nexus/Thunderstore lookups).
- A bundle is opened once: the result is cached by path + size + date, including "contains no pieces".
- Reading happens on a background thread after the vanilla catalog is usable. Measured on CoreWoodExtras
  (86 MB, 320 pieces): opening and walking the whole bundle takes about 0.7 s; shape extraction comes on top.

### Reading a mod (shared/GameData)
New `ModExtractor`, reusing the piece and mesh reading of `GameExtractor` (refactored so both share it):
- every root GameObject with a `Piece` component and a `WearNTear` component becomes a piece
  (there is no hammer piece table in a mod bundle);
- prefab name, name token, category, material type, supports, snap points, colliders, shape: same as vanilla;
- resources: empty, flagged `costUnknown`; station: unknown;
- names: from the mod's translation files when they follow the common Jotunn layout
  (`Translations/<Language>/*.json`, token → text), mapped to the game's language codes; otherwise a readable name
  made from the prefab name.
- pieces whose shape cannot be read still load, shown with their collider boxes (existing fallback).

`MeshExtract` gains a decoder for Unity compressed meshes (packed vertices, normals, UVs are not needed, triangles),
so that the shapes of such mods are read. This also benefits any vanilla mesh that might be compressed in the future.

### Storage
One folder per mod under the user data dir: `mods/<modId>/pieces.json`, `meshes.bin`, `extract_info.json`
(source path, size and date of each bundle, to detect updates). Same formats as the vanilla data, plus per piece:
`mod` (display name) and `costUnknown`. Nothing is written next to the exe or into the game/mod folders.

### In the app
- **Automatic.** At every launch the planner looks for installed mods (a quick file listing). No mod found: the
  planner is plain vanilla, exactly as today, with nothing mod-related on screen. Mods found: new or changed bundles
  are read in the background with a small progress indicator (the app is usable meanwhile, vanilla pieces first);
  already-read mods load from the cache instantly. A mod that was removed disappears from the catalog at next launch.
- **Mods panel.** A "Mods" entry appears in the menu only when mods were found. It lists them (name, source, piece
  count, any problem) with a checkbox to hide a mod's pieces. Everything found is on by default.
- **No dependency on any mod.** There is no per-mod code and no list of supported mods: the reader only relies on
  Valheim's own `Piece` / `WearNTear` components, which every piece mod must use for the game itself to accept its
  pieces. Each mod, and each piece inside it, is read in isolation: if a mod updates and becomes unreadable (or
  partly), that mod (or that piece) is skipped and reported in the Mods panel; the rest of the planner, the other
  mods and the vanilla pieces are unaffected. A mod read failure can never block the launch.
- **Catalog.** Enabled mods' pieces join the catalog in the vanilla categories they declare, with a badge and a
  filter "All / Vanilla / <mod name>" in the piece panel. Prefab-name clashes with vanilla: vanilla wins, the modded
  one is skipped and reported in the panel.
- **Details panel.** Shows "From mod: <name>" and "Cost: unknown (modded piece)".
- **Materials list / build list export / guide.** Vanilla costs are totalled as today; modded pieces are listed
  separately by name and count under "Modded pieces — cost not known".
- **Mod notice.** As soon as a plan contains a modded piece, a discreet permanent notice says the plan needs the
  listed mods in game, and that Valheim disables achievements while mods are loaded.
- **Plans.** Saved plans keep prefab names as today. Opening a plan whose modded pieces are not available (mod not
  enabled or not installed) keeps them as grey placeholder boxes with their name, never drops them silently, and
  tells the user which pieces are missing.
- **PlanBuild.** Export already writes prefab names, so modded pieces export as-is. Import no longer skips pieces
  that belong to an enabled mod.
- **Stability.** Uses the material type and supports read from the mod, with the game's rules, as for vanilla.

### Texts
New UI texts in English, French translation in `fr.po`. README, Nexus description and CHANGELOG get a short
"Modded pieces" section stating the limits (costs unknown, mods needed in game, achievements).

## Verification
- Automated: self-test reading a mod bundle fixture path given on the command line (not shipped): piece count,
  snap points, a decoded compressed mesh's vertex/triangle counts; plan round-trip with modded and missing pieces.
- Manual: CorewoodExtras and CorewoodFortified read from a test folder; screenshots of the Mods panel, the piece
  list with filter, and a small build mixing vanilla and modded pieces.
- Vanilla regression: existing self-tests unchanged, launch identical when no mod is installed.
- Robustness: a corrupted bundle, a bundle without pieces and a non-bundle file in `plugins` are each skipped
  without error; the app starts and the Mods panel reports the problem.

## Left to the builder
- Exact UI layout of the Mods panel and badge, in the existing Norse style.
- Internal shape of the shared reading code and of the compressed-mesh decoder.
- How mod ids and display names are derived (manifest.json when present, else folder name).

## Calls made without asking (to be confirmed with the design)
- Mods are detected automatically at launch (decided by the user); found mods are on by default and can be hidden.
- All locations are scanned (game folder and every r2modman / Thunderstore profile); the same mod found twice is
  read once (same bundle size and date), listed with its sources.
- Modded pieces without a readable shape still appear, as boxes.
- Missing modded pieces in a plan become placeholders rather than being removed.
