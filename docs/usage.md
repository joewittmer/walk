# Advanced use

The [quickstart](../README.md#quickstart) covers the usual review: `/walk` in Claude Code, then each step in walk.
This page covers the rest.

## Open a repository

- **File > Open Folder…** picks a repository. From a terminal, `walk <repository folder>` opens one directly.
- **File > Open Walkthrough…** opens a walkthrough file kept somewhere else, as does
  `walk <repository folder> --walkthrough <file>`.
- **File > Refresh** reads the changes again. walk also reloads by itself when files in the repository change.

## Review without a walkthrough

The **Changes** tab lists every changed file and, in TwinCAT files, every changed POU, method, property, action and
transition. Pick one to see its diff, approve it, and commit, as with a step. The suggested commit message names
what you approved, such as "update fb_conveyor.updatespeed".

## TwinCAT projects

TwinCAT 3 files (`.TcPOU`, `.TcDUT`, `.TcGVL`, `.TcIO` and `.TcTTO`) are split into their objects: the POU,
interface, DUT, GVL or task, and each method, property, action and transition. Each is reviewed on its own as
Structured Text instead of XML, colored as in XAE or in the chosen theme.

Other languages beyond the [checked ones](../README.md#languages) are colored too; files in a language walk doesn't
know show as plain text.

## Branch review

On a branch with commits of its own, walk shows everything since the branch left the first of `origin/develop`,
`develop`, `origin/main`, `main`, `origin/master` and `master` that it shares history with. The status bar names
that branch and how many commits are on top of it; hover over it for the list.

Changes already committed are gray, with a grayed check, and can't be approved again. Only the uncommitted changes
are approved and committed, so you can keep committing as the review goes. A step waiting to be committed shows its
changes against your last commit, so an edit to lines the branch added still shows as its own change.

## Approve and commit

- **One change:** the check box beside it in the diff.
- **What's on screen:** **Approve all** above the diff, for the step, file or method shown.
- **Everything:** **Review > Approve All Changes**. **Review > Clear Approvals** starts over.

The marks in the lists follow along: a check when everything in it is approved, a dash when only some is. A step's
dot turns amber when all its changes are approved but not committed, and green once they are.

Committing stages only the approved changes and commits them; the files on disk are left as they are, along with
everything not approved. The suggested message is the step's title, or, for new changes in a step already
committed, what they update. Edit it before committing if you like.

## Edit code

To edit code from the diff, click the pencil on a part's title bar, press **Edit** (the pencil in the diff's header)
or F2 for the line under the caret, or double-click a line on the new side. The editor takes the diff's place, on
the code that line belongs to: a whole ordinary file, or a TwinCAT method, property or action's Variables or Body as
Structured Text. Graphical code and TwinCAT safety projects can't be edited here.

Side by side, the part as the diff's old side has it stays on the left. Both sides mark how they differ as you type,
in the diff's colors: changed lines blue with their changed words brighter, added lines green, and a red wedge in the
margin where lines were removed. In the unified layout the editor shows alone, with the same marks.

The toolbar:

- **Save:** Ctrl+S. Only that code is written back into the file, in its own line endings and encoding, and the diff
  refreshes. Undo and redo carry on through saves until the editor closes.
- **Undo, Redo:** Ctrl+Z, and Ctrl+Y or Ctrl+Shift+Z.
- **Previous, Next change:** Shift+F7 and F7 move between the marked lines.
- **Revert:** replaces your text with the old side's, as one step you can undo. Nothing is written until you save.
- **Done:** Esc goes back to the diff at the same line, asking first about unsaved changes.

If the code changed on disk since you opened it, walk saves nothing. **Reload** takes the file as it is now, as a
step you can undo. If XAE has the file open, let it reload the file after you save.

## The chat

Each question goes with a note of the step or file on screen, so "this" means what you are looking at. The chat
only reads; it can't change files.

- **Copy as handoff**, under each answer, copies the step, your question and Claude's answer, to paste into a Claude
  Code session that makes the change. walk shows the new diff once the files are saved.
- **Continue in terminal**, under the latest answer, copies a command that carries the conversation on in a
  terminal. The chat in walk then goes on from a copy, so the two never write to one conversation.
- After `/walk`, the chat starts from a copy of the session that wrote the walkthrough, so it already knows why the
  changes were made.

## Keyboard shortcuts

On macOS, use Cmd where this says Ctrl.

| Keys | Does |
| --- | --- |
| F7, Shift+F7 | Next and previous change, in the diff or the editor |
| F2 or double-click | Edit the line in its file |
| Ctrl+S | Save the edit |
| Ctrl+Z, Ctrl+Y or Ctrl+Shift+Z | Undo and redo while editing |
| Esc | Close the editor |
| Ctrl+Enter | Commit what is approved |
| Ctrl+Shift+A | Approve all changes |
| Ctrl+O | Open a repository |
| F5 | Refresh |
| Enter in the chat | Send the question; Shift+Enter starts a new line |

## walk-cli

`walk-cli` prints the uncommitted changes the way walk reads them, with TwinCAT files split into their objects. Use
it in scripts, or to give another tool walk's view of a change.

```text
walk-cli diff [--repo <path>] [--staged] [--summary] [-- <pathspec>...]
```

- Without options, it compares `HEAD` with the working folder, untracked files included.
- `--staged` compares `HEAD` with the staged files instead.
- `--summary` lists the changed files and objects without their diffs.
- `-- <pathspec>` limits it to some files, as with `git diff`.
