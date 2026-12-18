# Desktop App (GUI) Guide

Run `DMM.exe` (or run `dmm` with no arguments from a terminal when `DMM.com` is next to `DMM.exe`) to open the desktop interface.

## Navigation

The left navigation rail switches between six pages (also accessible with `Ctrl+1` through `Ctrl+6`):

1. **Load Order (`Ctrl+1`)**: Your active and inactive mods, installation order, conflict filters, and Apply controls.
2. **Mods Folder (`Ctrl+2`)**: Every `.mgsv` and `.zip` archive detected in your `Mods` folder.
3. **Presets (`Ctrl+3`)**: Saved load order snapshots you can switch between.
4. **Build Mod (`Ctrl+4`)**: MakeBite-compatible `.mgsv` package builder.
5. **Activity (`Ctrl+5`)**: Card-based activity feed showing today's GUI and CLI actions (adds, updates, toggles, reorders, applies, presets, builds, warnings, and errors) with filters (**All**, **Changes**, **Warnings**, **CLI**), search (`Ctrl+F`), Copy, and Clear view.
6. **Settings (`Ctrl+6`)**: Game path, setup/takeover/restore actions, Mods folder, and appearance options.

At the bottom of the rail sits **Launch MGSV** (which turns into **Close MGSV** while the game is running).

---

## Using the GUI and CLI together

Leave DMM open while running commands for the same game folder. During a longer operation, the bottom-right corner shows **Locked** and the active command. Editing pauses until the command finishes. If you open the window during a CLI operation, it waits and opens the game folder automatically.

After a CLI command adds, updates, removes, toggles, or reorders mods, DMM refreshes the load order, details, conflicts, and installed badges. Search and filters stay in place. Clear them if a mod you expect is hidden. Use the same Mods folder in both interfaces to see the same files.

If you run `dmm add` without `--apply`, review **Changes not applied** before launching MGSV. Applying writes all pending changes, including changes you made in the other interface. If DMM detects that a CLI command changed the list while you were confirming an action, it cancels that action. Review the refreshed list before trying again.

## Load Order Page

The Load Order determines which mods are installed and which mod wins when two mods edit the same file. **Lower mods override higher mods.**

### Managing Mods
- **Enable / Disable**: Click a mod's toggle switch or press `Space`. With multiple mods selected (`Ctrl+Click` or `Shift+Click`), toggling switches the entire selection; hold `Ctrl` or `Shift` while clicking a switch to toggle only that single row. Use **Enable all / Disable all** in the toolbar to flip the whole list.
- **Reorder**: Drag rows up or down, use the Up/Down toolbar buttons, or press `Ctrl+Up` / `Ctrl+Down`. Reordering is available when sorting by **Load Order** without active search/filters.
- **Remove**: Select one or more mods and click the trash icon or press `Delete`. Removing removes the mod from the load order (its `.mgsv` stays in the `Mods` folder).
- **Copy Load Order**: Click the copy icon in the toolbar to copy your current load order as plain text for sharing or troubleshooting.
- **Apply Changes**: Click **Apply changes** in the top-right header whenever *"Changes not applied"* appears.

### Filtering & Sorting
- **Search (`Ctrl+F`)**: Filters by mod name, author, or source filename (press `Esc` to clear).
- **Sort**: Sort by **Load Order**, **Name**, or **Date** (click again to toggle ascending/descending).
- **On/Off filter**: Switch between **All**, **On**, and **Off**.
- **Show Conflicts**: Displays only mods that share files with at least one other mod in the load order, and highlights linked clashing mods when you select a row.

### Row Badges

| Badge | Meaning |
|---|---|
| `Wins N` | Shares `N` files with other enabled mods and currently wins them |
| `N replaced` | Mods lower in the list override `N` of this mod's shared files |
| `Update available` | A newer version of this mod exists in your `Mods` folder |
| `Outside Mods folder` | DMM is reading this mod from a path outside your current `Mods` folder |
| `File missing` | The source `.mgsv` is missing from the `Mods` folder |
| `Copy missing` | DMM's internal library record/copy is missing or damaged |
| `Not active` | Shown in *Show Conflicts* mode when a clash involves a disabled mod |

---

## Mods Folder Page

DMM watches your `Mods` folder automatically and lists every readable `.mgsv` and `.zip` archive inside it.

- **Add a single mod**: Click **Add** on a row, double-click/press `Enter`, or click **Add to load order** in the details pane.
- **Add all**: Click **Add all** in the header to append every uninstalled mod currently listed to the end of the load order.
- **Add file (`Ctrl+O`)**: Pick `.mgsv` or `.zip` files from anywhere on disk; DMM copies them into your `Mods` folder (deduplicating identical files automatically). Dragging and dropping files anywhere onto the DMM window does the same.
- **Update available mods**:
  - Click **Update** on a specific mod row (or **Update to \<version\>** in the Load Order details pane).
  - Click **Update all (N)** in the top header of either **Load Order** or **Mods Folder** to update every outdated mod at once while keeping their positions and enabled states.
- **Filter**: Switch between **All**, **Installed**, and **Not installed**, and search by mod name, author, or filename.
- **Delete file (`Delete`)**: Moves a `.mgsv` or `.zip` file from the `Mods` folder to the Windows Recycle Bin. DMM blocks deleting a file that an installed mod in the load order currently reads from until you remove that mod first.
- **Change folder**: Switch to a different `Mods` folder at any time.

---

## Details Pane

Selecting any mod on **Load Order** or **Mods Folder** opens its details on the right:

- **Action buttons**:
  - **Add to load order / Update in load order** (Mods Folder view)
  - **Update to \<version\>** (Load Order view, shown when a newer file is in your `Mods` folder)
  - **Enable / Disable**, **Reapply** (restores a mod's `GameDir` files over manual edits), **Remove**, **Delete file**, and **Show file** (opens Explorer with the file selected)
- **Overview tab**: Conflict callout, metadata facts (version, author, clickable website link, target game version, file info, installed file summary), and formatted description (plain text, BBCode, and Markdown supported).
- **Files tab**: Every QAR file, texture, FPK/FPKD pack entry, `GameDir` file, and WMV video the mod installs, with hashes and notes.
- **Conflicts tab**: Every shared file involving this mod, the mods in load order touching it, and which mod currently wins.

---

## Presets Page

Presets store your load order and each mod's enabled/disabled state as `.nbpreset.json` files.

- **Save current as preset**: Saves the current load order under a name you choose.
- **Update preset (save icon)**: Overwrites the selected preset with your current load order.
- **Load**: Restores the preset's order and enabled states (matching mods in your `Mods` folder). If a preset references a version that differs from what is in your `Mods` folder, DMM asks whether to use the available version. Click **Apply changes** afterward to write the preset to the game.
- **Delete (`Delete`)**: Deletes the selected preset file.

---

## Settings Page

- **Game**: Change or open the `MGS_TPP` folder; open the `<MGS_TPP>\D-Mod` data folder.
- **Game files**: Run **Set up**, **Take over**, **Restore**, **Finish restore**, **Open Steam verify**, or **Cancel restore**.
- **Mods**:
  - **Mods folder**: Change or open the folder DMM watches.
  - **Apply dropped mods right away**: Automatically applies newly dropped mods when there are no conflicts and no other pending changes.
  - **Show file names**: Lists and sorts mods by filename instead of the author's mod name.
- **Appearance**:
  - **Theme**: Light or Dark.
  - **Font preset**: Applies *Inter* (Default) or *Atkinson Hyperlegible Next* (Readability) across all elements, with a **Reset** button whenever custom per-element fonts are active.
  - **Per-element fonts**: Choose a built-in font independently for **Headings**, **Mod names & labels**, **Body & captions**, and **Description** (*Inter*, *Inter Display* for headings, *Atkinson Hyperlegible*, *IBM Plex Mono*, *Intel One Mono*, *JetBrains Mono*, or *Lilex*) without changing sizes.
  - **Layout**: Comfortable or Compact (tighter spacing and single-line rows).
  - **Fade out status messages**: Toggle whether bottom status messages fade after 10 seconds.
- **About**: Shows DMM version, **Copy diagnostics**, and **Open log file**.

---

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+1` – `Ctrl+6` | Switch sidebar pages (Load Order, Mods Folder, Presets, Build Mod, Activity, Settings) |
| `Ctrl+F` | Focus the search box on the current page |
| `Esc` (in search) | Clear search and return focus to the list |
| `Ctrl+O` | Open the **Add file** dialog |
| `Ctrl+A` | Select all rows in the Load Order |
| `Space` | Toggle enabled/disabled for selected mod(s) in Load Order |
| `Ctrl+Up` / `Ctrl+Down` | Move selected mod(s) up or down in Load Order |
| `Enter` | Add/update selected mod (Mods Folder) or load selected preset (Presets) |
| `Delete` | Remove selected mod(s) (Load Order), delete file (Mods Folder), or delete preset (Presets) |
