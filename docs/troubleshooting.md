# Troubleshooting & Recovery

## Common Issues

### "DMM is already running for this game folder" (CLI exit code `2`)
Smart Sync Lock allows one operation at a time per game folder. The GUI and CLI share `<MGS_TPP>\D-Mod\dmod.lock` during operations. You can leave an idle GUI open while running CLI commands.

- The CLI waits up to 5 seconds by default. If another operation is still running, retry when it finishes or allow more time with `dmm status --wait 30`.
- For scripts that should return immediately when busy, use `dmm --no-wait status --json`. Neither wait option interrupts the running operation.
- If a second GUI cannot open the same game folder, use the existing window. The GUI holds a separate `<MGS_TPP>\D-Mod\gui.lock` while open.
- Leave both lock files in place. DMM manages them automatically.

### "MGSV (`mgsvtpp.exe`) is still running" (Exit code `2`)
MGSV locks `00.dat`, `01.dat`, and `chunk0.dat` while running and can linger in the background for several seconds after closing or crashing.
- Wait a few seconds and retry.
- In the GUI, click **Close MGSV** at the bottom of the sidebar to end a stuck background process.

### "Game files were changed outside DMM" (Exit code `3`)
Another tool (such as SnakeBite or a manual archive edit) modified `00.dat`, `01.dat`, or `chunk0.dat` since DMM's last apply.
- **GUI**: Click **Rebuild now** in the top banner.
- **CLI**: Run `dmm apply --force`.

### Steam Replaced the Game Files (Game Update or Verify)
If Steam replaced `00.dat`, `01.dat`, or `chunk0.dat` back to retail while DMM still has a saved load order:
- **GUI**: Click **Set up and reapply** to prepare the new retail files and restore your load order, or **Stay unmodded** to clean up DMM's records.
- **CLI**: Run `dmm setup --keep-copies` followed by `dmm apply`.

### Broken Game Files
If `00.dat`, `01.dat`, or `chunk0.dat` are missing or corrupt:
- **If you kept retail copies at setup**:
  - **GUI**: Click **Restore from retail copies** in the banner.
  - **CLI**: Run `dmm restore --over-broken`.
- **Otherwise (Steam)**: Verify integrity of game files in Steam, then run **Set up** again.

### "File missing" or "Copy missing" / Damaged Library Copies
- **`File missing`**: The `.mgsv` file in your `Mods` folder was moved or deleted. Put the `.mgsv` back into your `Mods` folder (or point DMM to the new `Mods` folder in Settings / `--mods`).
- **`Copy missing` / Damaged library copy**: `dmm status` warns if any enabled mod's library record in `<MGS_TPP>\D-Mod\library\` is missing or damaged. Re-add the mod's `.mgsv` via **Mods Folder** or `dmm add <file.mgsv>`, then apply.

### Interrupted Apply, Setup, or Restore (Crash / Power Loss)
DMM writes new archives to temporary `*.NewBite_Build` files and uses a crash-recovery journal before swapping files in place:
- If DMM closed **before** swapping files, stray build files are deleted automatically on next open and the game files remain untouched.
- If DMM closed **mid-swap**, the journal finishes the interrupted operation automatically the next time you open the GUI or run any CLI command, and displays a startup note explaining what was recovered.

### A Mod's Game Folder (`GameDir`) Files Were Edited
Normal `Apply` preserves manual edits you make to a mod's loose files in `MGS_TPP\`. To overwrite your edits with the mod's original files:
- **GUI**: Select the mod in **Load Order** and click **Reapply**.
- **CLI**: Run `dmm apply --reapply "<Mod Name>"`.

## Logs & Diagnostics

- Daily logs are written to `<MGS_TPP>\D-Mod\logs\`. The GUI writes `dmod_YYYYMMDD.log` and the CLI writes `dmod_cli_YYYYMMDD.log`.
- In the GUI, open **Settings > About** (or the **Activity** page) to click **Open log file** or **Copy diagnostics**.
- When reporting an issue, include the log file from the day the problem occurred.
