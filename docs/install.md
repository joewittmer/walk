# Install walk

Install an unsigned release of walk. It brings its own .NET, so you don't need the .NET SDK. To build walk from its
source instead, see [Build walk](build.md).

You need [git](https://git-scm.com/) and the [Claude Code](https://claude.com/claude-code) command line. walk's
setup window checks for Claude Code, installs it if it is missing, signs you in, and installs the `/walk` skill.

## Windows

1. Download `walk-<version>-win-x64-setup.exe` from the [latest release](https://github.com/joewittmer/walk/releases/latest).
2. Run it. It installs walk with a Start menu entry, and puts `walk` and `walk-cli` on the `PATH`.
3. The first time, Windows warns about it. See [First launch](#first-launch).

## macOS

1. Download the disk image for your Mac from the [latest release](https://github.com/joewittmer/walk/releases/latest): `walk-<version>-macos-arm64.dmg` for Apple silicon,
   or `walk-<version>-macos-x64.dmg` for Intel.
2. Open it and drag walk to Applications.
3. The first time, macOS blocks it. See [First launch](#first-launch).

## First launch

walk isn't signed by Microsoft or Apple, since signing costs a yearly fee. The first time you open it, your computer
warns that it doesn't know who made it. You allow it once, and walk opens normally after that. The dialogs' wording
differs a little between versions; where to click doesn't.

### Windows

When **Windows protected your PC** appears for the setup file, click **More info**, then **Run anyway**.

The release also has `walk-<version>-win-x64.zip`, to run walk without installing it. Before unzipping it, open its
**Properties** and tick **Unblock**, or Windows warns about each file in it.

### macOS

1. Open walk from Applications. macOS says it can't check walk for malicious software. Click **Done**, not
   **Move to Trash**.
2. Open **System Settings > Privacy & Security** and scroll down to **Security**. A line says walk was blocked;
   click **Open Anyway** beside it and enter your password.
3. Open walk again and click **Open**.

Since macOS 15, right-clicking walk and choosing **Open** no longer gets past this; use **Open Anyway** as above.

## Update

Install the new release over the old one, the same way. Your settings, walkthroughs and progress are kept.

## Uninstall

- **Windows:** **Settings > Apps > Installed apps**, then walk's **…** menu and **Uninstall**.
- **macOS:** drag walk from Applications to the Trash.

This leaves your data in place, in case you install walk again. To remove it too, delete:

| What | Windows | macOS |
| --- | --- | --- |
| Settings | `%APPDATA%\walk` | `~/.config/walk` |
| Walkthroughs and progress | `%USERPROFILE%\.walk` | `~/.walk` |
| The `/walk` skill | `%USERPROFILE%\.claude\skills\walk` | `~/.claude/skills/walk` |
