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
`geday-gui.exe`. It's self-contained (no .NET install). Keep every file together: the GUI drives
`geday-exporter.exe` next to it, audio decoding uses the bundled `vgmstream` folder, and animations
use the bundled `CUE4Parse-Natives.dll`. Nothing is fetched at runtime.

## Oodle (you supply this, needed for most assets)

A lot of E-Day's content is Oodle-compressed. Oodle is proprietary (Epic/RAD) and can't be shipped, so
you add it yourself: put `oodle-data-shared.dll` next to `geday-exporter.exe`. Without it those assets
fail with `Oodle decompression failed` in `export.log` (the uncompressed and LZ4 assets still extract).

Where to get it:

- Copy it from a UE5 game you own (look next to the game's exe; the engine's `oo2core_9_win64.dll`
  works too).
- Or download a prebuilt one from [WorkingRobot/OodleUE](https://github.com/WorkingRobot/OodleUE/releases).

## Quick start

1. Download the latest zip from **Releases** and unzip it anywhere. Keep every file together.
2. Get `oodle-data-shared.dll` (see **Oodle** above) and drop it next to `geday-exporter.exe`.
3. Run `geday-gui.exe`.
4. **Game folder**: click *Browse* next to Game install and pick your E-Day folder (the one that
   contains `Paks`).
5. **Mappings**: point the Mappings field at a `Mappings.usmap` for *your* build. Mappings aren't
   included; generate one with a UE runtime dumper against your own install.
6. Press **Verify mappings** (F5). Green means the mappings fit this build.
7. Tick the asset types you want (Textures, Meshes, Audio, Animations, ...), optionally set a path
   filter like `characters/`, then press **Extract** (Ctrl+E).
8. Files land in a timestamped folder under your output folder; open it from the GUI.

Shortcuts: `Ctrl+E` extract · `F5` verify · `Ctrl+B` browse pak · `Ctrl+,` settings.

### Animations

Skeletal animations export as `.ueanim` (or `.psa` with `--anim-format actorx`), ready for Blender.
Tick "Animations", or pass `--animations`. The ACL decoder they need (`CUE4Parse-Natives.dll`) ships
in the zip, so they work out of the box.

To preview one, open the pak browser (Ctrl+B) and double-click a clip: it plays in the viewer with a
scrubber. The preview's **"View as:"** dropdown plays it on a bare skeleton or baked onto a character
body (COG, Hero, Civilian, biped Locust), matched by bone name. Preview is viewer-only; to keep the
file, tick the animation and Export it.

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
E-Day-specific parsing fixes. Set `CUE4PARSE_SKIP_NATIVE=true` to skip its optional C++ natives.

## Reporting problems

Include `gui.log` (Settings → About → *Open logs folder*), the `export.log` of the failing run, and
the build number shown after **Verify mappings**.

## License

See `LICENSE`. Third-party components and their licenses are listed in `THIRD_PARTY_NOTICES.md`.

*Parts of this project were written with AI assistance.*
