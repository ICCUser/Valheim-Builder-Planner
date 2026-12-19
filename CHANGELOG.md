# Changelog

## 1.1.0 — building mods
- The planner now finds the building mods installed on your computer automatically (BepInEx folder, r2modman and Thunderstore profiles). No mod installed: nothing changes.
- Modded pieces can be placed with their real shape, snap points, stability material and translated names (when the mod provides them). Tested with CoreWoodExtras and CorewoodFortified.
- Material costs and crafting stations of modded pieces are not known (mods set them in their own code): they are listed separately as "cost not known".
- New Mods panel (hide a mod's pieces), piece filter (all / vanilla / one mod), notice when a plan needs mods.
- A piece whose mod is not installed stays in your plan as a grey box instead of being lost, also when importing blueprints.
- Mods are only read as data, never run. Nothing is sent anywhere, and no mod data is included in the download.
- Stability now works like in the game: a piece past the support limit can't be placed, and removing a support breaks what it was holding (Ctrl+Z restores it). Plans and blueprints you open are never altered: their unstable pieces stay in red.

## 1.0.1
- Releases are now built by GitHub Actions from the public source, with a GitHub build provenance attestation (`gh attestation verify`), and published automatically on GitHub and Nexus Mods.
- Clearer explanation of the two ways to rebuild a plan in game: vanilla by hand (achievements stay on) or with the PlanBuild mod (achievements off while mods are loaded).
- No change to the app's features.

## 1.0.0 — first release
- Plan builds with every Hammer piece of Valheim (≈ 390), read from the player's own install on first launch (shapes, sizes, snap points, costs, stations, names in 36 languages). No game data is shipped.
- Game-accurate snapping and 22.5° rotation steps, manual snap point choice (Ctrl+wheel).
- Structural stability using the game's rules for every material; collapse warning; stability preview before placing.
- Floor view with per-floor piece lists and materials; build list export (text checklist).
- Rebuild guide: step-by-step order (floors → poles → walls → doors → beams → roof → furniture), current step highlighted, free navigation.
- Copy/paste groups, selection, undo, autosave, save/open plans.
- Optional PlanBuild support: one-click export to detected PlanBuild installs (manual, r2modman, Thunderstore) and import of PlanBuild `.blueprint` / BuildShare `.vbuild` files.
- Norse-style interface, piece thumbnails, procedural materials.
- Interface in English and French; translation template for the community.
