using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace OpenCalendarCompanion;

// The borderless popup, like the original Calendar companion. It lives on the taskbar:
// "hidden" means minimized, so its taskbar button (pinnable) is always there. Clicking the
// button restores it right above the button; clicking it again or clicking away minimizes it.
sealed class PopupForm : Form
{
    const int HotkeyId = 1;
    const int WM_SYSCOMMAND = 0x0112, SC_MINIMIZE = 0xF020, SC_RESTORE = 0xF120;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly WebView2 view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(0x1F, 0x1F, 0x1F) };
    readonly ICalendarSource source;
    DateTime lastHidden;
    bool restoring;

    public PopupForm(ICalendarSource source)
    {
        this.source = source;
        Text = "Open Calendar Companion";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = true;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(0x1F, 0x1F, 0x1F);
        Icon = AppIcon.Get();
        Controls.Add(view);
        if (Environment.GetEnvironmentVariable("OCC_PIN") != "1") Deactivate += (_, _) => HidePopup();
    }

    // WS_MINIMIZEBOX | WS_SYSMENU let the taskbar button minimize and restore a borderless window.
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.Style |= 0x00020000 | 0x00080000; return cp; }
    }

    public bool IsOpen => Visible && WindowState != FormWindowState.Minimized;

    public async Task InitAsync(CoreWebView2Environment env)
    {
        Opacity = 0;
        Location = new Point(-20000, -20000);
        Size = new Size(420, 720);
        Show();
        await view.EnsureCoreWebView2Async(env);
        var cw = view.CoreWebView2;
        cw.AddWebResourceRequestedFilter("https://app.opencalendarcompanion/*", CoreWebView2WebResourceContext.All);
        cw.WebResourceRequested += (_, e) => e.Response = ServeEmbedded(env, e.Request.Uri);
        cw.Settings.AreDefaultContextMenusEnabled = false;
        cw.Settings.IsStatusBarEnabled = false;
        cw.Settings.AreDevToolsEnabled = Debugger.IsAttached || Environment.GetEnvironmentVariable("OCC_DEVTOOLS") == "1";
        cw.Settings.IsZoomControlEnabled = false;
        cw.WebMessageReceived += OnMessage;
        cw.NewWindowRequested += (_, e) => { e.Handled = true; OpenUrl(e.Uri); };
        cw.Navigate("https://app.opencalendarcompanion/index.html");
        WindowState = FormWindowState.Minimized;
        Opacity = 1;

        var corner = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
        RegisterHotKey(Handle, HotkeyId, 0x0001 | 0x0002 | 0x4000, (uint)Keys.C); // Ctrl+Alt+C, no repeat
    }

    static CoreWebView2WebResourceResponse ServeEmbedded(CoreWebView2Environment env, string url)
    {
        var path = new Uri(url).AbsolutePath.TrimStart('/');
        var stream = typeof(PopupForm).Assembly.GetManifestResourceStream("wwwroot/" + path);
        if (stream == null) return env.CreateWebResourceResponse(null, 404, "Not Found", "");
        var type = Path.GetExtension(path) switch
        {
            ".html" => "text/html", ".css" => "text/css", ".js" => "text/javascript",
            ".svg" => "image/svg+xml", ".png" => "image/png", _ => "application/octet-stream",
        };
        return env.CreateWebResourceResponse(stream, 200, "OK", $"Content-Type: {type}; charset=utf-8");
    }

    public void Toggle()
    {
        if (IsOpen) { HidePopup(); return; }
        // Clicking the tray icon deactivates (minimizes) us first; don't immediately re-show.
        if ((DateTime.UtcNow - lastHidden).TotalMilliseconds < 300) return;
        ShowPopup(Cursor.Position);
    }

    Point? lastAnchor;

    // anchor: where the user clicked (taskbar button, tray icon, or the pinned icon that launched us).
    // If it's on the taskbar, the popup opens right next to it; otherwise it goes in the corner.
    public void ShowPopup(Point? anchor = null)
    {
        var screen = Screen.FromPoint(anchor ?? lastAnchor ?? Cursor.Position);
        var wa = screen.WorkingArea;
        var scale = DeviceDpi / 96.0;
        var margin = (int)(12 * scale);
        var w = (int)(420 * scale);
        var h = Math.Min((int)(720 * scale), wa.Height - margin * 2);
        var x = wa.Left > screen.Bounds.Left ? wa.Left + margin : wa.Right - w - margin;
        var y = wa.Top > screen.Bounds.Top ? wa.Top + margin : wa.Bottom - h - margin;
        if (anchor is { } a && screen.Bounds.Contains(a) && !wa.Contains(a)) lastAnchor = a;
        else if (anchor != null) lastAnchor = null;
        if (lastAnchor is { } p && screen.Bounds.Contains(p))
        {
            var horizontalTaskbar = wa.Width == screen.Bounds.Width;
            if (horizontalTaskbar) x = Math.Clamp(p.X - w / 2, wa.Left + margin, wa.Right - w - margin);
            else y = Math.Clamp(p.Y - h / 2, wa.Top + margin, wa.Bottom - h - margin);
        }

        // Cloak while restoring so the window doesn't flash at its old spot or play the restore animation.
        Cloak(true);
        restoring = true;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Bounds = new Rectangle(x, y, w, h);
        restoring = false;
        Cloak(false);
        Activate();
        view.Focus();
        Post(new { type = "shown" });
    }

    public void HidePopup()
    {
        if (!IsOpen) return;
        WindowState = FormWindowState.Minimized;
        lastHidden = DateTime.UtcNow;
    }

    void Cloak(bool on)
    {
        var v = on ? 1 : 0;
        DwmSetWindowAttribute(Handle, 13, ref v, sizeof(int)); // DWMWA_CLOAK
    }

    FormWindowState lastState;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        // Restored by something other than WM_SYSCOMMAND (e.g. Alt+Tab): put it in the right place.
        if (!restoring && lastState == FormWindowState.Minimized && WindowState == FormWindowState.Normal)
            BeginInvoke(() => ShowPopup());
        lastState = WindowState;
    }

    public void RequestRefresh() => Post(new { type = "refresh" });

    void Post(object message)
    {
        if (view.CoreWebView2 != null) view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, Json));
    }

    async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
        var m = doc.RootElement;
        string Str(string name) => m.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
        switch (Str("type"))
        {
            case "load":
                var id = m.GetProperty("id").GetInt32();
                try
                {
                    var data = await source.GetAsync(DateTime.Parse(Str("start")), DateTime.Parse(Str("end")));
                    Post(new { type = "data", id, data.Events, data.Categories });
                }
                catch (Exception ex)
                {
                    Post(new { type = "error", id, message = ex.Message });
                }
                break;
            case "join": Join(Str("url")); break;
            case "open": OpenUrl(Str("url")); break;
            case "copy":
                try { if (Str("text").Length > 0) Clipboard.SetText(Str("text")); }
                catch (System.Runtime.InteropServices.ExternalException) { } // clipboard held by another app
                break;
            case "mail": OpenUrl("mailto:" + Uri.EscapeDataString(Str("to")) + "?subject=" + Uri.EscapeDataString(Str("subject"))); break;
            case "newEvent": OpenUrl("https://outlook.office.com/calendar/deeplink/compose"); break;
            case "hide": HidePopup(); break;
        }
    }

    static void Join(string url)
    {
        // Prefer the Teams desktop client when it's installed; otherwise the browser handles it.
        if (url.StartsWith("https://teams.microsoft.com/", StringComparison.OrdinalIgnoreCase) && Registry.ClassesRoot.OpenSubKey("msteams") != null)
            url = "msteams:" + url["https:".Length..];
        OpenUrl(url);
    }

    static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http" or "mailto" or "msteams")) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && m.WParam == HotkeyId) { if (IsOpen) HidePopup(); else ShowPopup(); return; } // WM_HOTKEY
        if (m.Msg == WM_SYSCOMMAND)
        {
            var cmd = (int)m.WParam & 0xFFF0;
            if (cmd == SC_MINIMIZE) { HidePopup(); return; }
            if (cmd == SC_RESTORE && WindowState == FormWindowState.Minimized)
            {
                // Clicking our taskbar button while open first deactivates (minimizes) us,
                // then the taskbar asks to restore. Treat that pair as "close".
                if ((DateTime.UtcNow - lastHidden).TotalMilliseconds >= 300) ShowPopup(Cursor.Position);
                return;
            }
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        UnregisterHotKey(Handle, HotkeyId);
        base.OnFormClosed(e);
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
