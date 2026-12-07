namespace GedayGui.Core;

/// <summary>Checks the files the exporter needs next to it. Oodle is user-supplied (proprietary, so
/// it can't ship); the rest ship in the zip, and a missing one means an incomplete unzip or antivirus
/// removed it.</summary>
internal static class RuntimeCheck
{
    /// <summary>A missing file, what stops working without it, and how to get it.</summary>
    internal readonly record struct Missing(string File, string Impact, string Fix);

    private const string ReExtract = "Re-extract the whole download into one folder.";

    public static List<Missing> Scan()
    {
        var dir = AppContext.BaseDirectory;
        var missing = new List<Missing>();

        // Proprietary, can't be shipped. Most assets are stored uncompressed and browse/extract
        // fine without it; only the subset whose blocks are Oodle-compressed will fail.
        if (!File.Exists(Path.Combine(dir, "oodle-data-shared.dll")) &&
            !File.Exists(Path.Combine(dir, "oo2core_9_win64.dll")))
            missing.Add(new("oodle-data-shared.dll",
                "Oodle-compressed assets won't extract (most content works without it, but some will fail)",
                "Copy it from a UE5 game you own, or download it from " +
                "https://github.com/WorkingRobot/OodleUE/releases, and put it in this folder."));

        if (!File.Exists(Path.Combine(dir, "geday-exporter.exe")))
            missing.Add(new("geday-exporter.exe", "nothing can be extracted", ReExtract));
        if (!File.Exists(Path.Combine(dir, "CUE4Parse-Natives.dll")))
            missing.Add(new("CUE4Parse-Natives.dll", "animations won't export", ReExtract));
        if (!File.Exists(Path.Combine(dir, "vgmstream", "vgmstream-cli.exe")))
            missing.Add(new(@"vgmstream\vgmstream-cli.exe", "audio won't convert to .wav", ReExtract));

        return missing;
    }
}
