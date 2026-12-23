# walk

walk reviews code changes step by step, like a pull request with a tutor beside it. Claude Code writes a walkthrough
of your changes; walk shows each step beside its diff, answers your questions about it, and commits each step on its
own. It works with any git repository, in most any language.

## What it does

- **Steps beside the diff:** the `/walk` skill writes the walkthrough, in the order that builds understanding.
- **A tutor chat:** ask Claude about the step on screen. It only reads; **Copy as handoff** passes a change on to a
  coding session.
- **Approve, then commit:** approve a step, a file or a single change, and commit only what you approved.
- **Branch review:** a branch's commits since `develop` or `main` show as done, and you commit the rest as you go.

## Get it

- **[Install walk](docs/install.md):** download an unsigned release for Windows or macOS.
- **[Build walk](docs/build.md):** build it from source with the .NET 10 SDK.

## Quickstart

1. Open walk once. Its setup installs Claude Code if needed, signs you in, and installs `/walk`.
2. In a repository with work in progress, start Claude Code and type `/walk`. walk opens on the changes right away, and the steps appear once Claude has written them.
3. Read each step, ask about anything unclear, approve its changes and commit.

More in [Advanced use](docs/usage.md) and [Settings and data](docs/settings.md).

## Languages

walk shows changes to any text file. Coloring is checked for:

- C#, C, C++, Java, Swift, Visual Basic, Go and Rust
- Python, JavaScript, TypeScript, Ruby, PHP, PowerShell and shell scripts
- SQL, HTML, CSS, JSON, XML, YAML and Markdown
- TwinCAT 3: each POU, method, property, action and transition is reviewed on its own, as Structured Text rather than
  XML

## License

[MIT](LICENSE)
