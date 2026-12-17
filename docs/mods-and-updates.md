# Managing Mods & Offline Updates

## How the `Mods` Folder Works

Unlike older managers that copy entire archives into the game directory, DMM reads `.mgsv` files directly from your `Mods` folder:

- **Direct `.mgsv` files**: Kept in `Mods\`. DMM stores only small manifests/metadata in `<MGS_TPP>\D-Mod\library\`.
- **`.zip` archives**: When you add a mod packed inside a `.zip`, DMM extracts the `.mgsv` next to the `.zip` in your `Mods` folder and reads from that `.mgsv`. Once you have added everything you need from the `.zip`, you can safely delete the `.zip`.
- **Adding external files**: Dragging files onto the GUI, using **Add file (`Ctrl+O`)**, or passing external paths to `dmm add` / `dmm update --from` validates the archive and copies it atomically into your `Mods` folder (using `.part` temporary files and MD5 deduplication so identical files aren't duplicated).
- **Moving the `Mods` folder**: If you move your `Mods` folder and point DMM at the new location (Settings > Mods folder or `--mods`), DMM automatically locates your installed mods by filename.

## Load Order & Conflict Resolution

MGSV mods can modify four kinds of assets:
1. **QAR archive files** (`00.dat` — scripts, models, layouts, packs)
2. **Texture archive files** (`01.dat` — `.ftex` / `.ftexs` textures)
3. **Files inside `.fpk` / `.fpkd` packs** (DMM merges packs at the individual inner-file level, just like SnakeBite, so two mods editing different files inside the same `.fpk` do **not** conflict)
4. **Game folder files (`GameDir`)** and **WMV video entries (`foxfs.xml`)**

When two enabled mods modify the exact same file:
- The mod **lower** in the load order wins.
- In the **GUI**, adding or updating a mod that clashes with existing mods prompts you to choose whether the new mod should win (placed below clashing mods) or existing mods should stay winning (placed above).
- In the **CLI**, pass `--below` (new mod wins) or `--above` (existing mods win) to `dmm add` or `dmm update`, or adjust later with `dmm order`.

## Offline Mod Updates

DMM is designed to work completely offline. When you download newer `.mgsv` or `.zip` releases of your mods, you can update them without losing your load order position or enabled/disabled state.

### How DMM Detects Updates

1. Installed mods are matched to candidate `.mgsv` / `.zip` files by mod ID (case-insensitive mod name).
2. If multiple files for the same mod exist, DMM picks the newest file by modification time (preferring loose `.mgsv` over a `.zip` on equal timestamps).
3. If the version differs from the installed version—and when both versions parse as numeric versions, the candidate is not lower—DMM offers it as an update. Numeric downgrades are never offered automatically.

### Updating Mods in the GUI

1. Place the new `.mgsv` or `.zip` file(s) into your `Mods` folder.
2. DMM automatically detects the newer version and displays:
   - An **`Update available`** badge on the mod in **Load Order**.
   - An **`Update to <version>`** button in the Load Order details pane.
   - An **`Update all (N)`** button in the top header of both **Load Order** and **Mods Folder**.
   - An **`Update`** action button on the newer file's row in **Mods Folder**.
3. Click **Update** for a single mod or **Update all (N)** to batch-update all outdated mods.
4. Click **Apply changes** to write the updated mods to the game files.

### Updating Mods in the CLI

#### From your `Mods` folder
```powershell
# Preview available updates
dmm update --check

# Update all outdated mods and apply
dmm update --all --apply

# Update one specific mod
dmm update "Infinite Heaven" --apply
```

#### Directly from a Downloads folder or USB drive (`--from`)
If you keep downloaded updates in another folder (such as `D:\Downloads`), you don't have to manually sort out which mods you already have installed:

```powershell
# Check which installed mods have updates in D:\Downloads (copies nothing)
dmm update --check --from "D:\Downloads"

# Copy ONLY the matching updates into your Mods folder, update the load order, and apply
dmm update --from "D:\Downloads" --apply
```

Uninstalled mods sitting in `D:\Downloads` are ignored and left untouched.

### Cleaning Up Old Mod Files

Old `.mgsv` versions remain in your `Mods` folder after updating so you can roll back if needed. Once you've confirmed the new version works and applied changes, you can delete old files safely:
- **GUI**: Select the old file on **Mods Folder** and press `Delete` (moves to Recycle Bin).
- **CLI**: Run `dmm delete-file old_mod_v1.0.mgsv` (permanently deletes).

DMM refuses to delete any file currently referenced by a mod in your load order.
