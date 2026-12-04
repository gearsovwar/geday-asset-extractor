namespace GedayExporter;

internal static class Logging
{
    /// <summary>True once <see cref="Configure"/> ran; before that, errors go to stderr.</summary>
    public static bool Ready { get; private set; }

    public static void Configure(ExporterOptions o)
    {
        // Console gets milestones + warnings only; the per-file "Writing x.png" chatter
        // stays exclusively in export.log so the console/GUI feed stays readable.
        var logConfig = new LoggerConfiguration()
            .MinimumLevel.Is(o.DebugLog ? Serilog.Events.LogEventLevel.Debug : Serilog.Events.LogEventLevel.Information);
        logConfig = logConfig
            .WriteTo.Logger(lc =>
            {
                lc.Filter.ByExcluding(e => e.MessageTemplate.Text.StartsWith("Writing {FileName"));
                lc.WriteTo.Console(outputTemplate: "{Timestamp:HH:mm:ss} [{Level:u3}] {Message:lj}{NewLine}{Exception}");
            });
        if (o.WriteLogFile)
            logConfig = logConfig.WriteTo.File(Path.Combine(o.OutDir, "export.log"), rollingInterval: RollingInterval.Infinite);
        Log.Logger = logConfig.CreateLogger();
        Ready = true;
    }
}
