![Valheim Builder Planner](docs/logo/banner.png)

# Valheim Builder Planner

Plan your Valheim builds outside the game, with the game's own pieces, snapping and stability rules, then rebuild them in your world, 100 % vanilla.

![Valheim Builder Planner](docs/images/01_build.png)

> Unofficial fan tool. Not affiliated with Iron Gate or Coffee Stain. **No game files or data are included**: on first launch the planner reads the building pieces from *your own* Valheim installation, on your computer. Your game and saves are only read, never modified.

## Features
- **Every Hammer piece** (≈ 390) with its real shape, size, cost and crafting station, in the 36 languages of the game.
- **Snapping like in the game** (same snap points and rules), rotation in 22.5° steps.
- **Stability** computed with the game's rules (wood, core wood, stone, iron, marble…): see what holds and what would collapse before building.
- **Floor view**, **materials list** per floor, **build list export** (text checklist).
- **Rebuild guide**: step by step, foundations first, roof last, the current step highlighted in 3D.
- Copy/paste, undo, autosave, Valheim-style camera (fly, mouse look).
- Open PlanBuild (`.blueprint`) and BuildShare (`.vbuild`) files shared by the community.

## Two ways to get your build into the game
The planner is a separate program: it never changes your game. Once your plan is ready, you choose:

| | **1. Vanilla, by hand** (recommended) | **2. With the PlanBuild mod** |
|---|---|---|
| How | Keep the planner open next to the game (second screen or Alt+Tab) and rebuild with the hammer, following the **rebuild guide** (B), the floor view and the materials list. | *Export ▾ → PlanBuild blueprint* sends the plan to [PlanBuild](https://thunderstore.io/c/valheim/p/MathiasDecrock/PlanBuild/) (a separate mod, not made here). In game, it appears as see-through ghost pieces you fill in. |
| Install in the game | Nothing | PlanBuild + BepInEx + Jotunn |
| **Achievements** | **Stay on** | **Off as long as any mod is loaded** (your save is not damaged: remove the mods and they work again) |

| | |
|---|---|
| ![Guide](docs/images/02_guide.png) | ![Floor view](docs/images/03_floor_view.png) |
| ![Stability](docs/images/04_stability.png) | ![Pieces](docs/images/05_pieces.png) |

## Building mods
If you have building mods installed (BepInEx folder, r2modman or Thunderstore profiles), the planner finds them automatically and adds their pieces, marked with ◆. No mod installed: it stays plain vanilla.

- **You get:** real shapes, snap points, stability material, and translated names when the mod provides them.
- **You don't get:** material costs and crafting stations, because mods set them in their own code. These pieces are listed as "cost not known".
- **In game:** a plan with modded pieces needs those mods, and Valheim turns achievements off while mods are loaded.
- Mods are only read as data, never run. Nothing is sent anywhere and no mod data is included. A mod that can't be read is skipped and reported in the **Mods** panel.

## Install
1. Download the latest release from [GitHub Releases](https://github.com/ICCUser/valheim-builder-planner/releases) or Nexus Mods, and unzip it anywhere.
2. Run `ValheimBuilderPlanner.exe` (Windows 64-bit). Valheim must be installed (Steam is found automatically, or choose the folder).
3. First launch reads your game (about a minute). Done.

## Build from source
Godot 4.7 .NET + .NET 8 SDK. Run `run-dev.bat`, or open `app/` in Godot. `tools/Extractor` runs the same game reading from the command line.

## Code signing
The exe is not code-signed yet, so Windows SmartScreen may show "Windows protected your PC": click **More info → Run anyway**.

Every release is built from this repository by GitHub Actions, and GitHub attests it: you can check that your download was built here from the public source with
`gh attestation verify ValheimBuilderPlanner-v1.1.0-win64.zip -R ICCUser/Valheim-Builder-Planner`
(attestations are listed [here](https://github.com/ICCUser/Valheim-Builder-Planner/attestations)). Free signing through SignPath Foundation is planned once the project is more established: see [docs/CODE_SIGNING.md](docs/CODE_SIGNING.md).

## Translations
The interface is in English and French. Help translate it: see [TRANSLATING.md](TRANSLATING.md).

## License
[MIT](LICENSE). Valheim is a trademark of Iron Gate AB.

---

## 🇫🇷 En français
Planifie tes constructions Valheim hors du jeu, avec les vraies pièces, l'accroche et la stabilité du jeu, puis reconstruis-les dans ton monde. Outil de fan non officiel : **aucun fichier du jeu n'est inclus**, les données sont lues dans ta propre installation au premier lancement.

Deux façons de passer du plan au jeu :
1. **En vanilla, à la main** (recommandé) : tu reconstruis avec le marteau en suivant le guide pas à pas (touche B). Rien à installer, **tes succès restent actifs**.
2. **Avec le mod PlanBuild** : export en un clic, le plan apparaît dans le jeu en pièces fantômes à remplir. Plus rapide, mais **Valheim désactive les succès tant qu'un mod est chargé** (ta sauvegarde n'est pas abîmée, ils reviennent sans les mods).
