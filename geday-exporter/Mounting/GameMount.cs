namespace GedayExporter.Mounting;

/// <summary>Opens the game's IoStore containers (plus any --mod folders) with CUE4Parse.</summary>
internal static class GameMount
{
    /// <summary>Initializes the decompressors and mounts <paramref name="gameDir"/>. The native
    /// Oodle/zlib-ng codecs are user-supplied (see the README); we look for them next to the exe
    /// first so a CLI run from any working directory finds them, then fall back to the current
    /// directory. Mappings are attached afterwards by <see cref="Mappings"/>.</summary>
    public static async Task<DefaultFileProvider> MountAsync(string gameDir, IReadOnlyList<string> modDirs)
    {
        await ZlibHelper.InitializeAsync(NextToExe(ZlibHelper.DllName));
        await OodleHelper.InitializeAsync(NextToExe(
            OperatingSystem.IsWindows()
                ? [OodleHelper.OodleFileName, OodleHelper.OODLE_NAME_OLD]
                : [OodleHelper.OodleFileName]));

        var provider = new DefaultFileProvider(gameDir, SearchOption.AllDirectories, new VersionContainer(EGame.GAME_GearsofWarEDay), StringComparer.OrdinalIgnoreCase);
        provider.ReadScriptData = true;   // enable blueprint bytecode / event graph export
        provider.ReadNaniteData = true;   // decode Nanite pages, without this LoadAllPages
                                          // is a no-op and meshes fall back to their LODs.
        provider.Initialize();
        await provider.SubmitKeyAsync(new FGuid(), new FAesKey("0x0000000000000000000000000000000000000000000000000000000000000000"));
        foreach (var modDir in modDirs)
        {
            foreach (var file in Directory.GetFiles(modDir, "*.pak").Concat(Directory.GetFiles(modDir, "*.utoc")).Concat(Directory.GetFiles(modDir, "*.ucas")))
            {
                provider.RegisterVfs(file);
                Log.Information("Registered mod file {File}", file);
            }
        }
        provider.PostMount();
        provider.LoadVirtualPaths();
        // Re-mount after late mod registration so the mod entries enter the file dictionary.
        if (modDirs.Count > 0)
        {
            provider.PostMount();
            provider.LoadVirtualPaths();
        }

        return provider;
    }

    /// <summary>Returns the full path of the first <paramref name="names"/> found next to the exe,
    /// or null so the codec helper falls back to its own lookup (native feature, then CWD).</summary>
    private static string? NextToExe(params string[] names)
    {
        foreach (var name in names)
        {
            var path = Path.Combine(AppContext.BaseDirectory, name);
            if (File.Exists(path)) return path;
        }
        return null;
    }
}
