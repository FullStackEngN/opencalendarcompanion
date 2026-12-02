using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace OpenCalendarCompanion;

// Gets an Outlook REST token by letting Outlook on the web sign in (via Windows SSO) inside a
// WebView2 we host, then reading the Authorization header OWA itself sends. The token is only
// ever held in memory and is never written to disk or logged.
sealed class OwaTokenProvider : ITokenProvider, IDisposable
{
    const string OwaUrl = "https://outlook.office.com/calendar/view/day";
    static readonly TimeSpan SignInPromptDelay = TimeSpan.FromSeconds(20);

    readonly CoreWebView2Environment env;
    readonly Form form;
    readonly WebView2 view;
    string? token;
    DateTimeOffset expires;
    TaskCompletionSource<string>? pending;
    System.Windows.Forms.Timer? promptTimer;

    public OwaTokenProvider(CoreWebView2Environment env)
    {
        this.env = env;
        form = new HiddenForm
        {
            Text = "Sign in to Microsoft 365 - Open Calendar Companion",
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-20000, -20000),
            Size = new Size(900, 760),
            Icon = AppIcon.Get(),
        };
        view = new WebView2 { Dock = DockStyle.Fill };
        form.Controls.Add(view);
        form.FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            HideForm();
            // The user gave up on signing in: fail the wait so the UI can offer "Try again".
            var p = pending; pending = null;
            promptTimer?.Stop();
            p?.TrySetException(new InvalidOperationException("Sign-in was cancelled."));
        };
    }

    public async Task InitAsync()
    {
        form.Show();
        await view.EnsureCoreWebView2Async(env);
        var cw = view.CoreWebView2;
        cw.AddWebResourceRequestedFilter("*/owa/service.svc*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        cw.AddWebResourceRequestedFilter("*/api/v2.0/*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        cw.WebResourceRequested += OnRequest;
        cw.NewWindowRequested += (_, e) => e.Handled = true;
    }

    public string Host { get; private set; } = "https://outlook.office.com";

    public void Invalidate() => token = null;

    public Task<string> GetTokenAsync()
    {
        if (token != null && DateTimeOffset.UtcNow < expires - TimeSpan.FromMinutes(5))
            return Task.FromResult(token);
        if (pending != null) return pending.Task;
        pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        view.CoreWebView2.Navigate(OwaUrl);
        promptTimer?.Dispose();
        promptTimer = new System.Windows.Forms.Timer { Interval = (int)SignInPromptDelay.TotalMilliseconds };
        promptTimer.Tick += (_, _) => { promptTimer!.Stop(); if (pending != null) ShowForSignIn(); };
        promptTimer.Start();
        return pending.Task;
    }

    public void ShowForSignIn()
    {
        var wa = Screen.PrimaryScreen!.WorkingArea;
        form.Location = new Point(wa.Left + (wa.Width - form.Width) / 2, wa.Top + (wa.Height - form.Height) / 2);
        form.FormBorderStyle = FormBorderStyle.Sizable;
        form.Show();
        form.Activate();
        if (pending == null) GetTokenAsync();
    }

    void HideForm()
    {
        form.Location = new Point(-20000, -20000);
    }

    async Task SignOutAsync()
    {
        view.CoreWebView2.CookieManager.DeleteAllCookies();
        await view.CoreWebView2.Profile.ClearBrowsingDataAsync();
        token = null;
    }

    public async Task SwitchAccountAsync()
    {
        await SignOutAsync();
        ShowForSignIn();
    }

    void OnRequest(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (pending == null) return;
        var headers = e.Request.Headers;
        if (!headers.Contains("Authorization")) return;
        var auth = headers.GetHeader("Authorization");
        if (string.IsNullOrWhiteSpace(auth)) return;
        if (!auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) auth = "Bearer " + auth;

        token = auth;
        expires = ReadExpiry(auth) ?? DateTimeOffset.UtcNow.AddMinutes(45);
        Host = new Uri(e.Request.Uri).GetLeftPart(UriPartial.Authority);
        var p = pending; pending = null;
        promptTimer?.Stop();
        HideForm();
        // Free OWA's memory; we'll load it again when the token is near expiry.
        form.BeginInvoke(() => view.CoreWebView2.Navigate("about:blank"));
        p.TrySetResult(auth);
    }

    static DateTimeOffset? ReadExpiry(string bearer)
    {
        try
        {
            var parts = bearer["Bearer ".Length..].Split('.');
            if (parts.Length < 2) return null;
            var b64 = parts[1].Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b64)));
            return doc.RootElement.TryGetProperty("exp", out var exp) ? DateTimeOffset.FromUnixTimeSeconds(exp.GetInt64()) : null;
        }
        catch { return null; }
    }

    public void Dispose() { promptTimer?.Dispose(); form.Dispose(); }

    sealed class HiddenForm : Form
    {
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } // WS_EX_TOOLWINDOW: keep out of Alt+Tab
        }
    }
}
