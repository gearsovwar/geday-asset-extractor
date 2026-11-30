namespace GedayExporter.Mounting;

/// <summary>Which Steam build of the game is installed, worked out from the game exe's size.</summary>
internal sealed record BuildInfo(string ExePath, long ExeSize, string Build)
{
    // exe size -> Steam build id (see Builds.md timeline). Add a line per new beta patch.
    private static readonly Dictionary<long, string> KnownBuilds = new()
    {
        [113956184L] = "26157733",
        [114253696L] = "26267240",
        [114150232L] = "26444891",
        [114070400L] = "26628437",
    };

    public bool Known => KnownBuilds.ContainsKey(ExeSize);

    /// <summary>Locates GoWEDay-Steam.exe by walking up from the Paks folder.
    /// ExePath is "" and ExeSize -1 when it can't be found.</summary>
    public static BuildInfo Detect(string paksDir)
    {
        string exePath = "";
        long exeSize = -1;
        for (var dir = new DirectoryInfo(Path.GetFullPath(paksDir)); dir != null; dir = dir.Parent)
        {
            var a = Path.Combine(dir.FullName, "FairlightConcept", "Binaries", "Win64", "GoWEDay-Steam.exe");
            var b = Path.Combine(dir.FullName, "Binaries", "Win64", "GoWEDay-Steam.exe");
            if (File.Exists(a)) { exePath = a; break; }
            if (File.Exists(b)) { exePath = b; break; }
            if (dir.Parent == null) break;
        }
        if (exePath != "") exeSize = new FileInfo(exePath).Length;
        var build = KnownBuilds.TryGetValue(exeSize, out var bl) ? bl : $"unknown_size({exeSize})";
        return new BuildInfo(exePath, exeSize, build);
    }
}
