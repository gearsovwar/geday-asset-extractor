namespace GedayExporter.Cli;

/// <summary>
/// Everything the command line can ask for. <see cref="Parse"/> is pure (no file system);
/// <see cref="Validate"/> checks the inputs exist and fills in defaults.
/// </summary>
internal sealed class ExporterOptions
{
    public static readonly IReadOnlyList<string> KnownCategories =
        new[] { "maps", "audio", "textures", "images", "meshes", "animations", "raw", "text", "all" };

    private static readonly string[] AllCategories = { "images", "textures", "meshes", "animations", "maps", "audio", "raw", "text" };
    private static readonly string[] DefaultCategories = { "maps", "audio" };

    // ---- inputs / outputs
    public string GameDir { get; private set; } = "";
    public string OutDir { get; private set; } = "";
    public string? MappingsPath { get; private set; }
    public List<string> ModDirs { get; } = new();
    /// <summary>Lower-cased substrings; a path must contain at least one (empty = everything).</summary>
    public List<string> Filters { get; } = new();

    // ---- what to export (lower-case category names, "all" already expanded)
    public List<string> Categories { get; } = new();
    public bool AllAudio { get; private set; }
    /// <summary>Also lay out decoded audio under its Wwise event names (default on).</summary>
    public bool AudioNames { get; private set; } = true;
    /// <summary>Embed base color + normal textures in exported .glb meshes (default on).</summary>
    public bool EmbedMeshTextures { get; private set; } = true;
    /// <summary>Largest edge of a texture embedded in a .glb; 0 = full size.</summary>
    public int MeshTextureSize { get; private set; } = 2048;

    /// <summary>Nanite geometry mode: only|first|last|off. "only" (the default)
    /// exports the high-detail Nanite mesh when one exists and falls back to
    /// the regular LODs when it doesn't.</summary>
    public string NaniteMode { get; private set; } = "only";

    /// <summary>Format for exported animations: "ueformat" (.ueanim, the default) or
    /// "actorx" (.psa). Both import into Blender with the matching add-on.</summary>
    public string AnimFormat { get; private set; } = "ueformat";

    /// <summary>--anim-preview: write animations as an animated-skeleton .glb (for the viewer)
    /// instead of .ueanim. Used by the GUI's "preview larger" on an animation asset.</summary>
    public bool AnimPreview { get; private set; }

    /// <summary>--anim-mesh &lt;path&gt;: with --anim-preview, bake the animation onto this skeletal
    /// mesh (by bone name) so the character itself animates, instead of a bare skeleton.</summary>
    public string? AnimMesh { get; private set; }

    /// <summary>--anim-quality fast|high: preview mesh detail. "fast" (default) uses a reduced LOD
    /// and 512px textures for a small, quick glb; "high" uses LOD0 and 1024px textures.</summary>
    public string AnimQuality { get; private set; } = "fast";
    public bool DryRun { get; private set; }

    // ---- alternative modes
    public bool ShowHelp { get; private set; }
    public bool ValidateMappings { get; private set; }
    public bool ListDirs { get; private set; }
    /// <summary>Non-null when --list-files was given ("" = all files).</summary>
    public string? ListFilesPrefix { get; private set; }
    public bool Thumbs { get; private set; }
    public int ThumbSize { get; private set; } = 192;
    public bool Manifest { get; private set; }
    public bool ContentManifest { get; private set; }
    public bool DumpJson { get; private set; }
    public bool DumpMeta { get; private set; }

    /// <summary>--skeleton-index: scan every package, record each skeletal mesh's and animation's
    /// skeleton + bones into skeleton-index.json so the GUI's animation viewer can offer only
    /// compatible meshes. Discovery is dynamic: new characters in a future build appear on a rescan.</summary>
    public bool SkeletonIndex { get; private set; }

    /// <summary>--gc-material &lt;path&gt;: override the material applied to a GeometryCollection export
    /// with this material (a weapon "skin"/variant). Only affects GeometryCollection assets.</summary>
    public string? GcMaterial { get; private set; }

    /// <summary>--gc-skin &lt;path&gt;: apply a weapon skin (a TCNamedSkin "WS_..." asset) to a
    /// GeometryCollection export. Its SPE_SetWeaponMaterial Base/Mods/Scope materials replace the
    /// weapon's per-section materials. Only affects GeometryCollection assets.</summary>
    public string? GcSkin { get; private set; }

    // ---- build comparison
    /// <summary>--snapshot &lt;file&gt;: record every file's size and hash for later comparison.</summary>
    public string? SnapshotPath { get; private set; }
    /// <summary>--diff &lt;old&gt; &lt;new&gt;: compare two snapshots (no game needed).</summary>
    public string? DiffOld { get; private set; }
    public string? DiffNew { get; private set; }
    /// <summary>--changed-since &lt;snapshot&gt;: export only what was added or changed since then.</summary>
    public string? ChangedSince { get; private set; }

    // ---- text export
    /// <summary>--lang &lt;culture&gt; (repeatable): limit the text export, e.g. "en". Empty = all.</summary>
    public List<string> Languages { get; } = new();

    /// <summary>Modes that only talk over stdout. They must never create folders or log
    /// files: the GUI runs them constantly.</summary>
    public bool ReadOnlyMode => ListDirs || ListFilesPrefix != null || ValidateMappings || SnapshotPath != null;

    /// <summary>--diff works on two snapshot files alone and never touches the game.</summary>
    public bool IsDiff => DiffOld != null;

    /// <summary>export.log is only written for real exports (thumbnail runs write PNGs
    /// into the GUI's cache and must not leave a log there).</summary>
    public bool WriteLogFile => !ReadOnlyMode && !Thumbs;

    /// <summary>--debug: log Debug-level events (e.g. why a material's textures were
    /// silently skipped during a GLB write) into export.log.</summary>
    public bool DebugLog { get; private set; }

    /// <summary>--dialog-map: resolve character/bucket/role → media IDs from the dialogue
    /// palettes and write dialogue_map.csv (no audio export).</summary>
    public bool DialogMap { get; private set; }

    /// <summary>--images alone: the bounded image pipeline that never probes non-images.</summary>
    /// <summary>(The text export is independent of packages, so "--images --text" still counts.)</summary>
    public bool ImagesOnly => Categories.Count(c => c != "text") == 1 && Has("images");

    public bool Has(string category) => Categories.Contains(category);

    /// <summary>Parses the command line. Throws <see cref="UsageException"/> for unknown
    /// options, unknown categories and missing or bad values. Stops at --help.</summary>
    public static ExporterOptions Parse(IReadOnlyList<string> args)
    {
        var o = new ExporterOptions();

        // Bounds-checked option value: a trailing "--game" must be a clear usage error,
        // not an IndexOutOfRangeException.
        string Value(ref int i)
        {
            var opt = args[i];
            if (i + 1 >= args.Count || (args[i + 1].StartsWith("--", StringComparison.Ordinal) && args[i + 1].Length > 2))
                throw new UsageException($"{opt} needs a value");
            return args[++i];
        }

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--game":
                case "-g":
                    o.GameDir = Value(ref i);
                    break;
                case "--mappings":
                case "--mapping":
                case "--usmap":
                case "--jmap":
                    o.MappingsPath = Value(ref i);
                    break;
                case "--validate":
                    o.ValidateMappings = true;
                    break;
                case "--out":
                case "-o":
                    o.OutDir = Value(ref i);
                    break;
                case "--all-audio":
                    o.AllAudio = true;
                    break;
                case "--no-audio-names":
                    o.AudioNames = false;
                    break;
                case "--mesh-textures":
                    var mt = Value(ref i).Trim().ToLowerInvariant();
                    o.EmbedMeshTextures = mt switch
                    {
                        "embed" or "on" => true,
                        "none" or "off" => false,
                        _ => throw new UsageException($"--mesh-textures must be 'embed' or 'none' (got '{mt}')"),
                    };
                    break;
                case "--mesh-texture-size":
                    var mts = Value(ref i);
                    if (!int.TryParse(mts, out var texSize) || (texSize != 0 && (texSize < 64 || texSize > 16384)))
                        throw new UsageException($"--mesh-texture-size must be 0 (full size) or 64-16384 (got '{mts}')");
                    o.MeshTextureSize = texSize;
                    break;
                case "--nanite":
                    var nan = Value(ref i).Trim().ToLowerInvariant();
                    o.NaniteMode = nan switch
                    {
                        "off" or "lods" or "none" => "off",
                        "only" => "only",
                        "first" => "first",
                        "last" => "last",
                        _ => throw new UsageException($"--nanite must be 'only', 'first', 'last' or 'off' (got '{nan}')"),
                    };
                    break;
                case "--anim-format":
                case "--animation-format":
                    var af = Value(ref i).Trim().ToLowerInvariant();
                    o.AnimFormat = af switch
                    {
                        "ueformat" or "ueanim" => "ueformat",
                        "actorx" or "psa" => "actorx",
                        _ => throw new UsageException($"--anim-format must be 'ueformat' or 'actorx' (got '{af}')"),
                    };
                    break;
                case "--anim-preview":
                    o.AnimPreview = true;
                    break;
                case "--anim-mesh":
                    o.AnimMesh = Value(ref i);
                    o.AnimPreview = true; // implies preview
                    break;
                case "--anim-quality":
                    var aq = Value(ref i).Trim().ToLowerInvariant();
                    o.AnimQuality = aq switch
                    {
                        "fast" or "low" => "fast",
                        "high" or "full" => "high",
                        _ => throw new UsageException($"--anim-quality must be 'fast' or 'high' (got '{aq}')"),
                    };
                    break;
                case "--dry-run":
                case "dryrun":
                    o.DryRun = true;
                    break;
                case "--dialog-map":
                    o.DialogMap = true;
                    break;
                case "--debug":
                    o.DebugLog = true;
                    break;
                case "--list-dirs":
                    o.ListDirs = true;
                    break;
                case "--list-files":
                    // Accept `--list-files <prefix>` or bare `--list-files` (= all files).
                    // Bare form avoids passing a literal "" arg, which some command-line
                    // layers (PowerShell 5.1 native invocation) silently drop.
                    o.ListFilesPrefix = i + 1 < args.Count && !args[i + 1].StartsWith('-')
                        ? args[++i].Trim().ToLowerInvariant()
                        : "";
                    break;
                case "--thumbs":
                    o.Thumbs = true;
                    break;
                case "--thumb-size":
                    var sizeArg = Value(ref i);
                    if (!int.TryParse(sizeArg, out var size) || size < 16 || size > 4096)
                        throw new UsageException($"--thumb-size must be a number between 16 and 4096 (got '{sizeArg}')");
                    o.ThumbSize = size;
                    break;
                case "--manifest":
                    o.Manifest = true;
                    break;
                case "--content-manifest":
                    o.ContentManifest = true;
                    break;
                case "--dump-json":
                case "--dumpjson":
                    o.DumpJson = true;
                    break;
                case "--dump-meta":
                    o.DumpMeta = true;
                    break;
                case "--skeleton-index":
                    o.SkeletonIndex = true;
                    break;
                case "--gc-material":
                    o.GcMaterial = Value(ref i);
                    break;
                case "--gc-skin":
                    o.GcSkin = Value(ref i);
                    break;
                case "--filter":
                case "-f":
                    o.Filters.Add(Value(ref i).ToLowerInvariant());
                    break;
                case "--mod":
                case "-m":
                    o.ModDirs.Add(Value(ref i));
                    break;
                case "--snapshot":
                    o.SnapshotPath = Value(ref i);
                    break;
                case "--diff":
                    o.DiffOld = Value(ref i);
                    if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        throw new UsageException("--diff needs two snapshot files: --diff <old> <new>");
                    o.DiffNew = args[++i];
                    break;
                case "--changed-since":
                    o.ChangedSince = Value(ref i);
                    break;
                case "--lang":
                    o.Languages.Add(Value(ref i).Trim());
                    break;
                case "--anims":
                case "--animation":
                    o.Categories.Add("animations");
                    break;
                case "--text":
                case "--maps":
                case "--audio":
                case "--textures":
                case "--images":
                case "--meshes":
                case "--animations":
                case "--raw":
                case "--all":
                    o.Categories.Add(args[i].TrimStart('-').ToLowerInvariant());
                    break;
                case "--help":
                case "-h":
                    o.ShowHelp = true;
                    return o;
                default:
                    // Bare category names ("meshes", "images") must work too, silently
                    // dropping them fell back to the maps+audio default, which is how a
                    // user ended up with mystery raw .uasset copies from a "meshes" run.
                    if (args[i].StartsWith('-'))
                        throw new UsageException($"unknown option: {args[i]}");
                    var cat = args[i].ToLowerInvariant();
                    if (!KnownCategories.Contains(cat))
                        throw new UsageException($"unknown category '{args[i]}' (expected one of: {string.Join(", ", KnownCategories)})");
                    o.Categories.Add(cat);
                    break;
            }
        }

        // "all" is a shorthand, not a real category: expand it up-front, otherwise the
        // queue builder's Has("textures")/Has("meshes") tests never fire and the run
        // silently exports nothing. Combined with other names it still means everything.
        if (o.Categories.RemoveAll(c => c == "all") > 0)
        {
            o.Categories.Clear();
            o.Categories.AddRange(AllCategories);
        }

        if (o.Categories.Count == 0)
            o.Categories.AddRange(DefaultCategories);

        return o;
    }

    /// <summary>Checks the inputs exist and applies the default output folder. Throws
    /// <see cref="UsageException"/> on problems. Not needed after --help.</summary>
    public void Validate(string currentDirectory)
    {
        if (IsDiff)
        {
            foreach (var f in new[] { DiffOld!, DiffNew! })
                if (!File.Exists(f))
                    throw new UsageException($"snapshot not found: {f}");
            return; // a diff needs no game folder
        }
        if (ChangedSince != null && !File.Exists(ChangedSince))
            throw new UsageException($"snapshot not found: {ChangedSince}");

        if (string.IsNullOrWhiteSpace(GameDir))
            throw new UsageException("--game <folder containing the pakchunk*.utoc files> is required");
        if (!Directory.Exists(GameDir))
            throw new UsageException($"game folder not found: {GameDir}");
        foreach (var modDir in ModDirs)
            if (!Directory.Exists(modDir))
                throw new UsageException($"mod folder not found: {modDir}");

        if (Thumbs && string.IsNullOrWhiteSpace(OutDir))
            throw new UsageException("--thumbs needs --out <cache folder>");
        if (string.IsNullOrWhiteSpace(OutDir))
            OutDir = Path.Combine(currentDirectory, "export");
    }
}
