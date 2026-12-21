# Build walk

Build walk from its source, to run it as you change it or to make your own installer. To install a built release
instead, see [Install walk](install.md).

## What you need

- The [.NET 10 SDK](https://dotnet.microsoft.com/download). The build scripts check for it.
- [git](https://git-scm.com/), and the [Claude Code](https://claude.com/claude-code) command line to use walk's
  chat and the `/walk` skill.
- For the Windows installer, [Inno Setup](https://jrsoftware.org/isinfo.php) 6 or 7.

## Build, test and run

```powershell
git clone https://bitbucket.org/joewittmer/walk.git
cd walk
dotnet build Walk.slnx
dotnet test Walk.slnx
dotnet run --project src/Walk.App -- <repository folder>
```

A build from source doesn't install the `/walk` skill until you open walk's setup window, from **Settings >
Setup**. The skill then opens this build.

## Make an installer

### Windows

```powershell
.\installer\build.ps1
```

It publishes walk and `walk-cli` as single files with their own .NET, then writes
`walk-<version>-win-x64-setup.exe` to `artifacts\installer`.

### macOS

On a Mac:

```bash
installer/build-macos.sh        # Apple silicon
installer/build-macos.sh x64    # Intel
```

It writes `walk.app` and `walk-<version>-macos-<architecture>.dmg` to `artifacts/macos-<architecture>`. The app is
signed for the Mac that built it only, so it opens there without the [First launch](install.md#first-launch) steps.

## The code

- `src/Walk.Core`: reading changes from git, pieces to approve, committing them, walkthroughs and the Claude chat.
- `src/Walk.TwinCat`: splitting TwinCAT files into units.
- `src/Walk.App`: the Avalonia app.
- `src/Walk.Cli`: `walk-cli`.

Write in US English: code, comments, docs, the /walk skill and commit messages.

Versions have four parts, `major.minor.patch.test`, set in `Directory.Build.props`. Each build to try out raises
the test number and adds a note to [CHANGELOG.md](../CHANGELOG.md); a release gathers those notes into one entry.

walk is built with [Avalonia](https://avaloniaui.net/), [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit),
[DiffPlex](https://github.com/mmanela/diffplex) and [TextMateSharp](https://github.com/danipen/TextMateSharp).
