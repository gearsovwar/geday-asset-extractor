# Third-party notices

E-Day Asset Extractor bundles or relies on the following third-party software. Each component
keeps its own license. Full license texts are in each project's repository.

## Bundled in the release

| Component | License | Notes |
|---|---|---|
| [CUE4Parse](https://github.com/FabianFG/CUE4Parse) | Apache-2.0 | Modified: `CUE4Parse-src/` adds Gears of War: E-Day-specific parsing fixes (e.g. `UScriptMap` key handling). |
| CUE4Parse-Conversion | Apache-2.0 | Part of CUE4Parse |
| `CUE4Parse-Natives.dll` (ACL animation decoder) | Apache-2.0 (wrapper) | Built from CUE4Parse's native sources **ACL-only, with Oodle support off**, so it carries no proprietary code and is redistributable. Decodes ACL-compressed animations for `--animations`. |
| [ACL (Animation Compression Library)](https://github.com/nfrechette/acl) + [RTM](https://github.com/nfrechette/rtm) | MIT | Compiled into `CUE4Parse-Natives.dll` |
| `Oodle.NET`, `OodleSharp`, `Zlib-ng.NET` (managed wrappers) | per NuGet package | P/Invoke shims only. They call a native oodle/zlib-ng dll and contain no decompression code of their own. The native oodle dll is **not** shipped (proprietary); you supply it, see below. |
| [vgmstream](https://github.com/vgmstream/vgmstream) | ISC | `vgmstream/` folder. Its bundled DLLs (e.g. FFmpeg, libvorbis, mpg123) carry their own licenses, listed in vgmstream's documentation. |
| [Serilog](https://github.com/serilog/serilog), Serilog.Sinks.Console, Serilog.Sinks.File | Apache-2.0 | |
| [Newtonsoft.Json](https://github.com/JamesNK/Newtonsoft.Json) | MIT | |
| [SixLabors.ImageSharp](https://github.com/SixLabors/ImageSharp) | Six Labors Split License | Free for open-source use and for organisations below the revenue threshold in the license. Check the terms before any commercial distribution. |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | MIT | |
| [SharpGLTF](https://github.com/vpenades/SharpGLTF) | MIT | |
| [AssetRipper.TextureDecoder](https://github.com/AssetRipper/TextureDecoder) | MIT | |
| Other CUE4Parse dependencies (Blake3, BouncyCastle, K4os LZ4, ZstdSharp, VGAudio, …) | various OSI licenses | See `CUE4Parse-src/Directory.Packages.props` for the full list. |
| .NET runtime (self-contained) | MIT | |
| [three.js](https://github.com/mrdoob/three.js) r187 | MIT | `viewer/vendor/three/`, the 3D model viewer in the preview pane |
| [Microsoft Edge WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) | Microsoft (redistributable) | Hosts the preview page. The WebView2 Runtime itself is part of Windows and not bundled. |

## Not shipped (you supply these)

The native Oodle decompressor is proprietary (Epic Games / RAD) and **cannot be redistributed**, so it
is not in the release and is not fetched at runtime. Much of E-Day is Oodle-compressed, so you need it
to extract those assets. See the "Oodle" section of the README.

| Component | Source | Notes |
|---|---|---|
| Oodle data decompressor (`oodle-data-shared.dll` / `oo2core_9_win64.dll`) | copy from a UE game you own, or [WorkingRobot/OodleUE](https://github.com/WorkingRobot/OodleUE) releases | Proprietary (Epic Games / RAD). **Not redistributed.** Needed to read the Oodle-compressed paks (much of the game). |
| zlib-ng (`zlib-ng2.dll` / `libz-ng.so`) | [NotOfficer/Zlib-ng.NET](https://github.com/NotOfficer/Zlib-ng.NET) releases | zlib license. Only if a pak uses zlib chunks. |

## Trademarks

Gears of War, Gears of War: E-Day, Xbox and Microsoft are trademarks of the Microsoft group of
companies. This project is not affiliated with or endorsed by them.
