using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace OpenCalendarCompanion;

// The borderless popup that appears above the tray, like the original Calendar companion.
sealed class PopupForm : Form
{
    const int HotkeyId = 1;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly WebView2 view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(0x1F, 0x1F, 0x1F) };
    readonly ICalendarSource source;
    DateTime lastHidden;

    public PopupForm(ICalendarSource source)
    {
        this.source = source;
        Text = "Open Calendar Companion";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(0x1F, 0x1F, 0x1F);
        Icon = AppIcon.Get();
        Controls.Add(view);
        if (Environment.GetEnvironmentVariable("OCC_PIN") != "1") Deactivate += (_, _) => HidePopup();
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } // WS_EX_TOOLWINDOW
    }

    public async Task InitAsync(CoreWebView2Environment env)
    {
        Opacity = 0;
        Location = new Point(-20000, -20000);
        Size = new Size(420, 720);
        Show();
        await view.EnsureCoreWebView2Async(env);
        var cw = view.CoreWebView2;
        cw.SetVirtualHostNameToFolderMapping("app.opencalendarcompanion", Path.Combine(AppContext.BaseDirectory, "wwwroot"), CoreWebView2HostResourceAccessKind.DenyCors);
        cw.Settings.AreDefaultContextMenusEnabled = false;
        cw.Settings.IsStatusBarEnabled = false;
        cw.Settings.AreDevToolsEnabled = Debugger.IsAttached || Environment.GetEnvironmentVariable("OCC_DEVTOOLS") == "1";
        cw.Settings.IsZoomControlEnabled = false;
        cw.WebMessageReceived += OnMessage;
        cw.NewWindowRequested += (_, e) => { e.Handled = true; OpenUrl(e.Uri); };
        cw.Navigate("https://app.opencalendarcompanion/index.html");
        Hide();
        Opacity = 1;

        var corner = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
        RegisterHotKey(Handle, HotkeyId, 0x0001 | 0x0002 | 0x4000, (uint)Keys.C); // Ctrl+Alt+C, no repeat
    }

    public void Toggle()
    {
        if (Visible) { HidePopup(); return; }
        // Clicking the tray icon deactivates (hides) us first; don't immediately re-show.
        if ((DateTime.UtcNow - lastHidden).TotalMilliseconds < 300) return;
        ShowPopup();
    }

    public void ShowPopup()
    {
        var screen = Screen.FromPoint(Cursor.Position);
        var wa = screen.WorkingArea;
        var scale = DeviceDpi / 96.0;
        var margin = (int)(12 * scale);
        var w = (int)(420 * scale);
        var h = Math.Min((int)(720 * scale), wa.Height - margin * 2);
        var x = wa.Left > screen.Bounds.Left ? wa.Left + margin : wa.Right - w - margin;
        var y = wa.Top > screen.Bounds.Top ? wa.Top + margin : wa.Bottom - h - margin;
        Bounds = new Rectangle(x, y, w, h);
        Show();
        Activate();
        view.Focus();
        Post(new { type = "shown" });
    }

    public void HidePopup()
    {
        if (!Visible) return;
        Hide();
        lastHidden = DateTime.UtcNow;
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
        if (m.Msg == 0x0312 && m.WParam == HotkeyId) { if (Visible) HidePopup(); else ShowPopup(); return; } // WM_HOTKEY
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
