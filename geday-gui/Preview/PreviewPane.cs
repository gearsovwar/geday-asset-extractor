using GedayGui.Controls;
using GedayGui.Core;
using GedayGui.Theme;

namespace GedayGui.Preview;

/// <summary>
/// A preview surface. Uses the WebView2 viewer (images with channel views, audio player,
/// spinnable/animated 3D models) when the runtime is available; otherwise falls back to a
/// plain picture box for images and a file tile for everything else.
/// </summary>
internal sealed class PreviewPane : Panel, IThemed
{
    private readonly bool _compact;
    private readonly PictureBox _pic = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Visible = false };
    private readonly FileTile _tile = new() { Dock = DockStyle.Fill };
    private WebPreviewHost? _web;
    private bool _webTried;
    private long _legacyLoadBusy;

    public PreviewPane(bool compact)
    {
        _compact = compact;
        Controls.Add(_pic);
        Controls.Add(_tile);
        _tile.ShowEmpty();
    }

    /// <summary>The item on screen (or being loaded).</summary>
    public PreviewItem Current { get; private set; } = PreviewItem.Empty;

    /// <summary>True once the rich viewer is up; false while starting or when unavailable.</summary>
    public bool IsRich => _web is not null;

    public event Action<string>? ViewerError;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!_webTried)
        {
            _webTried = true;
            if (WebPreviewHost.RuntimeAvailable) _ = StartWebAsync();
            else AppLog.Info("WebView2 runtime not found; using the basic preview");
        }
    }

    private async Task StartWebAsync()
    {
        var web = new WebPreviewHost { Dock = DockStyle.Fill, Visible = false };
        Controls.Add(web);
        web.BringToFront();
        if (await web.InitAsync(ThemeManager.P.LogBack) && !IsDisposed)
        {
            _web = web;
            web.ViewerError += m => ViewerError?.Invoke(m);
            web.SetCompact(_compact);
            web.Visible = true;
            _pic.Visible = _tile.Visible = false;
            DisposeImage(_pic.Image);
            _pic.Image = null;
            web.Show(Current);
        }
        else
        {
            Controls.Remove(web);
            web.Dispose();
        }
    }

    public void Show(PreviewItem item)
    {
        Current = item;
        if (_web is not null)
        {
            _web.Show(item);
            return;
        }
        ShowLegacy(item);
    }

    public Color? ApplyTheme(Color parentBack)
    {
        BackColor = ThemeManager.P.LogBack;
        _pic.BackColor = ThemeManager.P.LogBack;
        _tile.ApplyTheme(parentBack);
        _web?.PostTheme();
        return null;
    }

    // ------------------------------------------------------------------ fallback

    private void ShowLegacy(PreviewItem item)
    {
        if (item.Kind == PreviewKind.Image)
        {
            LoadImageAsync(item);
            return;
        }
        _pic.Visible = false;
        _tile.Visible = true;
        if (item.Kind == PreviewKind.Empty) _tile.ShowEmpty();
        else
        {
            var info = item.Kind is PreviewKind.Model or PreviewKind.Audio
                ? item.Info + " · install the Microsoft Edge WebView2 Runtime to preview"
                : item.Info;
            _tile.ShowFile(item.Extension.Length == 0 ? "FILE" : item.Extension, item.Name, info);
        }
    }

    // Decode off the UI thread; heavy PNGs must never stall the message pump.
    private void LoadImageAsync(PreviewItem item)
    {
        if (Interlocked.CompareExchange(ref _legacyLoadBusy, 1, 0) != 0) return;
        _ = Task.Run(async () =>
        {
            Image? img = null;
            try
            {
                var bytes = await File.ReadAllBytesAsync(item.Path);
                var keep = new MemoryStream(bytes);
                img = Image.FromStream(keep);
                img.Tag = keep; // a Bitmap may decode lazily; the stream must outlive it
                if (IsDisposed || !IsHandleCreated) { DisposeImage(img); return; }
                BeginInvoke(new Action(() =>
                {
                    if (!ReferenceEquals(Current, item) || _web is not null) { DisposeImage(img); return; }
                    var old = _pic.Image;
                    _pic.Image = img;
                    _pic.Visible = true;
                    _tile.Visible = false;
                    DisposeImage(old);
                }));
            }
            catch (Exception ex)
            {
                AppLog.Warn("Preview decode failed for " + item.Path + ": " + ex.Message);
                DisposeImage(img);
            }
            finally
            {
                Interlocked.Exchange(ref _legacyLoadBusy, 0);
            }
        });
    }

    private static void DisposeImage(Image? img)
    {
        if (img is null) return;
        (img.Tag as IDisposable)?.Dispose();
        img.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeImage(_pic.Image);
            _pic.Image = null;
        }
        base.Dispose(disposing);
    }
}
