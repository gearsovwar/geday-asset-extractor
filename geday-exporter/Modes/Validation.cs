namespace GedayExporter.Modes;

/// <summary>
/// --validate: checks the mappings against this install by fully deserializing a few
/// "sentinel" assets, one per high-risk parse path. Emits machine-readable V|key=value
/// lines for the GUI. Exit code 0 = the mappings parse this build cleanly.
/// </summary>
internal static class Validation
{
    public static void Run(DefaultFileProvider provider, ExporterOptions o)
    {
        var gameDir = o.GameDir;
        var explicitMappings = o.MappingsPath;

        void V(string k, object val) => Console.WriteLine($"V|{k}={val}");
        var vsw = System.Diagnostics.Stopwatch.StartNew();

        var paks = Path.GetFullPath(gameDir);
        V("install_paks", paks);

        // Build fingerprint from the game exe's size.
        var bi = BuildInfo.Detect(paks);
        V("install_exe", string.IsNullOrEmpty(bi.ExePath) ? "MISSING" : bi.ExePath);
        V("install_exe_size", bi.ExeSize);
        V("build", bi.Build);

        if (!string.IsNullOrEmpty(explicitMappings))
        {
            var mf = new FileInfo(Path.GetFullPath(explicitMappings));
            V("mappings_path", mf.FullName);
            V("mappings_size", mf.Length);
            V("mappings_sha1", Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(File.ReadAllBytes(mf.FullName))).ToLowerInvariant());
        }
        else V("mappings_path", "AUTODETECT");

        V("mounted_files", provider.Files.Count);
        if (provider.Files.Count == 0)
        {
            V("verdict", "FAIL_MOUNT");
            V("detail", "No container files mounted — is this the game's Paks directory?");
            Environment.ExitCode = ExitCodes.Failed;
            return;
        }

        // Sentinel assets, one per high-risk parse path. Each is fully deserialized;
        // stale mappings crash them (invalid bool / misaligned reads), correct
        // mappings pass. Verified present in the live current build.
        var sentinels = new (string Name, string Substring)[]
        {
            ("tuning",  "weapons/weaponassets/gnasher/tuning/primaryfiremodetuning/bbda_wpn_gnasher_firemode_primary"),
            ("health",  "character/mp_pawn/bbda_mppawn_health"),
            ("mesh",    "weapons/cog/gnasher/gp01/cog_gnasher_gp01"),
            ("skeleton","characters/hero/mags/gp01/hero_magsbody_gp01"),
            ("texture", "interface/art/emblems/t_ui_emblem_character"),
        };
        int ok = 0, fail = 0, missing = 0;
        foreach (var (name, sub) in sentinels)
        {
            var file = provider.Files.Values
                .Where(f => !f.Path.StartsWith("Engine/", StringComparison.OrdinalIgnoreCase))
                .Where(f => f.Path.Contains(sub, StringComparison.OrdinalIgnoreCase) &&
                            f.Path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (file == null)
            {
                missing++;
                V($"sentinel_{name}", "MISSING");
                continue;
            }
            try
            {
                var pkg = provider.LoadPackage(file);
                var exports = pkg.GetExports().ToList();
                // Materialization check: GetExports alone only reads headers. With mappings
                // that lack this game's classes, property deserialization comes out empty
                // (verified: an unrelated game's usmap materializes 0 of 163 exports). With
                // correct mappings properties are read into every export; with misaligned
                // ones deserialization throws here.
                int props = 0;
                foreach (var e in exports) props += e.Properties?.Count ?? 0;
                if (props == 0)
                    throw new Exception("no property values materialized (classes missing from mappings)");
                ok++;
                V($"sentinel_{name}", $"OK:{props}");
            }
            catch (Exception ex)
            {
                fail++;
                var msg = ex.Message;
                if (msg.Length > 160) msg = msg[..157] + "...";
                V($"sentinel_{name}", "FAIL:" + msg.Replace('\n', ' ').Replace('\r', ' '));
            }
        }
        V("sentinel_ok", ok);
        V("sentinel_fail", fail);
        V("sentinel_missing", missing);
        V("verdict", fail == 0 && missing == 0 ? "OK" : "STALE_OR_WRONG_MAPPINGS");
        V("elapsed_s", vsw.Elapsed.TotalSeconds.ToString("F1"));
        Environment.ExitCode = (fail == 0 && missing == 0) ? ExitCodes.Ok : ExitCodes.Failed;
        return;
    }
}
