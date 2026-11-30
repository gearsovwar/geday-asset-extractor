using CUE4Parse.UE4.Localization;

namespace GedayExporter.Modes;

/// <summary>
/// The "text" category: every localization table (.locres) as CSV, one file per language
/// (localization/&lt;culture&gt;.csv with Namespace, Key, Text, Source columns). This is where
/// item, weapon, map and achievement names live — including ones not shipped yet.
/// </summary>
internal static class TextExport
{
    public static async Task RunAsync(DefaultFileProvider provider, ExporterOptions o, CancellationToken ct)
    {
        var files = provider.Files.Values
            .Where(f => f.Path.EndsWith(".locres", StringComparison.OrdinalIgnoreCase))
            .Where(f => o.Filters.Count == 0 || o.Filters.Any(x => f.Path.ToLowerInvariant().Contains(x)))
            .Where(f => o.Languages.Count == 0 || o.Languages.Contains(CultureOf(f.Path), StringComparer.OrdinalIgnoreCase))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Count == 0)
        {
            Log.Warning("Text: no localization files matched");
            return;
        }

        var outDir = Path.Combine(o.OutDir, "localization");
        Directory.CreateDirectory(outDir);
        var rows = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        int tables = 0, failed = 0;
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var reader = await f.CreateReaderAsync();
                var locres = new FTextLocalizationResource(reader);
                var culture = CultureOf(f.Path);
                if (!rows.TryGetValue(culture, out var list)) rows[culture] = list = new List<string>();
                foreach (var (ns, entries) in locres.Entries)
                    foreach (var (key, entry) in entries)
                        list.Add(string.Join(",", Csv.Escape(ns.Str), Csv.Escape(key.Str),
                            Csv.Escape(entry.LocalizedString ?? ""), Csv.Escape(f.Path)));
                tables++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                Log.Warning("Text: could not read {Path}: {Message}", f.Path, ex.Message);
            }
        }

        foreach (var (culture, list) in rows)
        {
            var csv = Path.Combine(outDir, SafeName(culture) + ".csv");
            // UTF-8 with BOM so Excel shows accents and non-Latin scripts correctly.
            await using var w = new StreamWriter(csv, false, new System.Text.UTF8Encoding(true));
            await w.WriteLineAsync("Namespace,Key,Text,Source");
            foreach (var line in list) await w.WriteLineAsync(line);
            Log.Information("Wrote {File} ({Count:N0} strings)", csv, list.Count);
        }
        Log.Information("Text: {Tables} localization tables, {Languages} languages, {Failed} failed", tables, rows.Count, failed);
    }

    /// <summary>".../Localization/Game/en/Game.locres" → "en". Files not in a culture
    /// folder land in "unknown".</summary>
    public static string CultureOf(string path)
    {
        var parts = path.Split('/');
        return parts.Length >= 2 ? parts[^2] : "unknown";
    }

    private static string SafeName(string s) =>
        string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}
