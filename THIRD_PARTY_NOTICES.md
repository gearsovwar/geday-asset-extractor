# Third-party notices

E-Day Asset Extractor includes or downloads the following third-party software. Each component
keeps its own license. Full license texts are in each project's repository.

## Bundled in the release

| Component | License | Notes |
|---|---|---|
| [CUE4Parse](https://github.com/FabianFG/CUE4Parse) | Apache-2.0 | Modified: `CUE4Parse-src/` adds Gears of War: E-Day-specific parsing fixes (e.g. `UScriptMap` key handling). |
| CUE4Parse-Conversion | Apache-2.0 | Part of CUE4Parse |
| [vgmstream](https://github.com/vgmstream/vgmstream) | ISC | `vgmstream/` folder. Its bundled DLLs (e.g. FFmpeg, libvorbis, mpg123) carry their own licenses, listed in vgmstream's documentation. |
| [Serilog](https://github.com/serilog/serilog), Serilog.Sinks.Console, Serilog.Sinks.File | Apache-2.0 | |
| [Newtonsoft.Json](https://github.com/JamesNK/Newtonsoft.Json) | MIT | |
| [SixLabors.ImageSharp](https://github.com/SixLabors/ImageSharp) | Six Labors Split License | Free for open-source use and for organisations below the revenue threshold in the license. Check the terms before any commercial distribution. |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | MIT | |
| [SharpGLTF](https://github.com/vpenades/SharpGLTF) | MIT | |
| [AssetRipper.TextureDecoder](https://github.com/AssetRipper/TextureDecoder) | MIT | |
| Other CUE4Parse dependencies (Blake3, BouncyCastle, K4os LZ4, ZstdSharp, VGAudio, …) | various OSI licenses | See `CUE4Parse-src/Directory.Packages.props` for the full list. |
| .NET runtime (self-contained) | MIT | |
| [three.js](https://github.com/mrdoob/three.js) r187 | MIT | `viewer/vendor/three/` — the 3D model viewer in the preview pane |
| [Microsoft Edge WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) | Microsoft (redistributable) | Hosts the preview page. The WebView2 Runtime itself is part of Windows and not bundled. |

## Downloaded at runtime (not redistributed)

| Component | Source | Notes |
|---|---|---|
| Oodle data decompressor | [WorkingRobot/OodleUE](https://github.com/WorkingRobot/OodleUE) releases | Proprietary (Epic Games / RAD). Fetched by CUE4Parse on first use. **Do not commit or bundle it.** |
| zlib-ng | [NotOfficer/Zlib-ng.NET](https://github.com/NotOfficer/Zlib-ng.NET) releases | zlib license |

## Trademarks

Gears of War, Gears of War: E-Day, Xbox and Microsoft are trademarks of the Microsoft group of
companies. This project is not affiliated with or endorsed by them.
