# E-Day Asset Extractor

An unofficial tool for exporting textures, meshes, audio and maps from your own install of the
**Gears of War: E-Day** multiplayer beta. It has a Windows GUI and a cross-platform command-line exporter.

> **Not affiliated with Microsoft, Xbox Game Studios or The Coalition.** This project ships no game
> files and no mappings. Use it only on a copy of the game you own, and respect the game's terms of
> use. Don't redistribute extracted assets.

Runs completely offline. No network calls, no telemetry. See [PRIVACY.md](PRIVACY.md).

![The main window](docs/images/main.png)

## What it does

- Textures and materials to PNG.
- Meshes to textured glTF 2.0 (`.glb`), with the full-detail Nanite geometry when a mesh has it.
- Wwise audio to `.wav` through vgmstream. You also get extra copies named after each game event
  (`Play_Gnasher_Fire_PLYR.wav`) and after each media file's real audio name, under `AudioByMedia/`
  with `audio_media.csv` as the index.
- Dialogue sorted by who's speaking, e.g.
  `AudioByCharacter/Baird/_VO_Lines/ACID/BAIRD_ACID_LOUD_GETIN_there_01.wav` tells you the
  character, the scene, and the line itself. `audio_vo_lines.csv` indexes it, and `--dialog-map`
  dumps the event chain per character/bucket/role to `dialogue_map.csv`.
- Maps, or any package, as raw `.uasset`/`.umap`.
- Verify mappings before you kick off a long run. It parses known assets from this build and tells
  you whether your `Mappings.usmap` actually matches.
- A pak browser for walking the container tree, looking at thumbnails, previewing a texture at full
  size, and exporting just the files you tick.
- Build comparison: snapshot the install before a game update, then see what the patch added,
  changed or removed by folder, save a CSV, and re-export only the new and changed files.
- In-game text: every localization table (item, weapon, map and achievement names) as one CSV per
  language.
- A preview pane with texture zoom and R/G/B/A channel views, an audio player with waveform and
  seeking, and 3D models you can orbit and view as wireframe or bones, with animation playback. Any
  preview pops out into its own window. This needs the Microsoft Edge WebView2 Runtime (already on
  Windows 11 and current Windows 10); without it you drop to a basic picture preview.
- Live progress and an activity log, each run in its own timestamped folder so nothing mixes.
- Dark theme by default, light theme if you want it.

The preview pane orbiting an exported character mesh, with vert/tri/bone counts and the wireframe,
bones and grid toggles:

![The 3D model viewer](docs/images/model-viewer.png)

Compare builds, diffing two snapshots of the install folder by folder so you can see exactly what an
update touched:

![The compare-builds window](docs/images/compare-builds.png)

## Download

Grab the latest `EDay-Extractor-<version>-win-x64.zip` from **Releases**, unzip it anywhere and run
`geday-gui.exe`. It's self-contained, so you don't need to install .NET. Keep all the files together:
the GUI drives `geday-exporter.exe` next to it, and audio decoding uses the bundled `vgmstream` folder.

It doesn't download anything, ever. Nothing is fetched at runtime.

## Decompression libraries (you supply these)

E-Day's containers are compressed, so you need the matching native codec next to `geday-exporter.exe`.
These are not in the zip: Oodle is proprietary (RAD/Epic) and can't be redistributed, and the download
fallback is disabled in this build on purpose.

- `oodle-data-shared.dll` (Windows) or `liboodle-data-shared.so` (Linux). This one is required.
  Ships inside most Unreal Engine games, so copy it from any UE5 title you own (look next to the
  game's exe or in its `Engine/Binaries`), or from E-Day's own files. The engine's
  `oo2core_9_win64.dll` works too. Prebuilt copies live at
  [WorkingRobot/OodleUE releases](https://github.com/WorkingRobot/OodleUE/releases).
- `zlib-ng2.dll` (Windows) or `libz-ng.so` (Linux). Only needed for zlib-compressed chunks. Grab it
  from the [Zlib-ng.NET releases](https://github.com/NotOfficer/Zlib-ng.NET/releases).

Drop them next to the exe and you're set. If Oodle is missing you'll see decompression errors in
`export.log` and most assets will fail to read.

## Quick start

1. Point it at the game's install folder. It finds the `Paks` folder on its own.
2. Pick a `Mappings.usmap` (or `.jmap`) made for *your* build of the game. Mappings aren't included,
   you generate them with a UE runtime dumper against your own install.
3. Hit Verify (F5). Green means that mappings file parses this build.
4. Pick the asset types you want, optionally a path filter like `characters/hero/`, then Extract
   (Ctrl+E).

Shortcuts: `Ctrl+E` extract · `F5` verify · `Ctrl+B` browse pak · `Ctrl+,` settings.

## Command line

```
geday-exporter --game "<...>/FairlightConcept/Content/Paks" --out ./export --mappings Mappings.usmap --textures --meshes
geday-exporter --game "<...>/Paks" --snapshot before.gedaysnap      # before a game update
geday-exporter --game "<...>/Paks" --snapshot after.gedaysnap       # after it
geday-exporter --diff before.gedaysnap after.gedaysnap --out report  # what changed (+ diff.csv)
geday-exporter --game "<...>/Paks" --out ./new --changed-since before.gedaysnap --textures --meshes
geday-exporter --game "<...>/Paks" --out ./text --text --lang en
geday-exporter --game "<...>/Paks" --dialog-map --out ./map   # who speaks what, and which sound files it uses
geday-exporter --help
```

Without `--mappings`, the exporter looks for `GEDAY_MAPPINGS`, a `Mappings.usmap` by the game, then
the newest `Mappings*.usmap` next to the exporter or in your Desktop, Downloads or Documents folder.

Snapshots read the per-file hashes stored in each container's `.utoc`, so they take seconds and
decompress nothing. The GUI keeps them in `%LOCALAPPDATA%\geday-gui\snapshots`.

| Exit code | Meaning |
|---|---|
| 0 | Finished. Individual assets may still have failed; see `export.log` in the output folder. |
| 1 | Fatal error, or `--validate` found the mappings don't match |
| 2 | Invalid command line or missing input |
| 130 | Stopped (Ctrl+C / SIGTERM) |

The exporter runs on Windows and Linux. The GUI is Windows-only (WinForms).

## Where things live

| What | Where |
|---|---|
| Settings | `%APPDATA%\geday-gui\settings.json` |
| GUI log (for bug reports) | `%LOCALAPPDATA%\geday-gui\logs\gui.log` |
| Thumbnail cache | `%LOCALAPPDATA%\geday-gui\cache` (size limit in Settings) |
| Export log | `export.log` inside each run folder |
| Dialogue organizer | `AudioByCharacter/` inside any audio run (`_VO_Lines/<character>/<scene>/`, plus `audio_vo_lines.csv` / `dialogue_map.csv`) |

## Building from source

Requirements: .NET 10 SDK. The GUI targets `net10.0-windows` but cross-builds from Linux
(`EnableWindowsTargeting`).

```
dotnet build geday.sln -c Release
# release layout, as CI produces it:
dotnet publish geday-exporter -c Release -r win-x64 --self-contained -o publish
dotnet publish geday-gui      -c Release -r win-x64 --self-contained -o publish
```

Run the tests with `dotnet test geday-exporter.Tests`. They cover command-line parsing, the
output-folder path guard and thumbnail cache naming, and need no game files.

Code layout:

| Folder | What lives there |
|---|---|
| `geday-gui/` | Windows GUI: `Forms/` (windows), `Controls/` + `Theme/` (the custom look), `Core/` (settings, logging, running the exporter) |
| `geday-exporter/` | CLI: `Cli/` (options, help), `Mounting/` (paks + mappings), `Modes/` (validate, list, thumbs, manifests, dumps), `Export/` (the export pipeline), `Audio/` (Wwise → wav) |
| `shared/` | Code compiled into both (thumbnail cache naming) |
| `geday-exporter.Tests/` | Unit tests |

`CUE4Parse-src/` is a fork of [FabianFG/CUE4Parse](https://github.com/FabianFG/CUE4Parse) with
E-Day-specific parsing fixes. Set `CUE4PARSE_SKIP_NATIVE=true` to skip its optional C++ natives,
which the exporter doesn't use.

Releases: push a tag like `v1.3.0` and the GitHub Actions workflow builds, smoke-tests, bundles
vgmstream and attaches the zip to the release. The version comes from `Directory.Build.props`, or
from the tag in CI.

## Reporting problems

Include `gui.log` (Settings → About → *Open logs folder*), the `export.log` of the failing run, and
the build number shown after **Verify mappings**.

## License

See `LICENSE`. Third-party components and their licenses are listed in `THIRD_PARTY_NOTICES.md`.
