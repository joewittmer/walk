using Walk.Core;

namespace Walk.Tests;

[Category("Unit")]
public class ClaudeChatTests
{
    [Test]
    public void Test_Parse_TextDelta_ReturnsTheText()
    {
        // Arrange
        const string line = """{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"The master "}}}""";

        // Act
        var chatEvent = ClaudeChat.Parse(line);

        // Assert
        Assert.That(chatEvent, Is.TypeOf<ChatText>().With.Property(nameof(ChatText.Text)).EqualTo("The master "));
    }

    [Test]
    public void Test_Parse_ToolUse_ReturnsToolAndFile()
    {
        // Arrange
        const string line = """{"type":"assistant","message":{"role":"assistant","content":[{"type":"tool_use","id":"t1","name":"Read","input":{"file_path":"C:\\repo\\FB_ClampingBeam.TcPOU"}}]}}""";

        // Act
        var chatEvent = ClaudeChat.Parse(line) as ChatToolUse;

        // Assert
        Assert.That((chatEvent?.Name, chatEvent?.Detail), Is.EqualTo(("Read", @"C:\repo\FB_ClampingBeam.TcPOU")));
    }

    [Test]
    public void Test_Parse_ResultOrError_EndsTheTurn()
    {
        // Arrange
        const string success = """{"type":"result","subtype":"success","is_error":false,"result":"Done."}""";
        const string failure = """{"type":"result","subtype":"success","is_error":true,"result":"Not logged in"}""";

        // Act
        var ended = ClaudeChat.Parse(success) as ChatTurnEnded;
        var failed = ClaudeChat.Parse(failure) as ChatTurnEnded;

        // Assert
        Assert.That(ended, Is.Not.Null);
        Assert.That(ended!.Error, Is.Null);
        Assert.That(failed?.Error, Is.EqualTo("Not logged in"));
    }

    [Test]
    public void Test_Parse_SystemTextOrBrokenLines_AreIgnored()
    {
        // Arrange
        string[] lines =
        [
            """{"type":"system","subtype":"init","session_id":"x"}""",
            """{"type":"assistant","message":{"content":[{"type":"text","text":"whole answer"}]}}""",
            """{"type":"stream_event","event":{"type":"message_start"}}""",
            "not json",
        ];

        // Act
        var events = lines.Select(ClaudeChat.Parse);

        // Assert
        Assert.That(events, Is.All.Null);
    }

    [Test]
    public void Test_Arguments_Model_AsksForIt()
    {
        // Act
        var arguments = ClaudeChat.Arguments("opus", Session, resume: false);

        // Assert
        Assert.That(arguments.TakeLast(2), Is.EqualTo(new[] { "--model", "opus" }));
        Assert.That(ClaudeChat.Arguments(null, Session, resume: false), Does.Not.Contain("--model"));
    }

    [Test]
    public void Test_Arguments_AnyQuestion_StaysReadOnly()
    {
        // Act
        var arguments = ClaudeChat.Arguments(null, Session, resume: false);

        // Assert
        Assert.That(ToolsAfter(arguments, "--disallowedTools"), Does.Contain("Edit").And.Contain("Write").And.Contain("Bash(git commit:*)"));
        Assert.That(ToolsAfter(arguments, "--allowedTools"), Does.Not.Contain("Edit").And.Not.Contain("Write"));
        Assert.That(ValueAfter(arguments, "--permission-mode"), Is.EqualTo("default"));
    }

    [Test]
    public void Test_Arguments_StartOrResume_KeepsOneSession()
    {
        // Act
        var started = ClaudeChat.Arguments(null, Session, resume: false);
        var resumed = ClaudeChat.Arguments(null, Session, resume: true);

        // Assert
        Assert.That(ValueAfter(started, "--session-id"), Is.EqualTo(Session));
        Assert.That(ValueAfter(resumed, "--resume"), Is.EqualTo(Session));
        Assert.That(resumed, Does.Not.Contain("--session-id"));
    }

    [Test]
    public void Test_Arguments_CopyOfAnotherSession_ForksItUnderItsOwnId()
    {
        // Act
        var arguments = ClaudeChat.Arguments(null, Session, resume: false, copyOf: Origin);

        // Assert
        Assert.That(ValueAfter(arguments, "--resume"), Is.EqualTo(Origin));
        Assert.That(ValueAfter(arguments, "--session-id"), Is.EqualTo(Session));
        Assert.That(arguments, Does.Contain("--fork-session"));
    }

    [Test]
    public void Test_HasTranscript_SavedOrMissingSession_FindsOnlyTheSaved()
    {
        // Arrange
        var config = Path.Combine(Path.GetTempPath(), $"walk-claude-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(config, "projects", "C--repo"));
        File.WriteAllText(Path.Combine(config, "projects", "C--repo", $"{Origin}.jsonl"), "");
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", config);

        // Act
        var found = (ClaudeChat.HasTranscript(Origin), ClaudeChat.HasTranscript(Session), ClaudeChat.HasTranscript("../x"));
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", null);
        Directory.Delete(config, true);

        // Assert
        Assert.That(found, Is.EqualTo((true, false, false)));
    }

    [Test]
    public void Test_HandOver_BeforeAnyQuestion_GivesTheSessionItWouldCopy()
    {
        // Arrange
        using var copy = new ClaudeChat(Path.GetTempPath(), copyOf: Origin);
        using var fresh = new ClaudeChat(Path.GetTempPath());

        // Act
        var handedOver = (copy.HandOver(), fresh.HandOver());

        // Assert
        Assert.That(handedOver, Is.EqualTo(((string?)Origin, (string?)null)));
    }

    private const string Origin = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

    private const string Session = "0f8fad5b-d9cb-469f-a165-70867728950e";

    private static string ValueAfter(IReadOnlyList<string> arguments, string option) =>
        arguments[arguments.ToList().IndexOf(option) + 1];

    private static IEnumerable<string> ToolsAfter(IReadOnlyList<string> arguments, string option) =>
        arguments.Skip(arguments.ToList().IndexOf(option) + 1).TakeWhile(argument => !argument.StartsWith("--", StringComparison.Ordinal));
}
