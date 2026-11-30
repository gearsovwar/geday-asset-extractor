using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GedayGui.Core;
using GedayGui.Theme;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GedayGui.Preview;

/// <summary>
/// Hosts the offline viewer page (viewer/index.html: images, audio, three.js models) in
/// WebView2. The page is served from a virtual host; each folder with files to preview gets
/// its own virtual host, so the page can only ever read folders we explicitly map.
/// </summary>
internal sealed class WebPreviewHost : Panel
{
    private const string ViewerHost = "viewer.geday";
    private static Task<CoreWebView2Environment>? _environment;

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly Dictionary<string, string> _hostByFolder = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _pending = new();
    private bool _pageReady;

    public WebPreviewHost()
    {
        Controls.Add(_web);
    }

    /// <summary>Raised when the page couldn't show something (decode/WebGL errors).</summary>
    public event Action<string>? ViewerError;

    public static string ViewerFolder => Path.Combine(AppContext.BaseDirectory, "viewer");

    /// <summary>True when the Evergreen WebView2 runtime is installed (it ships with
    /// Windows 11 and current Windows 10) and our viewer files are present.</summary>
    public static bool RuntimeAvailable
    {
        get
        {
            try
            {
                return File.Exists(Path.Combine(ViewerFolder, "index.html")) &&
                       !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString());
            }
            catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }
    }

    /// <summary>Starts WebView2 and loads the viewer. False when it can't (the caller then
    /// falls back to the simple picture preview).</summary>
    public async Task<bool> InitAsync(Color background)
    {
        try
        {
            // One browser environment per process; its profile lives in LocalAppData, never
            // next to the exe (which may be read-only).
            _environment ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(AppInfo.LocalDir, "WebView2"));
            _web.DefaultBackgroundColor = background; // no white flash before the page paints
            await _web.EnsureCoreWebView2Async(await _environment);

            var core = _web.CoreWebView2;
            var s = core.Settings;
            s.AreDefaultContextMenusEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = false; // no F5 / Ctrl+P / Ctrl+F inside the pane
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = false;
            s.IsWebMessageEnabled = true;
#if DEBUG
            s.AreDevToolsEnabled = true;
#else
            s.AreDevToolsEnabled = false;
#endif
            core.SetVirtualHostNameToFolderMapping(ViewerHost, ViewerFolder, CoreWebView2HostResourceAccessKind.Deny);
            core.NavigationStarting += (_, e) =>
            {
                // The pane only ever shows our page.
                if (!e.Uri.StartsWith($"https://{ViewerHost}/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += OnWebMessage;
            core.ProcessFailed += (_, e) =>
            {
                AppLog.Warn($"WebView2 process failed: {e.ProcessFailedKind}");
                _pageReady = false;
                if (!IsDisposed) BeginInvoke(new Action(() => _web.Reload()));
            };
            _web.Source = new Uri($"https://{ViewerHost}/index.html");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("WebView2 preview unavailable: " + ex.Message);
            return false;
        }
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type == "ready")
            {
                _pageReady = true;
                PostTheme();
                while (_pending.Count > 0) _web.CoreWebView2.PostWebMessageAsJson(_pending.Dequeue());
            }
            else if (type == "error")
            {
                var msg = doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                AppLog.Warn("Preview: " + msg);
                ViewerError?.Invoke(msg);
            }
        }
        catch (JsonException)
        {
            // The page only sends JSON objects; ignore anything else.
        }
    }

    public void Show(PreviewItem item)
    {
        object msg = item.Kind switch
        {
            PreviewKind.Empty => new { type = "show", kind = "empty" },
            PreviewKind.File => new { type = "show", kind = "file", ext = item.Extension, name = item.Name, info = item.Info },
            _ => new
            {
                type = "show",
                kind = item.Kind.ToString().ToLowerInvariant(),
                url = UrlFor(item.Path),
                name = item.Name,
                info = item.Info,
            },
        };
        Post(msg);
    }

    public void SetCompact(bool compact) => Post(new { type = "compact", value = compact });

    public void PostTheme()
    {
        var p = ThemeManager.P;
        static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
        _web.DefaultBackgroundColor = p.LogBack;
        Post(new
        {
            type = "theme",
            light = !p.IsDark,
            colors = new
            {
                window = Hex(p.Window), surface = Hex(p.Surface), input = Hex(p.Input), hover = Hex(p.Hover),
                back = Hex(p.LogBack), border = Hex(p.Border), borderStrong = Hex(p.BorderStrong),
                text = Hex(p.Text), muted = Hex(p.TextMuted), dim = Hex(p.TextDim),
                accent = Hex(p.Accent), onAccent = Hex(p.OnAccent),
                success = Hex(p.Success), warning = Hex(p.Warning), error = Hex(p.Error),
            },
        });
    }

    private void Post(object message)
    {
        var json = JsonSerializer.Serialize(message);
        if (_pageReady && _web.CoreWebView2 is not null) _web.CoreWebView2.PostWebMessageAsJson(json);
        else
        {
            // Before the page says "ready" only the latest show matters (plus settings).
            if (_pending.Count > 8) _pending.Dequeue();
            _pending.Enqueue(json);
        }
    }

    /// <summary>https URL for a local file, mapping its folder to a private virtual host. The
    /// file's timestamp is appended so a re-exported file is never served from cache.</summary>
    private string UrlFor(string path)
    {
        var full = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(full)!;
        if (!_hostByFolder.TryGetValue(folder, out var host))
        {
            var hash = SHA1.HashData(Encoding.UTF8.GetBytes(folder.ToLowerInvariant()));
            host = "f" + Convert.ToHexString(hash, 0, 5).ToLowerInvariant() + ".geday";
            _web.CoreWebView2.SetVirtualHostNameToFolderMapping(host, folder, CoreWebView2HostResourceAccessKind.Allow);
            _hostByFolder[folder] = host;
        }
        long stamp = 0;
        try { stamp = File.GetLastWriteTimeUtc(full).Ticks; } catch (IOException) { }
        return $"https://{host}/{Uri.EscapeDataString(Path.GetFileName(full))}?v={stamp}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _web.Dispose();
        base.Dispose(disposing);
    }
}
