# Open Calendar Companion

A tiny Windows tray app that shows your Microsoft 365 calendar and lets you join meetings with one click, without opening Outlook.

It is an unofficial, open-source, read-only stand-in for the retired Microsoft "Calendar companion" app, built to look and feel like it.

![Open Calendar Companion showing a day of demo meetings](docs/screenshot.png)

## Features

- Lives in the notification area. Click the icon, or press **Ctrl+Alt+C**, to open the popup above the taskbar.
- **Day view**: a color-coded timeline that uses your Outlook category colors. It shows a now line, overlapping meetings side by side, and tentative meetings hatched.
- **Agenda view**: an upcoming list grouped by day.
- **Week strip** with dots on busy days, a month picker, and Today, plus keyboard navigation (arrow keys, `t` for today, `Esc`).
- **Join** buttons for Teams, Zoom, Webex, Google Meet, and other online-meeting links.
- **Search** across subject, location, organizer, and body preview.
- **Right-click an event** to join it, copy the meeting link, open it in Outlook on the web, or email the organizer.
- Follows the Windows light or dark theme. Options to start with Windows and to switch accounts.

Read-only by design. Creating or editing events opens Outlook on the web.

## How it works

There's no app registration and no admin consent. It uses the same sign-in you already have in your browser:

1. A hidden WebView2 window loads Outlook on the web (`outlook.office.com`). Windows single sign-on (your work account on this PC) usually signs you in silently. If it can't, the sign-in window appears once.
2. The app reads the access token that Outlook on the web sends with its own requests. The token is kept **in memory only**: it is never logged or written to disk, and it is refreshed as needed.
3. That token is used to call the Outlook REST `calendarview` endpoint. Results are shown in a second WebView2 control that renders a small HTML/CSS/JS UI (`src/OpenCalendarCompanion/wwwroot`).

The WebView2 profile (cookies, sign-in state) is stored in `%LOCALAPPDATA%\OpenCalendarCompanion`. **Sign in...** in the tray menu brings the sign-in window back. **Switch account** clears the profile and signs in again.

### Caveats

- **Unofficial.** It depends on how Outlook on the web behaves today. If Microsoft changes that, the app may stop working until it's updated.
- Your organization's policies still apply. If you can't use Outlook on the web in Edge, this won't work either.
- It is not affiliated with or supported by Microsoft.

## Requirements

- Windows 10 or 11
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (preinstalled on Windows 11)
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) to run
- [.NET 8 SDK (or newer)](https://dotnet.microsoft.com/download) to build

## Build and run

```powershell
dotnet run --project src\OpenCalendarCompanion
```

Starting the app again, or passing `--show`, opens the popup of the running instance.

### Developing the UI

The UI is plain HTML, CSS, and JavaScript with no build step. Open it in any browser with built-in demo data:

```
src/OpenCalendarCompanion/wwwroot/index.html?demo&hour=8
```

Environment variables for debugging:

| Variable | Effect |
|---|---|
| `OCC_DEVTOOLS=1` | Enables WebView2 DevTools (F12) in the popup |
| `OCC_PIN=1` | Keeps the popup open when it loses focus |

## License

[MIT](LICENSE)
