namespace GedayExporter.Mounting;

/// <summary>Opens the game's IoStore containers (plus any --mod folders) with CUE4Parse.</summary>
internal static class GameMount
{
    /// <summary>Initializes the decompressors (all shipped with the app; nothing is ever
    /// downloaded) and mounts <paramref name="gameDir"/>. Mappings are attached afterwards by
    /// <see cref="Mappings"/>.</summary>
    public static async Task<DefaultFileProvider> MountAsync(string gameDir, IReadOnlyList<string> modDirs)
    {
        await ZlibHelper.InitializeAsync();
        await OodleHelper.InitializeAsync();

        var provider = new DefaultFileProvider(gameDir, SearchOption.AllDirectories, new VersionContainer(EGame.GAME_GearsofWarEDay), StringComparer.OrdinalIgnoreCase);
        provider.ReadScriptData = true;   // enable blueprint bytecode / event graph export
        provider.ReadNaniteData = true;   // decode Nanite pages — without this LoadAllPages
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
}
