using Updatum;

namespace OpenCalendarCompanion;

// Portable auto-update from GitHub Releases (same approach as Windows Edge Light).
static class Updater
{
    static readonly UpdatumManager Manager = new("shanselman", "opencalendarcompanion")
    {
        FetchOnlyLatestRelease = true,
        InstallUpdateSingleFileExecutableName = "OpenCalendarCompanion",
    };

    static bool busy;

    public static async Task CheckAsync(bool interactive)
    {
        if (busy) return;
        busy = true;
        try
        {
            if (!interactive) await Task.Delay(TimeSpan.FromSeconds(5));
            var available = await Manager.CheckForUpdatesAsync();
            if (!available)
            {
                if (interactive) MessageBox.Show("You're on the latest version.", "Open Calendar Companion");
                return;
            }
            var tag = Manager.LatestRelease?.TagName ?? "a new version";
            var notes = Manager.GetChangelog(true) ?? "";
            if (notes.Length > 800) notes = notes[..800] + "…";
            var answer = MessageBox.Show($"Open Calendar Companion {tag} is available.\n\n{notes}\n\nUpdate and restart now?",
                "Update available", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer == DialogResult.Yes) await Manager.DownloadAndInstallUpdateAsync();
        }
        catch (Exception ex)
        {
            if (interactive) MessageBox.Show("Couldn't check for updates:\n" + ex.Message, "Open Calendar Companion");
        }
        finally { busy = false; }
    }
}
