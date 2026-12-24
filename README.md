# DMM (Diamond Mod Manager) 
https://www.nexusmods.com/metalgearsolidvtpp/mods/2648

A mod manager for Metal Gear Solid V: The Phantom Pain, written from scratch on how SnakeBite installs mods. It uses the same `.mgsv` mods and they end up the same in game, but installing, removing and reordering mods is much quicker; SnakeBite takes significantly longer.

Needs the Steam version of the game (1.0.15.4), Windows and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).

## How to use

1. Unzip DMM anywhere outside Program Files and run `DMM.exe`.
2. Put your `.mgsv` mods (or the `.zip` they came in) in the `Mods` folder next to `DMM.exe` and leave them there. Dragging them onto the DMM window does the same: it copies them into the Mods folder.
3. Set up the game when DMM asks, then open the **Mods Folder** tab, add the mods you want to your load order and press **Apply changes**.

Fresh game files are best. If SnakeBite has been used on the game, DMM offers to take it over: it cleans SnakeBite's changes out of the game files, then you add your mods again in DMM. Stick to one manager after that.

When two mods change the same file, the lower one in the load order wins.

## Command line (CLI)

`dmm-cli.exe` (also shipped as `DMM.com` beside `DMM.exe`, so `dmm` without arguments opens the GUI while `dmm <command>` runs in the terminal; `DMM.exe` itself runs the CLI whenever it gets arguments, which keeps `dmm <command>` working in Git Bash where `dmm` resolves to `DMM.exe`) covers DMM's workflows without WinForms:

- **Game**: `status`, `setup [--keep-copies | --no-copies]`, `takeover`, `restore [--finish | --cancel | --over-broken]`
- **Mods**: `list [--enabled | --disabled] [--search <q>]`, `folder [--installed | --uninstalled] [--search <q>]`, `add <path...> [--above | --below] [--apply]`, `update [<mod...> | --all] [--from <path>...] [--check] [--above | --below] [--apply]`, `remove (<mod...> | --all) [--apply]`, `enable`/`disable (<mod...> | --all) [--apply]`, `order <mod> (--to <n> | --above <m> | --below <m>) [--apply]`, `conflicts [--all] [--mod <mod>]`, `apply [--force] [--reapply <mod>]`, `delete-file <file...>`
- **Presets & builder**: `preset <list | save <name> | load <name-or-file> [--use-other-versions] [--apply] | delete <name>>`, `build <folder> [-o <out.mgsv>] [--name ...] [--version ...]`
- **SnakeBite / MakeBite compatibility**: `sb` (or direct flags `-i`, `-u`, `-c`, `-d`, `-s`, `-x`, `-completeuninstall`) and `makebite <folder> [-o <out.mgsv>]`
- **Global options**: `--game <dir>`, `--mods <dir>`, `--presets <dir>`, `--wait <seconds>`, `--no-wait`, `--json`, `-q`/`--quiet`, `-h`/`--help`, `--version`
- **Exit codes**: `0` ok, `1` error/usage, `2` locked (another operation or MGSV running), `3` invalid state, `4` not found

You can keep the GUI open. It refreshes automatically after CLI changes to the same game. The CLI waits up to five seconds for a busy game folder. Use `--wait 30` to wait longer or `--no-wait` to exit immediately if busy.

See [docs/README.md](docs/README.md) for full end-user documentation (GUI guide, CLI reference, offline mod updates, building `.mgsv` packages, and troubleshooting).

## Uninstalling

Settings > Restore game to retail. Then delete the DMM folder and `MGS_TPP\D-Mod`.

## Problems

Logs are in `MGS_TPP\D-Mod\logs`. Send the one from the day it went wrong.

Coming from a D-Mod test build: it's the same manager renamed. Copy your `Mods` and `Presets` folders next to `DMM.exe` and delete the old one.

## Credits

SnakeBite and MakeBite by Topher Sheridan, kept going by TinManTex and kapuragu. GzsTool by Atvaark. CityHash by Google. Inter and Atkinson Hyperlegible Next fonts.

MIT licence, see `LICENSE` and `THIRD-PARTY-NOTICES.md`.
