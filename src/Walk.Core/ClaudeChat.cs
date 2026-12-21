using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Walk.Core;

public abstract class ChatEvent : EventArgs;

/// <summary>A piece of the answer as it streams in.</summary>
public sealed class ChatText(string text) : ChatEvent
{
    public string Text { get; } = text;
}

/// <summary>Claude used a tool, such as reading a file, while working on the answer.</summary>
public sealed class ChatToolUse(string name, string detail) : ChatEvent
{
    public string Name { get; } = name;

    public string Detail { get; } = detail;
}

/// <summary>The answer is complete, or failed with the message given.</summary>
public sealed class ChatTurnEnded(string? error) : ChatEvent
{
    public string? Error { get; } = error;
}

/// <summary>
/// A conversation with Claude Code through its command line, kept open between questions so it remembers them.
/// It runs in the repository with your own Claude Code login, and may read files and git history but not change
/// anything. Given the session that wrote the walkthrough, it starts as a copy of that conversation, so Claude knows
/// why the changes were made while that session goes on unchanged.
/// </summary>
public sealed class ClaudeChat(
    string workingDirectory,
    string? executable = null,
    string? model = null,
    string? copyOf = null) : IDisposable
{
    private const string Instructions = """
        You are the tutor inside walk, a desktop app where a reviewer goes through the uncommitted changes in a
        TwinCAT PLC repository step by step, approving and committing each step. Teach: help the reviewer understand
        what the changed code does and why, so they can judge it.

        Be very concise. Answer in two to four short sentences, or a few short bullets. No preamble, no restating the
        question, no closing summary. Use plain words, name the variable or method you mean, and quote a line of
        code only when it is the point. If more depth would help, offer it in one short line instead of writing it.

        A message may start with a [walk context] block naming the step or file on screen and its diff; answer
        about that unless asked otherwise. You may read files and run read-only git commands. Never edit files,
        stage, commit or switch branches.
        """;

    private static readonly string[] ReadOnlyTools =
        ["Read", "Grep", "Glob", "Bash(git diff:*)", "Bash(git log:*)", "Bash(git show:*)", "Bash(git status:*)"];

    // Your own settings may allow these; this chat only reads.
    private static readonly string[] GitWrites =
    [
        "Bash(git add:*)", "Bash(git commit:*)", "Bash(git push:*)", "Bash(git reset:*)", "Bash(git checkout:*)",
        "Bash(git switch:*)", "Bash(git restore:*)", "Bash(git stash:*)",
    ];

    private string _session = Guid.NewGuid().ToString();
    private string? _copyOf = copyOf;
    private bool _isStarted;
    private Process? _process;

    public event EventHandler<ChatEvent>? Received;

    /// <summary>Asks a question; the answer arrives through Received.</summary>
    public async Task SendAsync(string text)
    {
        if (_process is null or { HasExited: true } && !Start())
        {
            return;
        }

        var message = new JsonObject
        {
            ["type"] = "user",
            ["message"] = new JsonObject { ["role"] = "user", ["content"] = text },
        };
        await _process!.StandardInput.WriteLineAsync(message.ToJsonString());
        await _process.StandardInput.FlushAsync();
    }

    /// <summary>
    /// Lets go of the conversation so a terminal can continue it with <c>claude --resume</c>, and returns its session.
    /// The next question here starts from a copy of it, as two processes on one session can lose each other's
    /// messages.
    /// </summary>
    public string? HandOver()
    {
        if (!_isStarted)
        {
            return _copyOf;
        }

        Stop();
        (_copyOf, _session, _isStarted) = (_session, Guid.NewGuid().ToString(), false);
        return _copyOf;
    }

    /// <summary>Whether Claude Code keeps the session's transcript, so it can be resumed or copied.</summary>
    public static bool HasTranscript(string session)
    {
        var projects = Path.Combine(
            Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } configured
                ? configured
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"),
            "projects");
        return Guid.TryParse(session, out _)
            && Directory.Exists(projects)
            && Directory.EnumerateDirectories(projects).Any(project => File.Exists(Path.Combine(project, $"{session}.jsonl")));
    }

    public void Dispose() => Stop();

    // The process is let go of first, so its reader does not report it as stopped.
    private void Stop()
    {
        var process = _process;
        _process = null;
        if (process is { HasExited: false })
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }

        process?.Dispose();
    }

    /// <summary>Reads one line of the command line's stream-json output; null for lines the chat does not show.</summary>
    public static ChatEvent? Parse(string line)
    {
        JsonNode? message;
        try
        {
            message = JsonNode.Parse(line);
        }
        catch (JsonException)
        {
            return null;
        }

        var type = (string?)message?["type"];
        if (type == "stream_event")
        {
            var delta = message!["event"]?["delta"];
            return (string?)delta?["type"] == "text_delta" ? new ChatText((string?)delta["text"] ?? "") : null;
        }

        if (type == "assistant")
        {
            var content = message!["message"]?["content"] as JsonArray ?? [];
            return content.OfType<JsonObject>()
                .Where(block => (string?)block["type"] == "tool_use")
                .Select(block => new ChatToolUse((string?)block["name"] ?? "", Describe(block["input"])))
                .FirstOrDefault();
        }

        if (type == "result")
        {
            return new ChatTurnEnded((bool?)message!["is_error"] == true ? (string?)message["result"] ?? "Claude failed." : null);
        }

        return null;
    }

    /// <summary>
    /// The command line's arguments: a stream-json conversation on the model given, resuming the session, or starting
    /// it new or as a copy of another. It may only read, even when your own settings let Claude Code edit without
    /// asking.
    /// </summary>
    public static IReadOnlyList<string> Arguments(string? model, string session, bool resume, string? copyOf = null) =>
    [
        "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
        "--include-partial-messages", "--permission-mode", "default",
        "--disallowedTools", "Edit", "Write", "NotebookEdit", .. GitWrites,
        "--allowedTools", .. ReadOnlyTools,
        .. resume ? ["--resume", session]
            : copyOf is null ? ["--session-id", session]
            : new[] { "--resume", copyOf, "--fork-session", "--session-id", session },
        "--append-system-prompt", Instructions,
        .. model is null ? [] : new[] { "--model", model },
    ];

    // The part of a tool's input that says what it is looking at.
    private static string Describe(JsonNode? input) =>
        (string?)input?["file_path"] ?? (string?)input?["pattern"] ?? (string?)input?["command"] ?? "";

    private bool Start()
    {
        var startInfo = new ProcessStartInfo(executable ?? "claude")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // A transcript Claude Code has cleaned up, or one from another computer, cannot be copied.
        var copyOf = _copyOf is { } origin && HasTranscript(origin) ? origin : null;
        foreach (var argument in Arguments(model, _session, resume: _isStarted, copyOf))
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            _process = Process.Start(startInfo)!;
            _isStarted = true;
        }
        catch (Win32Exception)
        {
            Received?.Invoke(this, new ChatTurnEnded(
                "The Claude CLI was not found. Install it, sign in once with `claude` in a terminal, and ask again."));
            return false;
        }

        var process = _process;
        _ = Task.Run(() => ReadAnswersAsync(process));
        return true;
    }

    private async Task ReadAnswersAsync(Process process)
    {
        var errors = process.StandardError.ReadToEndAsync();
        while (await process.StandardOutput.ReadLineAsync() is { } line)
        {
            if (Parse(line) is { } chatEvent)
            {
                Received?.Invoke(this, chatEvent);
            }
        }

        await process.WaitForExitAsync();
        if (process == _process)
        {
            var error = (await errors).Trim();
            Received?.Invoke(this, new ChatTurnEnded($"The Claude CLI stopped ({process.ExitCode}). {error}".Trim()));
        }
    }
}
