using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CUE4Parse;
using CUE4Parse.FileProvider;
using CUE4Parse.UE4.IO;
using CUE4Parse.UE4.Readers;
using CUE4Parse.UE4.Versions;
using CUE4Parse.MappingsProvider.Usmap;
using Newtonsoft.Json;
using Serilog;
class Program {
    static void Main(string[] args) {
        Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateLogger();
        CUE4ParseLog.UseLogger(Log.Logger);
        string baseDir = "/tmp/geday_paks";
        string outDir = "/tmp/geday_mod_dump";
        var vc = new VersionContainer(EGame.GAME_UE5_7);
        var prov = new DefaultFileProvider(baseDir, SearchOption.TopDirectoryOnly, true, vc);
        prov.MappingsContainer = new FileUsmapTypeMappingsProvider(Path.Combine(baseDir, "Mappings.usmap"));
        prov.Initialize();
        FArchive OpenCas(string name) => new FStreamArchive(name, File.OpenRead(Path.Combine(baseDir, name)), vc);
        foreach (var utoc in Directory.GetFiles(baseDir, "*.utoc")) { var fs = new FStreamArchive(Path.GetFileName(utoc), File.OpenRead(utoc), vc); prov.RegisterRandomAccessVfs(fs, (FArchive?)null, OpenCas); }
        prov.Mount();

        var names = new List<string>();
        var prefixes = new List<string>();
        for (int i = 0; i < args.Length; i++) {
            if (args[i] == "--outdir" && i + 1 < args.Length) { outDir = args[++i]; continue; }
            if (args[i] == "--prefix" && i + 1 < args.Length) { prefixes.Add(args[++i]); continue; }
            names.Add(args[i]);
        }
        if (names.Count == 0 && prefixes.Count == 0) names.Add("BP_GameMode_SymmetricPVP.uasset");

        IEnumerable<string> keysToDump = names.Select(n => prov.Files.Keys.FirstOrDefault(k => k.EndsWith(n))).Where(k => k != null)!;
        foreach (var p in prefixes) {
            keysToDump = keysToDump.Concat(prov.Files.Keys.Where(k => k.Contains(p, StringComparison.OrdinalIgnoreCase) && k.EndsWith(".uasset")));
        }
        keysToDump = keysToDump.Distinct();

        Directory.CreateDirectory(outDir);
        foreach (var match in keysToDump) {
            try {
                var pkg = prov.LoadPackage(match);
                var outPath = Path.Combine(outDir, match.Replace(".uasset", ".json"));
                Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                File.WriteAllText(outPath, JsonConvert.SerializeObject(pkg.GetExports(), Formatting.Indented));
                Console.WriteLine($"Wrote {outPath}");
            } catch (Exception ex) {
                Console.WriteLine($"FAIL {match}: {ex.Message}");
            }
        }
    }
}
