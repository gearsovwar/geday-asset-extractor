# E-Day Asset Extractor

An unofficial tool for exporting textures, meshes, audio and maps from your own install of the
**Gears of War: E-Day** multiplayer beta. It has a Windows GUI and a cross-platform command-line exporter.

> **Not affiliated with Microsoft, Xbox Game Studios or The Coalition.** This project ships no game
> files and no mappings. Use it only on a copy of the game you own, and respect the game's terms of
> use. Don't redistribute extracted assets.

**100% offline** — no network calls, no telemetry, see [PRIVACY.md](PRIVACY.md).

## Features

- **Textures and materials** to PNG, **meshes** to textured glTF 2.0 (`.glb`, full-detail Nanite geometry where the mesh has it), **Wwise audio** to
  `.wav` (via vgmstream) with extra copies named after each game event (`Play_Gnasher_Fire_PLYR.wav`)
  and each media file's real audio name (`AudioByMedia/…`, with `audio_media.csv` as the index),
  spoken **dialogue organized by character** (`AudioByCharacter/Baird/_VO_Lines/ACID/BAIRD_ACID_LOUD_GETIN_there_01.wav`
  — character, scene and what's being said, indexed in `audio_vo_lines.csv`; the event chain per
  character/bucket/role is in `dialogue_map.csv` via `--dialog-map`),
  and **maps** or any package as raw `.uasset`/`.umap`
- **Verify mappings** before a long run: parses known assets from this build and tells you
  whether your `Mappings.usmap` matches
- **Pak browser**: walk the container tree, see thumbnails, preview a texture full size, and export
  only the files you tick
- **Compare builds**: snapshot the install before a game update, then see exactly what the patch
  added, changed or removed (by folder), save a CSV report, and export only the new and changed files
- **In-game text**: every localization table (item, weapon, map and achievement names) as one CSV
  per language
- **Preview pane**: textures with zoom and R/G/B/A channel views, an audio player with waveform
  and seeking, and 3D models you can orbit, view as wireframe or bones, with animation playback.
  Pop out any preview into a large window. Uses the Microsoft Edge WebView2 Runtime (built into
  Windows 11 and current Windows 10); without it you get a basic picture preview.
- Live progress and an activity log
- Every run writes into its own timestamped folder, so runs never mix
- Dark (default) and light themes

## Download

Grab the latest `EDay-Extractor-<version>-win-x64.zip` from **Releases**, unzip it anywhere and run
`geday-gui.exe`. It's self-contained, so you don't need to install .NET. Keep all the files together:
the GUI drives `geday-exporter.exe` next to it, and audio decoding uses the bundled `vgmstream` folder.

Nothing is ever downloaded. The zip contains everything needed to read the game containers;
the decompression libraries (Oodle, zlib-ng) ship with the app and the tool is offline,
start to finish.

## Quick start

1. **Game install**: pick the game's install folder. The tool finds the `Paks` folder by itself.
2. **Mappings**: pick a `Mappings.usmap` (or `.jmap`) generated for *your* build of the game.
   Mappings are not included; generate them with a UE runtime dumper against your own install.
3. **Verify mappings** (F5). Green means this mappings file parses this build.
4. Choose asset types, and optionally a **path filter** (for example `characters/hero/`), then press **Extract** (Ctrl+E).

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
