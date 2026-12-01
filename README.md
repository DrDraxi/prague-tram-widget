# PragueTramWidget

A Windows 11 taskbar widget with live Prague tram departures from the [Golemio API](https://api.golemio.cz/):

![PragueTramWidget on the taskbar](docs/screenshot.png)

- The line badge, minutes until the tram leaves, and its delay
- A small route track: the tram's dot moves towards your stop as it approaches
- Time windows: track a different stop, line or direction depending on the time of day and the day of the week
- `MinMinutes`: skip trams you can't make it to (your walk to the stop); the track then counts down to "leave now"

Built on [taskbar-widget](https://github.com/DrDraxi/taskbar-widget): Direct2D, drag to reorder, drag up to move it to another monitor's taskbar, and a single ~2 MB NativeAOT exe.

## Install

1. Download `PragueTramWidget-vX.Y.Z-win-x64.exe` from [Releases](https://github.com/DrDraxi/prague-tram-widget/releases) and run it. It starts with Windows (untick it in the right-click menu).
2. Get a free API key at https://api.golemio.cz/ and put it in the config as `"ApiKey"`, or as `GOLEMIO_API_KEY=...` in a `.env` file next to the exe.

Click the widget to refresh; right-click for settings.

## Settings

`%LOCALAPPDATA%\PragueTramWidget\config.json` (right-click → Edit settings…). Edits apply on the next refresh, no restart needed. See [config.example.json](config.example.json):

```json
{
  "ApiKey": "your_api_key_here",
  "RefreshIntervalSeconds": 30,
  "TimeWindows": [
    { "StartTime": "07:00", "EndTime": "10:00", "Days": "Mon-Fri",
      "StationName": "Kobylisy", "LineNumber": "17", "Direction": "Sídliště Modřany", "MinMinutes": 4 }
  ],
  "DefaultConfig": { "StationName": "Kobylisy", "LineNumber": "17", "Direction": null }
}
```

| Key | |
|---|---|
| `TimeWindows` | `StartTime`/`EndTime` (24 h, may cross midnight), optional `Days` (`"Mon-Fri"`, `"Sat,Sun"`, `"weekdays"`, `"weekends"` or a list), `StationName`, `LineNumber`, `Direction`, `MinMinutes`. The first matching window wins |
| `DefaultConfig` | Used when no window matches |
| `RefreshIntervalSeconds` | 10–3600, default 30 |
| `DepartureLimit`, `TextColor` (`auto`/`white`/`black`), `StartWithWindows` | |

Older configs with flat `StationName` / `LineNumber` / `Direction` fields still work (see [config.legacy.example.json](config.legacy.example.json)).

Upgrading from TramTracker (v3 and older): the settings in `%LOCALAPPDATA%\TramTracker` are copied over on first start.

## Building

```bash
git submodule update --init --recursive
dotnet build -p:Platform=x64
dotnet test src/PragueTramWidget.Tests/PragueTramWidget.Tests.csproj -p:Platform=x64
dotnet publish src/PragueTramWidget/PragueTramWidget.csproj -c Release -r win-x64 -p:Platform=x64 -o publish
```

Publishing needs the Visual Studio "Desktop development with C++" workload, with `vswhere.exe` on `PATH`.
