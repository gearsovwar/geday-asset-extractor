namespace GedayExporter.Assets;

/// <summary>Package loading helpers shared by every mode.</summary>
internal static class AssetLoading
{
    /// <summary>Wwise audio container extensions (stand-alone, outside packages).</summary>
    public static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase) { ".wem", ".bnk" };

    // Runs a provider load with a hard timeout. A load that exceeds it is
    // abandoned (the task keeps running detached) so the scan loop always advances.
    public static async Task<UObject?> LoadWithTimeout(Func<Task<UObject>> load, TimeSpan timeout)
    {
        var t = load();
        if (await Task.WhenAny(t, Task.Delay(timeout)) != t)
            return null;
        try { return await t; } catch (Exception ex)
        {
            // Surface once per run — "load timeout or unreadable" was hiding real
            // exceptions and made whole directories silently vanish.
            if (_loadThrewReported.TryAdd(ex.GetType().FullName ?? ex.GetType().Name, 0))
                Log.Warning("Load threw {Type}: {Msg}", ex.GetType().Name, ex.Message);
            return null;
        }
    }

    // Loads run concurrently (Task.WhenAll in the chunked reader) — must be thread-safe.
    static readonly ConcurrentDictionary<string, byte> _loadThrewReported = new();

    // The provider's LoadPackageObject looks up an export by NAME, and the name it
    // uses is the FILENAME. That is usually true but not required by UE: subobject
    // exports, renamed exports, and multi-export packages throw "does not have an
    // export with the name ... and type UObject" — which used to become a Skipped
    // warning AND silently dropped the asset from the run. Fall back to the
    // package's first export so those assets are classified and exported normally.
    public static async Task<UObject?> LoadPrimaryExport(AbstractFileProvider provider, GameFile file)
    {
        try
        {
            return await provider.LoadPackageObjectAsync<UObject>(file.PathWithoutExtension);
        }
        catch (NullReferenceException)
        {
            var pkg = provider.LoadPackage(file);
            return pkg.GetExports().FirstOrDefault();
        }
    }

    /// <summary>Is this an audio file we export? English only unless <paramref name="allAudio"/>;
    /// Wwise Media payloads always count (they aren't language-partitioned).</summary>
    public static bool IsAudio(GameFile file, bool allAudio)
    {
        if (AudioExtensions.Contains(Path.GetExtension(file.Path)))
            return true;

        if (!file.Path.Contains("/WwiseAudio/", StringComparison.OrdinalIgnoreCase) &&
            !file.Path.Contains("/Sound/", StringComparison.OrdinalIgnoreCase) &&
            !file.Path.Contains("/Audio/", StringComparison.OrdinalIgnoreCase))
            return false;

        // Wwise Media payloads are the actual audio and are NOT language-partitioned;
        // the English-only filter below is only meaningful for event/config assets.
        if (file.Path.Contains("/WwiseAudio/Media/", StringComparison.OrdinalIgnoreCase))
            return true;

        if (allAudio)
            return true;

        // Default to English only
        return file.Path.Contains("/English_US_/", StringComparison.OrdinalIgnoreCase) ||
               file.Path.Contains("/English/", StringComparison.OrdinalIgnoreCase);
    }
}
