namespace GedayExporter;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        // The GUI reads our stdout through a pipe: make the encoding explicit so paths with
        // non-ASCII characters (and the em dashes in progress lines) survive the trip.
        if (Console.IsOutputRedirected)
            Console.OutputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        try
        {
            await RunAsync(args);
            return Environment.ExitCode;
        }
        catch (UsageException ex)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            Console.Error.WriteLine("Run with --help to see all options.");
            return ExitCodes.Usage;
        }
        catch (OperationCanceledException)
        {
            if (Logging.Ready) Log.Warning("Stopped before completion.");
            return ExitCodes.Cancelled;
        }
        catch (Exception ex)
        {
            if (Logging.Ready) Log.Fatal(ex, "Fatal error");
            else Console.Error.WriteLine("fatal: " + ex);
            return ExitCodes.Failed;
        }
        finally
        {
            // Without this the file sink can lose the last lines of export.log.
            Log.CloseAndFlush();
        }
    }

    private static async Task RunAsync(string[] args)
    {
        // Force the managed (AssetRipper) texture decoder on every platform. Left to its
        // default, BC7/ETC decode paths pick the native Detex library on Windows, which we
        // never bundle or initialize, every BC7 texture then fails with
        // "Detex decompression failed: not initialized". The managed path is what Linux
        // already verifies against, so output is identical on both machines.
        TextureDecoder.UseAssetRipperTextureDecoder = true;

        var o = ExporterOptions.Parse(args);
        if (o.ShowHelp)
        {
            Help.Print();
            return;
        }
        o.Validate(Environment.CurrentDirectory);
        if (o.IsDiff)
        {
            // Pure file comparison: no game, no logger, no output folder unless --out was given.
            BuildCompare.Diff(o, writeCsv: !string.IsNullOrWhiteSpace(o.OutDir));
            return;
        }
        if (!o.ReadOnlyMode) Directory.CreateDirectory(o.OutDir);

        Logging.Configure(o);
        Log.Information("Gears E-Day Asset Exporter");
        Log.Information("Game: {GameDir}", o.GameDir);
        Log.Information("Output: {OutDir}", o.OutDir);
        Log.Information("Categories: {Categories}", string.Join(", ", o.Categories));
        if (o.DryRun)
            Log.Information("DRY RUN: counting only, no files will be written");

        var provider = await GameMount.MountAsync(o.GameDir, o.ModDirs);
        if (!Mappings.TryLoad(provider, o.GameDir, o.MappingsPath))
            return;
        MappingPatches.Apply(provider);
        Log.Information("Mounted {Count} files", provider.Files.Count);

        // One mode per run; the order matches the original precedence when several
        // mode flags are combined.
        if (o.ListDirs) Listing.ListDirs(provider);
        else if (o.ListFilesPrefix != null) Listing.ListFiles(provider, o.ListFilesPrefix);
        else if (o.SnapshotPath != null) BuildCompare.WriteSnapshot(provider, o);
        else if (o.Thumbs) await Thumbnails.RunAsync(provider, o);
        else if (o.ValidateMappings) Validation.Run(provider, o);
        else if (o.ContentManifest) await Manifests.WriteContentManifestAsync(provider, o);
        else if (o.DumpMeta) Dumps.DumpMeta(provider, o);
        else if (o.DumpJson) await Dumps.DumpJsonAsync(provider, o);
        else if (o.Manifest) Manifests.WritePathManifest(provider, o);
        else if (o.SkeletonIndex) await SkeletonIndexBuilder.RunAsync(provider, o);
        else if (o.DialogMap) await Audio.DialogCharacters.MapCsvAsync(provider, o.OutDir, CancellationToken.None);
        else await ExportPipeline.RunAsync(provider, o);
    }
}
