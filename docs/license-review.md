# Dependency and licence review

Reviewed on 2026-12-25 for version 0.1.0. The project is MIT-licensed.

**Result:** every component of the released application has a permissive licence that is compatible with distributing this
project under MIT. None is copyleft. Their notices must accompany the binaries, and every release archive contains them in
`THIRD-PARTY-NOTICES.txt`.

## In the application

| Component | Version | Licence |
|---|---|---|
| .NET runtime (self-contained builds) | 10.0 | MIT, with the runtime's third-party notices |
| Avalonia, .Desktop, .Themes.Fluent, .Win32, .X11, .Native, .FreeDesktop, .FreeDesktop.AtSpi, .HarfBuzz, .Skia, .Remote.Protocol | 12.2.2 | MIT |
| Avalonia.Fonts.Inter | 12.2.2 | MIT; the Inter font itself: SIL Open Font License 1.1 |
| Avalonia.Angle.Windows.Natives (Windows) | 2.1.27548.20260419 | BSD-3-Clause (ANGLE) |
| SkiaSharp and its native libraries | 3.119.4 | MIT; Skia: BSD-3-Clause, with notices of the libraries it contains |
| HarfBuzzSharp and its native libraries | 8.3.1.3 | MIT; HarfBuzz: Old MIT |
| MicroCom.Runtime | 0.11.7 | MIT |
| Tmds.DBus.Protocol (Linux) | 0.94.1 | MIT |
| CommunityToolkit.Mvvm | 8.4.2 | MIT |

## Only for building and testing

| Component | Version | Licence |
|---|---|---|
| Avalonia.BuildServices | see lock files | MIT. Sends anonymous build statistics unless `AVALONIA_TELEMETRY_OPTOUT=1` is set |
| Avalonia.Headless, Avalonia.Headless.XUnit | 12.2.2 | MIT |
| xunit.v3 | 4.0.4 and 3.2.2 | Apache-2.0 |

## How it is kept up to date

`scripts/third-party-notices.sh` builds the notices from the restored packages in CI. It stops when a shipped package has a
licence that has not been reviewed. Versions are pinned in `Directory.Packages.props` and in lock files.
