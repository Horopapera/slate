# Slate

A lightweight glass side panel for Windows 11 that keeps the desktop clear: it houses your apps, tidies the desktop,
and can stand in for the taskbar.

## What it does

- **Panel:** a frosted glass sidebar (docked rail, auto-hide, or a floating draggable widget) that spreads open on hover.
- **Groups:** apps sit in folders. Opening a folder pops out a second glass panel with its apps as a cluster of tiles.
- **Open windows:** an "Open" folder lists running windows, with running markers on your own apps.
- **Window switcher:** a list of open windows at the pointer, on a shortcut (hold and tap to step, let go to switch).
- **Taskbar replacement:** optional. Hides the Windows taskbar and shows clock, volume, network and battery in the panel.
- **Tidy:** sweeps desktop shortcuts into the panel and files everything else into an archive folder. Nothing is deleted and every tidy can be undone.
- **Safe storage:** settings live in `%LOCALAPPDATA%\Slate\state.json`, with the previous save and daily copies kept beside it. If the file cannot be read, Slate waits and retries rather than starting empty.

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
| `src\Switcher.cs` | The window switcher |
| `src\Taskbar.cs`, `src\Status.cs` | Open windows, taskbar control, volume, network, battery |
| `src\Settings.cs` | The settings window |
| `src\Lab.cs`, `src\Lens.cs` | The glass (composition backdrop) and the edge lens |
| `src\Program.cs`, `src\Install.cs` | Startup, shortcuts, self-test, install and uninstall |
| `setup\Setup.cs` | The installer |
