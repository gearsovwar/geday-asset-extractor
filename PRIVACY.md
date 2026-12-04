# Privacy

## Network

- The tool makes no network connections.
- Our code contains no HTTP client, no sockets, no DNS calls.
- Works with no internet connection; tested that way.
- If a native library is missing: export fails with a message naming the DLL to place
  next to the app. Nothing is downloaded.

## Data on disk

- No accounts, no telemetry, no analytics, no update checks, no identifiers, no crash reporting.
- Game folder path and mappings path: stored in `%AppData%\geday\settings.json`.
- Exports: written only to the selected output folder.

## WebView2

- The preview pane renders through WebView2, a Microsoft OS component with its own privacy policy.
- The viewer page is 100% local files bundled in the app; no remote references.
- This tool sends, receives, or influences nothing through WebView2.

## Bundled DLLs

- `geday-exporter.*`, `geday-gui.*` — tool code.
- `coreclr`, `hostfxr`, `hostpolicy`, `clrjit`, `System.*`, `Microsoft.*` (majority of files) — self-contained .NET 10 runtime, no installer required. Includes standard parts the tool does not call.
- `CUE4Parse.dll`, `CUE4Parse-Conversion.dll`, `GenericReader`, `FixedMathSharp`, `OffiUtils`, `LZMA-SDK`/`SevenZip`, `K4os.*`, `SubstreamSharp`, `ZstdSharp.Port`, `Zlib-ng.NET`, `Oodle.NET`, `OodleSharp`, `Infrablack.UE4Config`, `Blake3`, `System.IO.Hashing`, `BouncyCastle.Cryptography` — pak/asset parsing, AES decryption, decompression (LZ4, zlib, zstd, oodle, LZMA), hashing and cache keys.
- `AssetRipper.TextureDecoder` — UE texture formats to pixel data.
- `Fmod5Sharp`, `NAudio.Core`, `OggVorbisEncoder`, `VGAudio` — FMOD audio banks, Vorbis encode.
- `SharpGLTF.Core/.Runtime/.Toolkit` — GLB writing; `SixLabors.ImageSharp` — PNG/JPG encoding; `SkiaSharp` + `libSkiaSharp` — image drawing (landscape heightmaps, GUI thumbnails).
- `Newtonsoft.Json` — snapshots, build diffs, settings; `Serilog*` — `export.log` and console output.
- `Microsoft.Web.WebView2.Core`, `Microsoft.Web.WebView2.WinForms` — preview pane bindings.
- `vgmstream/` — audio decoder for Wwise `.wem` media.
