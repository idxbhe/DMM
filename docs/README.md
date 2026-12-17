# Diamond Mod Manager (DMM) Documentation

Welcome to the user documentation for **Diamond Mod Manager (DMM)**, a fast, offline-first mod manager for *Metal Gear Solid V: The Phantom Pain* (Steam 1.0.15.4).

DMM uses the same `.mgsv` package format and game file layout as SnakeBite and MakeBite, so mods behave identically in-game while installing, toggling, reordering, and updating much faster.

## Documentation Index

| Guide | What it covers |
|---|---|
| [Getting Started](getting-started.md) | Requirements, installation, first-time game setup, migrating from SnakeBite, and uninstalling |
| [Desktop App (GUI) Guide](gui-guide.md) | Load Order, Mods Folder, offline updates, conflicts, Presets, Build Mod, Settings, and keyboard shortcuts |
| [Command-Line (CLI) Reference](cli-reference.md) | Every `dmm` command, flags, offline mod updates, JSON output schemas, exit codes, and SnakeBite/MakeBite compatibility |
| [Managing Mods & Updates](mods-and-updates.md) | How the `Mods` folder works, `.zip` handling, load order precedence, conflict resolution, and offline mod updates |
| [Building `.mgsv` Packages](building-mods.md) | Folder structure, `metadata.xml`, FPK/FPKD packs, `GameDir`, WMV videos, and building via GUI or CLI |
| [Troubleshooting & Recovery](troubleshooting.md) | Game updates, broken game files, missing `.mgsv` files, lock errors, logs, and restoring retail files |

## Quick Start

1. Extract DMM anywhere outside `Program Files` (for example, `C:\Games\DMM`).
2. Launch `DMM.exe` (or run `dmm status` from a terminal).
3. Select your `MGS_TPP` game folder if it wasn't auto-detected.
4. Run **Set up** (or **Take over** if SnakeBite was previously used on the game).
5. Put `.mgsv` or `.zip` mod archives into the `Mods` folder (or drag-and-drop them onto DMM), add them to your load order, and click **Apply changes** (or run `dmm apply`).

## Core Rules to Remember

- **Lower wins**: When two enabled mods modify the same file, the mod **lower** in the load order wins.
- **Keep files in `Mods`**: DMM reads mods directly from your `Mods` folder rather than duplicating every archive inside the game directory. Don't delete a `.mgsv` while it is in your load order.
- **Nothing changes until Apply**: Adding, toggling, reordering, updating, or removing mods edits your load order only; game archives (`00.dat`, `01.dat`, `chunk0.dat`) are updated when you click **Apply changes** or pass `--apply`.
- **Close MGSV first**: DMM refuses to modify game files while `mgsvtpp.exe` is running.
