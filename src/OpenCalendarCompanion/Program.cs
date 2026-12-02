using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace OpenCalendarCompanion;

static class Program
{
    public static readonly string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenCalendarCompanion");

    [STAThread]
    static void Main()
    {
        // When launched from a pinned taskbar icon the cursor is still on that icon; remember it
        // so the popup opens there once the calendar is ready.
        var launchPoint = Cursor.Position;
        using var mutex = new Mutex(true, @"Local\OpenCalendarCompanion", out var first);
        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\OpenCalendarCompanion.Show");
        if (!first) { showSignal.Set(); return; }
        ApplicationConfiguration.Initialize();
        var background = Environment.GetCommandLineArgs().Contains("--background");
        Application.Run(new TrayContext(showSignal, background ? null : launchPoint));
    }
}

sealed class TrayContext : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "OpenCalendarCompanion";

    readonly NotifyIcon tray;
    OwaTokenProvider? tokens;
    PopupForm? popup;

    public TrayContext(EventWaitHandle showSignal, Point? showAt)
    {
        if (IsStartupEnabled()) SetStartup(true); // keep the Run entry pointing at this exe with --background
        var startup = new ToolStripMenuItem("Start with Windows") { Checked = IsStartupEnabled(), CheckOnClick = true };
        startup.CheckedChanged += (_, _) => SetStartup(startup.Checked);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open calendar\tCtrl+Alt+C", null, (_, _) => popup?.ShowPopup());
        menu.Items.Add("Refresh", null, (_, _) => popup?.RequestRefresh());
        menu.Items.Add("Sign in...", null, (_, _) => { tokens?.ShowForSignIn(); popup?.RequestRefresh(); });
        menu.Items.Add(startup);
        menu.Items.Add("Switch account...", null, async (_, _) => { if (tokens != null) await tokens.SwitchAccountAsync(); popup?.RequestRefresh(); });
        menu.Items.Add("Check for updates...", null, async (_, _) => await Updater.CheckAsync(interactive: true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());

        tray = new NotifyIcon { Icon = AppIcon.Get(), Text = "Open Calendar Companion", ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) popup?.Toggle(); };
        var sync = SynchronizationContext.Current!;
        ThreadPool.RegisterWaitForSingleObject(showSignal, (_, _) => sync.Post(_ => popup?.ShowPopup(Cursor.Position), null), null, -1, false);
        _ = StartAsync(showAt);
        _ = Updater.CheckAsync(interactive: false);
    }

    async Task StartAsync(Point? showAt)
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Program.DataFolder,
                new CoreWebView2EnvironmentOptions { AllowSingleSignOnUsingOSPrimaryAccount = true });
            tokens = new OwaTokenProvider(env);
            await tokens.InitAsync();
            popup = new PopupForm(new OutlookRestSource(tokens));
            popup.FormClosed += (_, _) => ExitThread(); // "Close window" from the taskbar quits the app
            await popup.InitAsync(env);
            if (showAt != null) popup.ShowPopup(showAt);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("Open Calendar Companion needs the Microsoft Edge WebView2 Runtime.\n\nhttps://go.microsoft.com/fwlink/p/?LinkId=2124703", "Open Calendar Companion");
            ExitThread();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Open Calendar Companion couldn't start.\n\n" + ex.Message, "Open Calendar Companion");
            ExitThread();
        }
    }

    static bool IsStartupEnabled() => Registry.CurrentUser.OpenSubKey(RunKey)?.GetValue(RunName) != null;

    static void SetStartup(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(RunName, $"\"{Environment.ProcessPath}\" --background");
        else key.DeleteValue(RunName, false);
    }

    protected override void ExitThreadCore()
    {
        tray.Visible = false;
        tray.Dispose();
        popup?.Dispose();
        tokens?.Dispose();
        base.ExitThreadCore();
    }
}
