---
name: walk
description: Walks the reviewer through this branch's changes in walk, step by step, like a pull request: its commits since it left develop or main, and the uncommitted changes on top. They learn what the code does, and approve and commit the uncommitted changes step by step. Use when the user types /walk or asks for a walkthrough or guided review of a branch or of uncommitted changes.
---

# Walk through the branch

Open walk, then write a walkthrough of every change on this branch for it. walk shows each step beside its diff,
lets the reviewer ask about it, and commits each approved step on its own. The goal is that the reviewer understands
the change, so teach rather than summarize.

## 1. Open walk

Open walk first, so the reviewer can look at the changes while you write. Delete the walkthrough from the last
`/walk`, `~/.walk/<repository folder name>/walkthrough.json`, if there is one, so walk doesn't show its old steps.
Then start walk on this repository, without waiting for it to close or checking that it started:

{{open walk}}

If walk is already open on this repository, don't start another: it shows the new walkthrough by itself once it is
saved.

## 2. Read the changes

- Find the base, as walk does: the first of `origin/develop`, `develop`, `origin/main`, `main`, `origin/master` and
  `master` for which `git merge-base HEAD <branch>` succeeds. That commit is the base. When `git log --oneline
  <base>..HEAD` lists no commits, the base is `HEAD` and only the uncommitted changes are reviewed.
- `git log <base>..HEAD` for the branch's commits and what they say, `git status --short`, and `git diff <base>`
  (everything since the base, uncommitted changes included), plus every untracked file.
- Keep the changes already committed on the branch and the uncommitted ones in separate steps. walk shows a step of
  committed changes against the base, as done, and a step of uncommitted changes against `HEAD`. Only the
  uncommitted ones are approved and committed: each hunk of `git diff -U0 HEAD` is one piece, approved and
  committed whole.
- Line numbers come from `git diff -U0 <base> -- <file>` for committed changes and from `git diff -U0 HEAD --
  <file>` for uncommitted ones: in `@@ -a,b +c,d @@`, the removed lines are `a` to `a+b-1` at the base or `HEAD`,
  and the added lines are `c` to `c+d-1` in the working file.
- Read enough of the surrounding code to explain why each change is there, and note where each change sits: the
  method, and in a state machine the `CASE` state and step.

## 3. Plan the steps

- One step teaches one idea: a contract and its users, a new state, a helper and its callers.
- Group by idea, not by place. Follow each new or changed name (a state, variable, method, type or setting)
  through every changed line that uses it: where it is declared, set, reset, used, logged and handled on stop or
  abort. Those lines go in one step even when they sit in different methods or files, so the reviewer sees the code
  that moves together. A step for each method or each file splits an idea apart.
- When a hunk mixes ideas, put it in the step most of it belongs to. That step's `explain` says what the other lines
  are for and which step covers their idea.
- Grouping decides which hunks a step holds, not what its text covers: an idea's other lines are taught in their own
  steps.
- Order the steps so each builds on the ones before: types and contracts first, then logic, then tests, then
  version and changelog.
- Every change belongs to exactly one step. Each step of uncommitted changes should make sense as a commit of its
  own; keep an uncommitted hunk in one step.
- Group the steps into a few chapters by topic, not by test or build number.

## 4. Write the walkthrough

Write it to a temporary file, and save it in walk's folder for this repository only after the check below, so walk
shows it once and finished: `~/.walk/<repository folder name>/walkthrough.json`, for example
`C:\Users\<you>\.walk\my_project\walkthrough.json`. That is outside the repository, so nothing is added to the
clone. Create the folder if it is missing.

```json
{
  "title": "Short title of the work",
  "overview": "Markdown: what changed and why, in a few sentences.",
  "session": "${CLAUDE_SESSION_ID}",
  "chapters": [
    {
      "title": "Topic",
      "summary": "One sentence.",
      "steps": [
        {
          "id": "s01-short-name",
          "title": "What this step does",
          "explain": "Markdown.",
          "check": "Markdown list of what the reviewer should verify.",
          "select": [
            { "file": "src/Module/FB_Example.TcPOU", "old": [[80, 82]], "new": [[49, 50], [61, 61]] },
            { "file": "src/Other/Whole.cs" }
          ]
        }
      ]
    }
  ]
}
```

- `session` is this conversation's id, exactly as given above. walk's chat starts from a copy of this conversation,
  so it already knows why the changes were made.
- A step's `title` starts with the verb for what the step does, such as "Stop the master at zero, then press the
  stands", not "The master stops at zero, ..." or "Close: the master stops at zero, ...". walk suggests it as the
  step's commit message, so it is a plain phrase with no colon; the chapter already names the topic.
- `file` is the path from the repository root; its end is enough when it is unique.
- `old` lists removed line ranges, at the base for committed changes and at `HEAD` for uncommitted ones, and `new`
  lists added line ranges in the working file. walk shows the
  methods and other objects those lines fall in. Leave both out to show the whole file.
- `explain` teaches the code the step shows, and nothing else. walk shows every method or object the ranges fall
  in, so the reviewer reads the text beside that code. Go through the step's changes in the order they appear there,
  name where each is, such as "in `Starting`, its `Idle` step", and say what it does and why. Cover every changed
  line: each branch of a new `CASE` or `IF`, including an `ELSE` or an empty one.
- Code the step relies on but does not show, such as its caller or where a variable is set, gets one line naming
  where it is and which step shows it, like "`Execute` calls it every cycle (step 16)". Don't explain it here.
- When a method the step shows also holds another step's changes, say in one line which lines those are and which
  step covers them.
- Keep it short: a few sentences or bullets. Name variables and methods in backticks, and quote code only when the
  line itself is the point.
- `check` lists the few things that could be wrong and that the reviewer can confirm in the code this step shows.

## 5. Check it

Before saving the walkthrough where walk reads it, check every step against the code:

- Read each step as walk shows it: every method or object its ranges fall in. The method and state that
  `explain` names are where those lines are, and every claim in `explain` and `check` matches code on that screen.
- Every changed line on that screen is explained, or named as another step's. Nothing in `explain` or `check`
  describes code the step doesn't show, apart from the one-line pointers.
- Every file the branch's commits changed (`git diff --stat <base> HEAD`) is in a step, and every hunk of
  `git diff -U0 HEAD` and every untracked file is in exactly one step.

Fix what doesn't match, then save it in walk's folder. walk shows it within a second.

## 6. Hand it over

Tell the reviewer in one or two sentences how many steps there are and which one to start with. Don't stage or
commit anything yourself; the reviewer approves and commits each step in walk.
