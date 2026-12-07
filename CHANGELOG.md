# Changelog

## 1.4.0

### Weapons
- **Weapon meshes that only ship as destruction geometry now export.** Several weapons exist
  only as a Chaos GeometryCollection with no standard mesh; these now decode to a textured `.glb`
  (Nanite geometry, packed normal/metallic/roughness unpacked, dielectric materials so albedo
  shows). CLI: `--gc-material <path>` / `--gc-skin <path>`.
- **Weapon skin preview.** Previewing a GeometryCollection weapon in the pak browser shows a
  **Skin:** dropdown of the real Versus weapon skins (Golden, Acidic, Eclipse, ...), built live
  from the pak index and re-baked onto the model. Dynamic: new skins in a later build appear on
  the next browse.
- **Weapon skin texture size** is its own setting (Settings → Output → Weapon skin textures:
  1024 / 2048 / 4096 / Full), separate from the general mesh-texture size, which did not reach
  the preview path. 4096 and Full get heavy (a gun can pass 80 MB at 4096).

### Animations
- **Skeleton compatibility index.** "Build skeleton index" (header button) scans the paks once and
  records which skeleton every skeletal mesh and animation uses, so the animation preview's
  **View as:** list offers only characters a clip can actually play on. Re-run after a game update
  to pick up new characters. CLI: `--skeleton-index`.

### Platforms
- **Xbox / Microsoft Store builds are detected.** Pak discovery now matches `pakchunk*.utoc`
  regardless of the `-Windows` / `-WinGDK` suffix and accepts any folder that holds containers,
  so the GDK install layout resolves without pointing straight at `Paks`.

### Oodle
- The app now checks on startup for the files the exporter needs and warns (without blocking) when
  the user-supplied Oodle DLL or a bundled native is missing, naming the impact and the fix.
- README and third-party notices rewritten: Oodle is proprietary and user-supplied, needed for most
  of E-Day's Oodle-compressed content, with clear instructions on where to get it. Added an
  Animations section to the README.

## 1.3.0

### New look
- Redesigned GUI: dark theme with a crimson accent by default, plus a light theme
  (Settings → Appearance). Flat rounded controls, card layout, toggle chips for asset types,
  a slim progress bar and a colored status banner.
- The title bar follows the theme. On Windows 11 the caption color matches the window.
- Header actions replace the old menu bar. All shortcuts still work (Ctrl+E, Ctrl+B, Ctrl+,), plus F5 to verify.
- The pak browser, folder picker, preview and settings windows all share the theme.
- New app icon.

### Fixes
- Verification is now tied to the exact install and mappings it checked. Changing either one asks
  you to verify again.
- The exporter no longer writes a stray `export.log` to a hard-coded fallback path on
  every Verify, Browse or folder listing. Default paths are now always taken from settings.
- A missing or unstartable exporter shows an error instead of leaving the window stuck in
  "running".
- Unexpected errors show a message and are logged instead of closing the app.
- The last lines of `export.log` are no longer lost: the logger is flushed on exit.
- Fixed a thread-safety bug in the exporter's "load threw" reporting during parallel loads.
- Command-line mistakes (missing values, unknown options or categories, bad `--thumb-size`) now
  print a clear error and exit with code 2 instead of crashing or being ignored.
- Stopping a run reports "stopped" (exit code 130) instead of looking like a failure.
- Audio output paths can no longer escape the output folder.
- vgmstream is invoked with properly quoted arguments.
- Asset-type selection is remembered between sessions.
- Asks before closing while an export is running.
- Progress parsing no longer depends on the console code page.

### Meshes
- **Full-detail Nanite meshes.** Meshes with Nanite geometry now export the high-detail mesh
  decoded from its cluster pages instead of the reduced game fallback. Meshes without Nanite export
  their regular LOD0 as before. Settings → Output → Export high-detail (Nanite) meshes, or
  `--nanite only|off|first|last`.
- Fixed Nanite meshes exporting as near-empty `.glb` files: clusters without tangents produced NaN
  tangents, and the glTF writer silently dropped every vertex. If a mesh's Nanite data is missing or
  decodes to nothing, the regular LODs are used instead.
- Empty LODs are no longer written as stub files.
- Embedded mesh textures are capped at 2048 px by default, so a multi-part weapon no longer
  weighs hundreds of MB. Settings → Output → Textures inside exported meshes, or
  `--mesh-texture-size <px>` (0 = full size) and `--mesh-textures none`.
- Removed leftover debug lines (`[ad:…]`, `[ac:…]`) that flooded the console during mesh exports.

### Audio
- Audio is also laid out under its game event names: `AudioByEvent/<folder>/Play_….wav`, plus
  `AudioByEvent/audio_events.csv` listing every event and its media. Uses hard links where possible
  (no extra disk space). Turn off in Settings → Output or with `--no-audio-names`.
- `AudioByMedia/<MediaName>.<ext>` names the decoded media files directly from their Wwise
  media assets, with `audio_media.csv` as the index: E-Day's events ship without cooked media
  references, so the event map alone resolves nothing; this names every exported media file by
  its real in-game audio name. Colliding names get a `_2`, `_3`, … suffix; unnamed media keep
  their numeric ID. Same hard links and the same `--no-audio-names` switch.
- The download bundle now actually ships the `vgmstream/` folder it has always claimed, so
  audio decodes to playable `.wav` instead of stopping at `.wem` on fresh installs.
- Fixed media that vgmstream rejected as `broken .wem (bad extract?)`: IoStore pads some
  containers past the end of the RIFF stream inside, and those extra bytes were written out.
  The payload is now trimmed to the RIFF's declared size before conversion.

### Mappings
- The exporter finds `Mappings_<build>.usmap` on its own: `GEDAY_MAPPINGS`, then the game folder,
  then the newest `Mappings*.usmap` next to the exporter or in Desktop, Downloads or Documents.
  With none found it says so instead of silently skipping assets.

### Preview pane (new)
- The "Latest export" pane and the pak browser's preview now use a built-in viewer:
  - **Images**: zoom, pan, fit / 1:1, and R / G / B / A channel isolation (normal maps, masks)
  - **Audio**: waveform, play/pause, click-to-seek, loop, volume
  - **3D models** (.glb/.gltf): orbit/pan/zoom, auto-framing, wireframe, bones overlay, grid,
    auto-rotate, mesh stats, and animation playback with clip picker, scrubber and speed
- **Open larger** pops any preview into its own window; previews no longer block the app.
- The pak browser's Preview picks the best output of the export: model, then image, then audio.
- Runs fully offline in WebView2 (three.js vendored). Each previewed folder is exposed to the
  page through its own private virtual host. Without the WebView2 Runtime, the app falls back
  to the basic picture preview.

### Compare builds (new)
- **Compare builds** window (Ctrl+D): snapshot the install, compare any two builds, browse
  added/changed/removed files by folder, save a CSV report, and **export only new + changed**
  files with the asset types ticked in the main window.
- CLI: `--snapshot <file>`, `--diff <old> <new>` (no game needed; `--out` adds diff.csv) and
  `--changed-since <snapshot>` for exports.
- Snapshots use the content hashes stored in each `.utoc`, so they're fast and exact. A changed
  texture or mesh payload (.ubulk) re-exports its package.

### In-game text export (new)
- New **Text** asset type (`--text`, optional `--lang en`): every localization table as
  `localization/<language>.csv` (Namespace, Key, Text, Source), UTF-8 for Excel.

### Exporter restructure
- The exporter's single ~1,500-line method is split into focused files (options, mounting,
  mappings, one file per mode, the export pipeline, audio). Behavior is unchanged apart from
  the two fixes below.
- `--Textures` (any capitalisation) now works; it used to be stored as "Textures" and match nothing.
- `--all` combined with another category (e.g. `--all --audio`) now exports everything
  instead of only the other category.
- Thumbnail cache naming lives in one shared file used by both the GUI and the exporter.
- New unit test project (`geday-exporter.Tests`), run in CI.

### Housekeeping
- Logs moved to `%LOCALAPPDATA%\geday-gui\logs` and capped in size. Nothing is written next to
  the exe any more.
- The thumbnail cache moved out of the roaming profile into `%LOCALAPPDATA%`. The old cache and
  stray temp folders are cleaned up automatically.
- Settings are saved atomically, and a corrupt settings file is backed up and reset instead
  of crashing.
- Version is defined once in `Directory.Build.props`.
- The exporter builds CUE4Parse from source instead of prebuilt DLLs in `lib/`.
- Added a solution file, README, third-party notices and a GitHub Actions release workflow.
