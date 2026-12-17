# Getting Started

## Requirements

- **Game**: *Metal Gear Solid V: The Phantom Pain* (Steam version `1.0.15.4` recommended; non-Steam installs are supported and always keep local retail backups).
- **OS**: Windows (x64) for the desktop GUI (`DMM.exe`); the CLI (`dmm-cli.exe` / `DMM.com`) targets `.NET 10`.
- **Runtime**: [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0).

## Installing DMM

1. Unzip the DMM archive to a writable folder **outside** `Program Files` (e.g., `C:\Tools\DMM` or `D:\Games\DMM`).
2. Keep `DMM.exe`, `DMM.com` / `dmm-cli.exe`, and any shipped files in the same folder.
3. Because DMM is portable, it stores its `Mods` and `Presets` folders right next to `DMM.exe` by default (falling back to `Documents\NewBite Mods` and `Documents\NewBite Presets` if the program folder is read-only).

### Where DMM Stores Data

| Data | Location |
|---|---|
| User settings (`config.json`) | `%LOCALAPPDATA%\NewBite\config.json` |
| Default `Mods` folder | `<DMM folder>\Mods` (configurable in Settings or `--mods`) |
| Default `Presets` folder | `<DMM folder>\Presets` (configurable via `--presets`) |
| Game state, backups, library metadata & logs | `<MGS_TPP>\D-Mod\` |
| Daily log files | `<MGS_TPP>\D-Mod\logs\` |

## First-Time Game Setup

Before mods can be installed, MGSV's archives must be prepared in the SnakeBite-compatible split layout (`00.dat`, `01.dat`, `chunk0.dat`, and custom chunks).

### Starting from Clean (Retail) Game Files

- **GUI**: Click **Set up** in the banner at the top of the window (or go to **Settings > Game files > Set up**).
- **CLI**:
  ```powershell
  dmm setup --keep-copies
  ```

Setup asks whether to keep retail backup copies (`*.original` files inside `master\`):

- **Keep copies (`--keep-copies`, default)**: Saves verified copies of retail `00.dat`, `01.dat`, and `chunk0.dat` so DMM can restore the game to retail offline without a Steam verify download. Required on non-Steam installs.
- **No copies (`--no-copies`)**: Saves disk space on Steam installs; restoring to retail later uses Steam's *Verify integrity of game files*.

### Migrating from SnakeBite (Take Over)

If SnakeBite has already prepared or modded your game:

1. Close SnakeBite and MGSV.
2. Open DMM (or run `dmm status`). DMM detects the SnakeBite installation and reports how many SnakeBite mods were found.
3. Click **Take over** (or run `dmm takeover`).
4. DMM cleans SnakeBite's installed mod changes out of the game files while preserving the prepared layout, bringing the game to a clean managed baseline.
5. Add your `.mgsv` files in DMM and apply.

> **Important**: Stick to one mod manager after taking over. Running SnakeBite after DMM will modify archives outside DMM's records and trigger an external-change warning.

### Migrating from an Earlier D-Mod Test Build

DMM is the renamed continuation of D-Mod. Copy your existing `Mods` and `Presets` folders next to `DMM.exe` and remove the old build folder. Older `<MGS_TPP>\NewBite` state folders are automatically migrated to `<MGS_TPP>\D-Mod` on open.

## Launching the Game

- **GUI**: Click **Launch MGSV** at the bottom of the left navigation rail. While `mgsvtpp.exe` is running, the button switches to **Close MGSV** so you can terminate a hung background process if needed.
- **CLI**: Launch MGSV normally via Steam or `mgsvtpp.exe` after `dmm apply` completes.

## Restoring to Retail & Uninstalling DMM

### Restore via GUI
1. Go to **Settings > Game files > Restore** (Restore game to retail).
2. If retail backup copies (`*.original`) exist and verify cleanly, DMM restores the game immediately.
3. If you chose not to keep copies, DMM removes all mods and asks you to verify game files in Steam, then click **Finish restore**. (You can click **Cancel restore** at any point before finishing to keep your load order.)

### Restore via CLI
```powershell
dmm restore
# If no retail copies were kept, verify game files in Steam, then run:
dmm restore --finish
```

### Complete Removal
After restoring the game to retail:
1. Delete your DMM program folder (keep `Mods` and `Presets` elsewhere if you want to back them up).
2. Delete `<MGS_TPP>\D-Mod`.
3. Optionally delete `%LOCALAPPDATA%\NewBite`.
