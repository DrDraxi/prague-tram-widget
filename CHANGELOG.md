# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/),
and this project adheres to [Semantic Versioning](https://semver.org/).

## [v4.1.0] - 2026-12-11

### Added
- A new hover card in place of the text tooltip. On the left is the tram you're tracking: line, direction, stop and platform, minutes and time with the delay, "Leave in N min" (from `MinMinutes`), the stops from where the tram is now to your stop with predicted times, and the next three departures
- On the right, "Also in your config": a small card for every other entry in `config.json` (other time windows and `DefaultConfig`), each with its next tram, when to leave and a mini track. They refresh about once a minute

## [v4.0.1] - 2026-12-02

### Fixed
- The widget finds its monitor again after Windows renames the display (after sleep, or when the monitor is turned off and on), instead of staying on the main taskbar. The monitor is now remembered by its hardware id
- Reordering on the main taskbar while the widget's monitor is off no longer forgets that monitor

## [v4.0.0] - 2026-12-01

### Changed
- Renamed to **PragueTramWidget** (was TramTracker), together with the repo (`DrDraxi/prague-tram-widget`) and the exe (`PragueTramWidget-<version>-win-x64.exe`)
- Settings now live in `%LOCALAPPDATA%\PragueTramWidget`. On first start they're copied from `%LOCALAPPDATA%\TramTracker`, which is left as a backup
- The old "TramTracker" startup entry is removed; the widget registers itself as "PragueTramWidget"

### Added
- README

## [v3.2.1] - 2026-12-01

### Changed
- Picking the widget up and putting it down is animated: the widget morphs into the bubble and back
- Releasing the bubble anywhere above a monitor drops it onto that monitor's taskbar, next to where you let go. Esc still puts it back

## [v3.2.0] - 2026-12-01

### Added
- Move the widget to another monitor: drag it up off the taskbar and it becomes a bubble showing the line badge; drop it on any taskbar. Releasing it elsewhere or pressing Esc puts it back. The monitor is remembered

## [v3.1.0] - 2026-11-26

### Added
- `MinMinutes` per time window (or flat config / `DefaultConfig`): skip trams you can't make it to, e.g. `"MinMinutes": 5` for a 5-minute walk. The route track then counts down to "leave now"

### Fixed
- Trams more than ~10–25 minutes away weren't found at busy stops (e.g. Karlovo náměstí): the API returns at most 100 departures for the whole station. The widget now finds the platform the tracked line leaves from and queries just that platform (~2 hours ahead, still one request per refresh)

## [v3.0.0] - 2026-11-26

### Changed
- Complete rewrite on the new TaskbarWidget library: native AOT exe built on .NET 10 (~2 MB instead of ~14 MB, roughly a third of the memory, zero idle CPU)
- Modern Windows 11 look: Direct2D anti-aliased rendering, line badge, live countdown with delay, route track with a gliding vehicle dot, hover pill and fade-in tooltips
- Countdown is recomputed every few seconds from the departure time instead of only on each fetch
- Requests more departures when filtering by line/direction, so busy stops no longer report "no match"

### Added
- Right-click menu: Refresh now, Edit settings, Start with Windows, Exit
- Time windows accept an optional `Days` filter (`"Mon-Fri"`, `"weekends"`, …)
- Tests for the config and time-window logic
- Click the widget to refresh immediately; refreshes after waking from sleep
- Falls back to the scheduled time when a departure has no live prediction (previously showed "--")
- Keeps counting down on the last good data when a single fetch fails

### Fixed
- Widget could jump to the top of the screen (explorer restart, display/DPI change, auto-hide taskbar)
- Widgets could swap places or leave gaps "randomly" when several widgets were running
- Widget hid itself when clicking the desktop
- Widget never appeared if Windows started it before the taskbar existed

## [v2.0.4] - 2026-02-17

### Fixed
- Hover overlay now activates over the entire widget area, not just the line number badge

## [v2.0.3] - 2026-02-16

### Fixed
- Widget now auto-positions correctly when running as the only widget
- Periodic position drift detection keeps widget aligned with tray area
- Widget repositions on display resolution and system settings changes
- Rapid left-clicks no longer ignored on every other click

## [v2.0.2] - 2026-02-13

### Fixed
- Widgets no longer display over fullscreen applications

## [v2.0.1] - 2026-02-12

### Changed
- Smooth lerp animation when dragging widgets to reorder
- Smooth animation when neighboring widget resizes (widgets slide instead of snapping)
- Enabled IL trimming — exe size reduced from 89 MB to ~14 MB
- Removed unused `System.Drawing.Common` dependency
- Switched to source-generated JSON serialization (trim-safe)

### Fixed
- Right-click no longer ignored on every other rapid click

## [v2.0.0] - 2026-02-12

### Changed
- Replaced WinUI 3 / Windows App SDK with pure Win32 GDI rendering (~10 MB exe vs ~153 MB)
- Widget rendering now uses `TaskbarWidget.Widget` API with immediate-mode GDI
- Route visualization drawn via Canvas API (circles, lines) instead of XAML shapes
- Refresh timer uses `widget.SetInterval()` instead of `DispatcherQueueTimer`
- No runtime prerequisites needed (removed WinUI 3 framework dependency)

### Added
- Drag-to-reorder support — reorder widgets by dragging
- Cross-widget atomic repositioning when widget resizes

### Removed
- All XAML files (`App.xaml`, `MainWindow.xaml`, `TramWidgetContent.xaml`)
- `Microsoft.WindowsAppSDK` and `Microsoft.Windows.SDK.BuildTools` NuGet dependencies

## [v1.4.1] - 2026-02-11

### Fixed
- Startup registry path now updates when app is moved to a new location

## [v1.4.0] - 2026-02-11

### Added
- Windows startup support — app can auto-launch on Windows login via registry
- `startWithWindows` configuration option (default: true)

## [v1.3.0] - 2026-02-05

### Added
- Automatic text color adaptation based on Windows light/dark mode using WinUI 3's native ActualTheme property
- TextColor configuration option with values: "auto" (default), "white", or "black"
- Real-time theme change detection using ActualThemeChanged event - text color updates instantly when Windows theme changes
- Text color automatically updates when config is reloaded

### Changed
- Arrival time text now displays in white for dark mode and black for light mode (when TextColor is "auto")

### Fixed
- Dark mode detection now uses WinUI 3 framework-native ActualTheme API instead of registry access for proper theme detection

## [v1.2.0] - 2026-02-04

### Added
- Next tram arrival time displayed in tooltip showing when the following tram will arrive

## [v1.1.0] - 2026-02-04

### Added
- Time-based configuration system allowing different stations/lines at different times of day
- Support for time windows (e.g., track line 12 from 10:00-16:00, line 17 from 16:00-23:59)
- Midnight-crossing time windows (e.g., 22:00-02:00 for night service)
- Dynamic configuration reloading without app restart
- Configuration changes take effect automatically on next refresh cycle (default 30 seconds)
- Automatic refresh interval adjustment when changed in config
- Configuration validation with debug warnings for invalid time formats
- Example configuration files (config.example.json and config.legacy.example.json)

### Changed
- Configuration is now reloaded on every API call to pick up changes immediately
- Refresh timer automatically adjusts when RefreshIntervalSeconds is changed

## [v1.0.1] - 2026-02-03

### Added
- API key can now be configured in config.json as fallback when .env file is not present

## [v1.0.0] - 2026-02-03

### Added
- Initial release
- Windows taskbar widget showing Prague tram arrival times
- Real-time data from Golemio API
- Visual route display with 3 stops and moving vehicle indicator
- Vehicle position based on minutes to arrival
- Delay color coding (green = on time, orange = slight delay, red = significant delay)
- Traveled path visualization (line painted behind vehicle)
- User station highlighted in white
- Line number badge with arrival time in minutes
- Configurable station, line number, and direction filtering
- 30-second polling interval (configurable)
- Tooltip with full departure details
- Native hover effect matching Windows taskbar style
