# Changelog

## Test Versions

### 1.0.0.1

- The /walk skill writes step titles that start with a verb, such as "Stop the master at zero", since each one becomes the step's commit message.

## Released Versions

### 1.0.0.0

- First release: review code changes step by step, beside a diff and a Claude tutor chat, then approve and commit each step on its own.
- The /walk skill has Claude Code write the walkthrough, and walk's setup installs Claude Code, signs in, and installs the skill.
- The chat only reads. It starts from a copy of the /walk session, Copy as handoff passes a change on to a coding session, and Continue in terminal carries the conversation to a terminal.
- Approve a step, a file or a single change, and commit only what is approved; walk stages exactly those changes and leaves the files on disk alone. Suggested messages come from the step title, or name what new changes update.
- Branch review: a branch's commits since develop or main show as done, and only uncommitted changes are approved and committed.
- TwinCAT 3 files are split into POUs, methods, properties, actions and transitions, shown as Structured Text in XAE's colors. 22 other languages are checked, with a choice of themes.
- Runs on Windows and macOS, with a Windows installer, a macOS disk image build, and walk-cli for scripts.
