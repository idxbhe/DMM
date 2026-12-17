# Building `.mgsv` Packages

DMM includes a built-in MakeBite-compatible packager available in both the GUI (**Build Mod** page) and the CLI (`dmm build` and `dmm makebite`).

## Expected Mod Folder Layout

Place your mod's files inside a single source folder using standard MakeBite conventions:

```text
MyMod/
├── metadata.xml            (optional; pre-fills Name, Version, Author, etc.)
├── readme.txt              (optional; used as description if metadata.xml has none)
├── Assets/                 (QAR files packed into 00.dat / 01.dat)
│   └── tpp/
│       └── script/
│           └── my_script.lua
├── <name>_fpk/             (unpacked FPK folder; packed into <name>.fpk)
├── <name>_fpkd/            (unpacked FPKD folder; packed into <name>.fpkd)
├── GameDir/                (loose files copied relative to MGS_TPP\ on install)
│   └── mod/
│       └── my_config.lua
└── ...                     (WMV video files hashed into foxfs.xml when present)
```

### `metadata.xml` Example

If a `metadata.xml` exists at the root of the mod folder, DMM reads its fields automatically:

```xml
<?xml version="1.0" encoding="utf-8"?>
<ModEntry Name="My Mod" Version="1.0" Author="YourName" Website="https://example.com">
  <MGSVersion Version="1.0.15.4" />
  <Description>Plain text, [b]BBCode[/b], or **Markdown** description.</Description>
</ModEntry>
```

If `metadata.xml` is omitted:
- **Name** defaults to the folder name.
- **Version** defaults to `1.0`.
- **Game version** defaults to `1.0.15.4`.
- **Description** falls back to a `readme.txt` / `readme.md` in the folder if present.

## Building in the GUI

1. Open the **Build Mod** page (`Ctrl+4`).
2. Click **Choose folder** and pick your unpacked mod folder.
3. Review or edit **Name**, **Version**, **Author**, **Website**, **Made for game version**, and **Description**.
4. Inspect the **Package** preview (QAR files, FPK/FPKD packs, game folder files, videos, and any warnings). Click **Check again** after editing files in the folder.
5. Click **Build .mgsv** and choose where to save the archive.

## Building in the CLI

### `dmm build`
Writes `<ModName>.mgsv` **next to** the source folder by default (so a subsequent build won't accidentally package the previous `.mgsv`):

```powershell
dmm build .\MyMod
dmm build .\MyMod --name "My Mod" --version "1.2" --author "Me" -o .\out\my_mod.mgsv
```

### `dmm makebite`
Provided for MakeBite script compatibility. Writes `<mod-folder>\mod.mgsv` by default when `-o` is not given:

```powershell
dmm makebite .\MyMod
dmm makebite .\MyMod -o .\out\my_mod.mgsv
```

## Notes & Warnings

- **Unpacked folders cannot be added directly**: Running `dmm add .\MyMod` on an unpacked folder will remind you to pack it first with `dmm build .\MyMod`.
- **Hashed vs unhashed paths**: If both a hashed filename and its dictionary-resolved unhashed path exist in the same folder, DMM keeps the unhashed version and emits a warning so duplicates aren't packed.
- **Custom dictionaries**: DMM ships with built-in QAR and FPK dictionaries. To override them, place custom `qar_dictionary.txt` or `fpk_dictionary.txt` next to the executable or pass `--data <dir>` in the CLI.
