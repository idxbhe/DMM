# Command-Line (CLI) Reference

DMM includes a standalone console interface (`dmm-cli.exe`, also copied next to `DMM.exe` as `DMM.com`) with zero WinForms dependency.

When `DMM.com` is placed beside `DMM.exe` in a folder on your `PATH`:
- Running `dmm` with **no arguments** launches the GUI (`DMM.exe`).
- Running `dmm <command> ...` executes the CLI directly in your terminal.

You can also invoke `dmm-cli.exe` directly from scripts or automation.

`DMM.exe` runs the CLI too whenever it is given arguments, so `DMM.exe status --json` works in terminals that resolve `dmm` to `DMM.exe` (Git Bash, for example, only looks for `.exe` and ignores `DMM.com`). Run `DMM.exe` with no arguments to open the GUI.

---

## Global Options

Global options can be placed **before or after** the command name. Use `--` to stop option parsing if a positional argument starts with `-`.

| Option | Description |
|---|---|
| `--game <dir>` | Path to the `MGS_TPP` game folder (defaults to saved `config.json`, then Steam auto-detection) |
| `--mods <dir>` | Path to the `Mods` folder (defaults to saved `config.json`, then portable `<DMM>\Mods`) |
| `--presets <dir>` | Path to the `Presets` folder (defaults to portable `<DMM>\Presets`) |
| `--data <dir>` | Optional folder containing custom `qar_dictionary.txt` / `fpk_dictionary.txt` |
| `--wait <seconds>` | Wait up to this many whole seconds for the game operation lock (default `5`, minimum `0`) |
| `--no-wait` | Try the lock once and return exit code `2` if busy (same as `--wait 0`) |
| `--json` | Emit structured, indented JSON to `stdout` (progress and warnings are suppressed or sent to `stderr`) |
| `-q`, `--quiet` | Suppress progress and informational output |
| `-h`, `--help` | Show general help or per-command help (`dmm <command> --help`) |
| `--version` | Print DMM version |

All `--key <value>` global options also accept `--key=<value>`.

## Smart Sync Lock

You can leave the GUI open while using the CLI. Only one GUI can open a given game folder (`<MGS_TPP>\D-Mod\gui.lock`). GUI operations and CLI commands that access that game take turns using `<MGS_TPP>\D-Mod\dmod.lock`. A command keeps the lock through all its steps, including `--apply`. An idle GUI leaves the operation lock available.

The wait limit only affects lock acquisition. It does not limit how long a command can run. If you specify more than one wait option, the last one wins.

```powershell
dmm --wait 30 add "D:\Downloads\MyMod.mgsv" --apply
dmm status --no-wait --json
```

Daily logs in `<MGS_TPP>\D-Mod\logs\` are separate for the GUI (`dmod_YYYYMMDD.log`) and the CLI (`dmod_cli_YYYYMMDD.log`).

---

## Exit Codes

| Code | Name | Meaning |
|---|---|---|
| `0` | `Ok` | Command succeeded |
| `1` | `Error` | Usage error, unknown option/command, corrupt input, or unexpected failure |
| `2` | `Locked` | The game operation lock was still busy when the wait expired, or `mgsvtpp.exe` is running |
| `3` | `InvalidState` | Game files are in the wrong state (e.g., not set up, external change without `--force`, pending Steam restore, deleting an in-use mod file) |
| `4` | `NotFound` | Game folder, file, mod name/ID, or preset was not found |

In `--json` mode, errors print to `stdout` as:

```json
{
  "error": "Error message...",
  "code": 4
}
```

---

## Game Lifecycle Commands

### `dmm status`
Inspects the game folder, DMM state, SnakeBite presence, pending changes, damaged library copies, and resolved folders.

```powershell
dmm status
dmm status --json
```

### `dmm setup [--keep-copies | --no-copies]`
Prepares unmodified retail game files for modding (defaults to `--keep-copies`). Non-Steam installs always keep retail copies.

```powershell
dmm setup --keep-copies
dmm setup --no-copies
```

### `dmm takeover`
Takes over an existing SnakeBite installation, removes SnakeBite's applied mod changes, and initializes DMM state.

```powershell
dmm takeover
```

### `dmm restore [--finish | --cancel | --over-broken]`
Restores the game to retail files.

- `dmm restore` — Restores immediately using valid `*.original` copies, or removes mods and prepares for Steam file verification.
- `dmm restore --finish` — Completes a pending Steam-verify restore once retail files are back.
- `dmm restore --cancel` — Cancels a pending Steam-verify restore and keeps your load order.
- `dmm restore --over-broken` — Restores broken game files directly from verified saved `*.original` copies.

---

## Mod Management Commands

Mod arguments (`<mod>`) match either the exact library **ID** or the mod **Name** (case-insensitive).

### `dmm list [--enabled | --disabled] [--search <query>]`
Lists mods currently in the load order (1-based position; lower numbers apply first, higher numbers win conflicts).

```powershell
dmm list
dmm list --enabled --json
dmm list --search "Infinite Heaven"
```

### `dmm folder [--installed | --uninstalled] [--search <query>]`
Lists `.mgsv` and `.zip` mods found in the `Mods` folder. Works even before `--game` is configured.

```powershell
dmm folder
dmm folder --uninstalled
dmm folder --search "camo" --json
```

Status tags in text mode: `[NEW]` not in load order, `[IN ]` installed at same version, `[UPD]` different version in load order.

### `dmm add <file-or-dir...> [--above | --below] [--apply]`
Adds one or more `.mgsv`/`.zip` files or folders containing them to the load order.

- External files (outside the `Mods` folder) are validated first and copied into the `Mods` folder with MD5 deduplication.
- Adding a mod whose name already exists in the load order updates it in place and preserves its enabled state.
- `--above` places newly added/updated mods above any mods they conflict with (existing mods win).
- `--below` places them below any mods they conflict with (new mods win).
- `--apply` immediately writes changes to the game files.

```powershell
dmm add "D:\Downloads\MyMod.mgsv" --below --apply
dmm add "D:\ModPackFolder" --apply
```

### `dmm update [<mod...> | --all] [--from <file-or-dir>...] [--check] [--above | --below] [--apply]`
Checks for or installs **offline updates** for mods already in your load order.

- Without `--from`, scans your `Mods` folder for newer versions of installed mods.
- With one or more `--from <path>` arguments (e.g., a Downloads folder or USB drive), scans those local files/folders and **only** matches mods already in your load order (uninstalled mods in `--from` are ignored and never copied).
- `--check` (or `--dry-run`) lists available updates without copying files or modifying the load order.
- Numeric downgrades (e.g., `1.0` when `2.0` is installed) are never offered.
- Updated mods keep their load order position and enabled/disabled state unless `--above` or `--below` is specified.

```powershell
# Check Mods folder for newer versions
dmm update --check

# Update all outdated mods from the Mods folder and apply
dmm update --all --apply

# Update a single mod
dmm update "Infinite Heaven" --apply

# Check and apply updates from an external Downloads folder
dmm update --check --from "D:\Downloads" --json
dmm update --from "D:\Downloads" --apply
```

### `dmm remove (<mod...> | --all) [--apply]`
Removes specified mods (or all mods with `--all`) from the load order. Source files remain in the `Mods` folder.

```powershell
dmm remove "My Mod" --apply
dmm remove --all --apply
```

### `dmm enable (<mod...> | --all) [--apply]`
### `dmm disable (<mod...> | --all) [--apply]`
Enables or disables mods in the load order without removing them.

```powershell
dmm disable "Mod A" "Mod B" --apply
dmm enable --all --apply
```

### `dmm order <mod> (--to <pos> | --above <other> | --below <other>) [--apply]`
Changes a mod's position in the load order (`1` = top; lower mods override higher mods).

```powershell
dmm order "Mod A" --to 1
dmm order "Mod A" --below "Mod B" --apply
```

### `dmm conflicts [--all] [--mod <mod>]`
Displays shared files and which mod currently wins each file.

- Default shows conflicts among **enabled** mods only.
- `--all` includes disabled mods (potential conflicts).
- `--mod <mod>` filters to conflicts involving a specific mod.

```powershell
dmm conflicts
dmm conflicts --all --mod "Mod A" --json
```

### `dmm apply [--force] [--reapply <mod>]`
Applies the current load order to the game files (`00.dat`, `01.dat`, `chunk0.dat`, `GameDir`, and WMV entries).

- `--force` (`-f`): Rebuilds even if game files were modified outside DMM.
- `--reapply <mod>`: Rewrites that mod's `GameDir` files over any manual edits made on disk.

```powershell
dmm apply
dmm apply --force
dmm apply --reapply "Infinite Heaven"
```

### `dmm delete-file <file...>`
Permanently deletes `.mgsv` or `.zip` files from inside the `Mods` folder.

- Accepts either full paths inside the `Mods` folder or bare filenames (e.g., `old_mod.mgsv`).
- Validates every argument before deleting anything.
- Refuses paths outside the `Mods` folder, directories, or any file currently referenced by a mod in the load order (remove the mod with `dmm remove` first).

```powershell
dmm delete-file old_mod.mgsv
```

---

## Preset Commands

### `dmm preset list`
Lists all saved presets in the Presets folder with enabled/total mod counts and timestamps.

### `dmm preset save <name>`
Saves the current load order and enabled states as `<name>.nbpreset.json`.

### `dmm preset load <name-or-file> [--use-other-versions] [--apply]`
Loads a saved preset by name or file path.

- `--use-other-versions`: Allows matching a mod in the `Mods` folder whose version differs from the version recorded in the preset.
- `--apply`: Applies the loaded preset immediately.

### `dmm preset delete <name-or-file>`
Deletes a preset by name or file path.

```powershell
dmm preset save "Stealth Run"
dmm preset list --json
dmm preset load "Stealth Run" --use-other-versions --apply
dmm preset delete "Stealth Run"
```

---

## Package Builder Command

### `dmm build <mod-folder> [-o <output.mgsv>] [options]`
Builds a MakeBite-compatible `.mgsv` archive from an unpacked mod folder.

| Option | Description |
|---|---|
| `-o`, `--output <file>` | Output `.mgsv` path (default: `<parent-of-folder>\<ModName>.mgsv`, outside the source folder) |
| `--name <name>` | Override mod name |
| `--version <ver>` | Override mod version |
| `--author <author>` | Override author |
| `--website <url>` | Override website URL |
| `--game-version <ver>` | Override target game version (default `1.0.15.4`) |
| `--description <text>` | Override description |

```powershell
dmm build .\my_mod --version 1.2 -o .\dist\my_mod_1.2.mgsv --json
```

---

## SnakeBite & MakeBite Compatibility Proxy

DMM can drop into existing SnakeBite / MakeBite automation scripts.

### SnakeBite Flags (`dmm sb ...` or auto-detected directly)
Invoking `dmm` directly with SnakeBite flags (`-i`, `-u`, `-c`, `-d`, `-s`, `-x`, `-completeuninstall`) or a `.mgsv`/`.zip` path automatically routes through the SnakeBite compatibility proxy:

| Flag | Behavior in DMM |
|---|---|
| `-i <path...>` | Install/update `.mgsv` or `.zip` mod(s) and apply immediately |
| `-u <mod-name...>` | Remove mod(s) by name/ID and apply immediately |
| `-d` | Force apply (equivalent to resetting SnakeBite's `DatHash`) |
| `-c`, `-s`, `-x` | Accepted for script compatibility |
| `-completeuninstall` | Must be the only SnakeBite flag; restores game to retail (`dmm restore`) |

```powershell
dmm -i "C:\Mods\MyMod.mgsv" -c -d -x
dmm -u "My Mod" -x
dmm -completeuninstall
dmm sb -i "C:\Mods\MyMod.mgsv" --json
```

### MakeBite Builder (`dmm makebite <mod-folder> [-o <output.mgsv>]`)
Matches MakeBite's default output path (`<mod-folder>\mod.mgsv`) when `-o` is omitted:

```powershell
dmm makebite .\my_mod
dmm makebite .\my_mod -o .\release\my_mod.mgsv
```
