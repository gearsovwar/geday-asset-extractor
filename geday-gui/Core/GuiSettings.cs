using System.Text.Json;
using System.Text.Json.Serialization;

namespace GedayGui.Core;

internal enum ThemeChoice
{
    Dark,
    Light,
}

/// <summary>User settings, persisted as JSON in %APPDATA%\geday-gui\settings.json.</summary>
internal sealed class GuiSettings
{
    private const int CurrentSchema = 2;

    public int SchemaVersion { get; set; } = CurrentSchema;

    public string InstallDir { get; set; } = "";
    public string MappingsPath { get; set; } = "";
    public string OutputDir { get; set; } = "";

    /// <summary>0 = auto (exporter uses min(4, cores)); &gt;0 pins GEDAY_PARALLEL.</summary>
    public int Parallelism { get; set; }

    public ThemeChoice Theme { get; set; } = ThemeChoice.Dark;
    public bool OpenAfterExport { get; set; }
    public bool CacheEnabled { get; set; } = true;
    public int CacheLimitMb { get; set; } = 512;

    /// <summary>Largest texture edge embedded in exported .glb meshes: 0 = full size,
    /// -1 = don't embed textures at all.</summary>
    public int MeshTextureSize { get; set; } = 2048;

    /// <summary>Largest texture edge for weapon GeometryCollection skin previews: 1024/2048/4096,
    /// or 0 = full size. Separate from MeshTextureSize because the general mesh-texture setting is
    /// not applied on the browse/preview path, so weapon skins need their own sharpness control.</summary>
    public int WeaponTextureSize { get; set; } = 2048;
    public bool NaniteMeshes { get; set; } = true;
    /// <summary>High-detail animation preview: bakes the full LOD0 mesh with 1024px textures
    /// (slower, larger) instead of the fast reduced-LOD / 512px version.</summary>
    public bool AnimPreviewHighQuality { get; set; }
    /// <summary>Also lay audio out under its Wwise event names (AudioByEvent folder).</summary>
    public bool AudioNames { get; set; } = true;

    /// <summary>Asset categories ticked last time (exporter flag names without dashes).</summary>
    public List<string> Categories { get; set; } = new() { "textures", "meshes", "audio", "maps" };

    /// <summary>v1 field, read once for migration and never written again.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? DarkMode { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static GuiSettings Load()
    {
        var path = AppInfo.SettingsPath;
        try
        {
            if (File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<GuiSettings>(File.ReadAllText(path), JsonOptions);
                if (s is not null)
                {
                    s.Migrate();
                    s.Normalize();
                    return s;
                }
            }
        }
        catch (Exception ex)
        {
            // A corrupt file must not stop the app from starting; keep a copy so the user
            // (or a bug report) can still see what was in it.
            AppLog.Error("settings.json could not be read; starting with defaults", ex);
            try { File.Copy(path, path + ".bad", overwrite: true); } catch { /* best effort */ }
        }
        return new GuiSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppInfo.RoamingDir);
            var path = AppInfo.SettingsPath;
            var tmp = path + ".tmp";
            // Write-then-rename so a crash or power loss mid-write never leaves a
            // truncated settings file behind.
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            AppLog.Error("settings.json could not be saved", ex);
        }
    }

    private void Migrate()
    {
        if (SchemaVersion < 2)
        {
            // v1 stored a DarkMode bool that defaulted to false only because dark mode was
            // opt-in back then. The redesign is dark-first, so everyone starts there; the
            // light theme is one click away in Settings.
            Theme = ThemeChoice.Dark;
            DarkMode = null;
            SchemaVersion = CurrentSchema;
        }
    }

    private void Normalize()
    {
        InstallDir ??= "";
        MappingsPath ??= "";
        OutputDir ??= "";
        Categories ??= new List<string>();
        Parallelism = Math.Clamp(Parallelism, 0, 64);
        CacheLimitMb = Math.Clamp(CacheLimitMb, 0, 65536);
        // Only the four offered sizes are valid (0 = full); anything else falls back to 2048.
        if (WeaponTextureSize is not (0 or 1024 or 2048 or 4096)) WeaponTextureSize = 2048;
        if (!Enum.IsDefined(Theme)) Theme = ThemeChoice.Dark;
    }
}
