# Settings and data

## Settings

The gear at the top right opens them. Each change is saved at once.

- **Claude:**
  - **Setup** checks Claude Code and the `/walk` skill again, and installs or updates what is missing.
  - **Model** picks the model the chat asks, or leaves it to Claude Code.
  - **Claude CLI** points to a `claude` command other than the one on the `PATH`.
- **Appearance:**
  - **Theme** colors the code at once; the window takes the theme's light or dark look after **Restart walk**.
  - **Structured Text in XAE's colors** keeps TwinCAT code as XAE shows it in a dark theme.
- **Review:**
  - **Diff** shows changes side by side or unified.
  - **Lines of context** sets how much unchanged code stays around each change before the rest is folded away.
  - **Ignore whitespace** hides changes that only move spaces.
  - **Code font size** and **Explanation and chat font size** size the text.

They are kept in `%APPDATA%\walk\settings.json` on Windows and `~/.config/walk/settings.json` on macOS.

## Data

Each repository's walkthrough and progress, the steps read and the commits each became, are kept outside it, in
`~/.walk/<repository folder>/`, so nothing is added to the repository. `/walk` writes the walkthrough there.

The `/walk` skill is installed in Claude Code's skills, in `~/.claude/skills/walk`.

## Environment variables

| Variable | Does |
| --- | --- |
| `WALK_SETTINGS` | The settings file to use instead |
| `WALK_DATA` | The folder for walkthroughs and progress instead of `~/.walk` |
| `WALK_CLAUDE` | The `claude` command to use, ahead of the one in settings |
