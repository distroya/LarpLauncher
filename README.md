# Larp Launcher

A minimal Windows launcher for the Larp runtime.

- **Series S** runs `bin\launch.ps1 -SeriesS`.
- **Series X** runs `bin\launch.ps1`.
- The runtime is discovered from, in order: the saved path in settings, the executable's folder, its parent folder, `<exe dir>\runtime`, and `C:\larp`.
- The gear icon opens a settings panel where the Larp root folder can be selected. The path is stored in `%LOCALAPPDATA%\hermes\launcher\config.json`.
- To replace the artwork, drop a `background.jpg` next to the executable.
- The launcher never modifies the runtime's settings, cache, or saves.

## Requirements

- Windows 10/11 x64
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (the build is framework-dependent)
- A Larp runtime folder containing `bin\launch.ps1` and a configured `game-dir.txt`

## Build

Requires the .NET 8 SDK with Windows Desktop support.

```bat
build.cmd
```

The executable is written to `publish\LarpLauncher.exe`.

## How it works

The launcher starts the runtime's own `bin\launch.ps1` through PowerShell instead of
reimplementing its logic, and without the `pause` console window that the `.cmd`
wrappers add. It waits for the game process to exit and reports the exit code.

## Project layout

| Path | Purpose |
|---|---|
| `MainWindow.xaml` | Borderless UI, artwork, profile selector, settings overlay |
| `MainWindow.xaml.cs` | Runtime discovery, launch/monitor, config persistence |
| `Assets/` | Embedded fallback artwork and icon |
| `build.cmd` | Publish script |

## License

GPL-3.0. See [LICENSE](LICENSE).