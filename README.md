# Slate

A lightweight glass side panel for Windows 11 that keeps the desktop clear: it houses your apps, tidies the desktop,
and can stand in for the taskbar.

## Install

Download `SlateSetup.exe` from the [latest release](https://github.com/Horopapera/slate/releases/latest) and run it.

- Windows 11, 64-bit. Nothing else to install: Slate uses the .NET Framework 4.8 that ships with Windows.
- It installs for the current user only, under `%LOCALAPPDATA%\Programs\Slate`, and needs no administrator rights.
- The installer is not code-signed, so Windows SmartScreen may show "Windows protected your PC". Choose **More info**,
  then **Run anyway**. Each release lists the file's SHA-256 so you can check the download first:
  `Get-FileHash SlateSetup.exe`.
- To update, use **Update** in Slate's tray menu or on the About page when a new version is offered, or run the newer
  installer over the old one. Your apps, groups and settings are kept either way.
- To remove it, use Settings > Apps > Installed apps > Slate > Uninstall.

## What it does

- **Panel:** a frosted glass sidebar (docked rail, auto-hide, or a floating draggable widget) that spreads open on hover. With more than one display, you choose which one it lives on.
- **Groups:** apps sit in folders. Opening a folder pops out a second glass panel with its apps as a cluster of tiles. Groups open on hover or on click, as you prefer. New group offers ready names (Favourites, Productivity, Work, Games and more) or your own.
- **Files, folders and web links:** drop anything on the panel or on a group to add it there. A web address becomes a link tile.
- **Recent and Frequent:** two groups that fill themselves from what you open through Slate.
- **Open a whole group:** one click opens every app in a group, and can put their windows back where you had them.
- **Animated group icons:** a group can show a small glass icon (star, bolt, cube or grid) that plays a short loop while the pointer is on it. Right-click a group and choose Icon to pick one, or keep the mosaic of the apps inside. You can add your own: see below.
- **Type to launch:** a shortcut opens a search box. Type part of a name to open one of your apps, anything in the Start menu, or an open window.
- **Open windows:** an "Open" folder lists running windows, with running markers on your own apps. Right-click a window to minimise, maximise, close it or move it to another display. Hover for a live preview.
- **Recent files:** right-click an app for the files it opened lately.
- **Window switcher:** a list of open windows at the pointer, on a shortcut (hold and tap to step, let go to switch). It can take over Alt+Tab.
- **Taskbar replacement:** optional. Hides the Windows taskbar and shows clock, volume, network and battery in the panel, with media controls for whatever is playing and a month calendar on the clock.
- **Tidy:** sweeps desktop shortcuts into the panel and files everything else into an archive folder. Nothing is deleted and every tidy can be undone.
- **Safe storage:** settings live in `%LOCALAPPDATA%\Slate\state.json`, with the previous save and daily copies kept beside it. If the file cannot be read, Slate waits and retries rather than starting empty.

## Shortcuts

Every shortcut is set on the **Shortcuts** page in Settings, each with Reset and Off. Slate refuses keys that Windows
keeps for itself and tells you when another app already holds the one you picked.

| Action | Default |
| --- | --- |
| Open the panel | Ctrl+Alt+Space |
| Type to launch | Alt+Shift+Space |
| Window switcher | Alt+` (Ctrl+Alt+` where a Japanese, Chinese or Korean keyboard is installed) |
| Show the system tray | not set |
| Replace Alt+Tab | off |

**Replace Alt+Tab** hands Alt+Tab to Slate's switcher. It uses a low-level keyboard hook that only takes Tab while Alt
is held and never records keys. It gives Alt+Tab back to Windows whenever Slate is busy, and it cannot work over apps
running as administrator or on the sign-in, lock and UAC screens.

## Keyboard and screen readers

Everything in Slate can be reached without a mouse, and every control has a name for Narrator and NVDA.

- **Panel:** Tab moves between the search box, the rows, the clock and the buttons. Up and Down walk the rows, Home and
  End jump to the first and last. Enter or Space opens an app, switches to a window, or opens a group. The menu key or
  Shift+F10 opens the same menu as a right-click. Escape clears the search, then closes the panel and returns to the
  window you were in.
- **Group pop-out:** arrows walk the tiles, Enter opens, Escape closes.
- **Calendar:** Left and Right (or PageUp and PageDown) change the month, Home returns to this month.
- **Type to launch and the switcher:** type to filter, Down or Tab for the next result, Enter to open.
- **Settings:** Ctrl+Tab and Ctrl+Shift+Tab change page. Alt+Left and Alt+Right in a group's name move the group,
  Alt+Up and Alt+Down in an app's name move the app.

Live previews of windows appear on hover only.

## What Slate sends and stores

Slate has no account and no telemetry. Everything it keeps is in `%LOCALAPPDATA%\Slate` on your PC.

- **Update check** (on by default, switch on the About page): once a day, one request to
  `https://api.github.com/repos/Horopapera/slate/releases/latest`. It carries a generic User-Agent
  (`Slate-update-check`) and GitHub's own cache tag, with no cookies and nothing that identifies you or your PC.
  GitHub sees your IP address and the time, as any website does. Slate makes no other request by itself.
- **Updating from inside Slate:** the installer is downloaded from GitHub over https into the `update` folder and runs
  only after its SHA-256 matches the one published with the release. It needs no administrator rights. If it fails,
  it says so and starts Slate again. Used installers are removed at the next start.
- **What you open** (`usage.json`, on by default): launch counts for the Recent and Frequent groups. It never leaves
  the PC. "Remember what I open" off stops the recording and hides both groups, and "Clear history" deletes the file.
- **Window positions** for "Open all" are saved with the group in `state.json`.
- **Recent files** on an app's menu and **media controls** are read from Windows when shown. Nothing is copied.

## Tray icons in the panel (experimental)

With the taskbar hidden, the tray icons of other apps are out of reach. The tray button in the panel always brings
Windows' own tray up for a few seconds. As an experiment, off by default, Slate can also show those icons in the panel
itself, with left, right and double clicks passed on to the app. Slate always passes the tray traffic on to Explorer,
so quitting Slate leaves the Windows tray complete. The icons show while the clock shows in the panel. Windows keeps its
own network, volume and battery icons.

## Your own group icons

Put a PNG frame sheet in `%LOCALAPPDATA%\Slate\group-icons` (Preferences has a button that opens the folder) and press
Reload. A sheet is 60 frames of 96 pixels in 10 columns and 6 rows, 960 by 576, with transparency. The file name
becomes the icon's name. `tools\icon-sheets` makes a sheet from a short clip of an object on a black background.

## Build

Needs Visual Studio Build Tools 2022 (for the Roslyn `csc.exe`) and .NET Framework 4.8. No NuGet packages, no SDK.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This compiles `bin\Slate.exe` and `bin\SlateSetup.exe` (the installer, with Slate embedded). Add `-Install` to install
straight away. The installer puts Slate in `%LOCALAPPDATA%\Programs\Slate` for the current user.

## Checks

```powershell
bin\Slate.exe --selftest report.txt
```

Runs the built-in self-test against throwaway folders and writes one PASS or FAIL line per check.

## Layout

| Path | What |
| --- | --- |
| `src\Core.cs` | Settings and storage, shell helpers, the desktop organiser |
| `src\Sidebar.cs` | Theme, the panel window, folders and their pop-outs |
| `src\Flyout.cs` | The folder pop-out window |
| `src\Settings.cs` | The settings window |
| `src\Hotkeys.cs`, `src\KeyboardHook.cs` | Global shortcuts, and the Alt+Tab hook |
| `src\Extensions.cs` | Where features plug in: menus, settings rows, computed groups, start and stop |
| `src\Launcher.cs` | Type to launch |
| `src\Switcher.cs` | The window switcher |
| `src\Taskbar.cs`, `src\Status.cs` | Open windows, taskbar control, volume, network, battery |
| `src\TrayHost.cs` | Tray icons in the panel |
| `src\Media.cs`, `src\CalendarFlyout.cs` | Media controls, and the calendar on the clock |
| `src\WindowActions.cs`, `src\RecentDocs.cs` | Window actions and previews, and recent files per app |
| `src\Drops.cs`, `src\GroupPresets.cs` | Dropped files and links, and the ready-made groups |
| `src\Usage.cs`, `src\GroupLaunch.cs` | Recent and Frequent groups, and opening a whole group |
| `src\Monitors.cs`, `src\Screens.cs` | Displays, and the one the panel lives on |
| `src\Animated.cs`, `src\IconPacks.cs`, `assets\icons` | The animated group icons, your own sheets, and the built-in ones |
| `src\Updates.cs` | The update check and in-place update |
| `src\A11y.cs` | Screen reader names, arrow-key rules and announcements |
| `src\Lab.cs`, `src\Lens.cs` | The glass (composition backdrop) and the edge lens |
| `src\Program.cs`, `src\Install.cs` | Startup, self-test, install and uninstall |
| `setup\Setup.cs` | The installer |
| `tools\icon-sheets` | Makes a frame sheet from a clip of an object on black |

## Licence

MIT. See [LICENSE](LICENSE).
