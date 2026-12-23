# Changelog

## Test Versions

## Released Versions

### 1.1.3.0

- On a branch with commits, a step waiting to be committed shows its changes against the last commit, so an edit to lines the branch added, or a file put back as it was, shows as its own change. /walk numbers those steps' lines the same way.

### 1.1.2.0

- Commits are quicker: walk reads all the files it needs with one git, rereads only the approved files to commit them, and reloads once afterwards.

### 1.1.1.0

- Opened without a repository, as from the Start menu, walk asks you to open one instead of showing git's error.

### 1.1.0.0

- Edit code from the diff: a pencil on each part's title bar, the Edit button, F2 or a double-click opens the method, property or file in an editor. It marks changed lines, words and removals in the diff's colors, keeps the old side beside it side by side, and has a toolbar to save, undo, redo, step through changes and revert. Saving writes only that code back, in its own line endings and encoding, and walk saves nothing if the file changed outside walk.
- /walk opens walk first, so the changes show within seconds and the steps appear once the walkthrough is saved.
- /walk writes step titles that start with a verb, since each one becomes the step's commit message.

### 1.0.0.0

- First release: review code changes step by step, beside a diff and a Claude tutor chat, then approve and commit each step on its own.
- The /walk skill has Claude Code write the walkthrough, and walk's setup installs Claude Code, signs in, and installs the skill.
- The chat only reads. It starts from a copy of the /walk session, Copy as handoff passes a change on to a coding session, and Continue in terminal carries the conversation to a terminal.
- Approve a step, a file or a single change, and commit only what is approved; walk stages exactly those changes and leaves the files on disk alone. Suggested messages come from the step title, or name what new changes update.
- Branch review: a branch's commits since develop or main show as done, and only uncommitted changes are approved and committed.
- TwinCAT 3 files are split into POUs, methods, properties, actions and transitions, shown as Structured Text in XAE's colors. 22 other languages are checked, with a choice of themes.
- Runs on Windows and macOS, with a Windows installer, a macOS disk image build, and walk-cli for scripts.
