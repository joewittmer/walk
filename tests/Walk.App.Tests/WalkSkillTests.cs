namespace Walk.App.Tests;

[Category("Unit")]
public class WalkSkillTests
{
    [TestCase(@"C:\Program Files\walk\walk.exe", true, "Start-Process -FilePath \"C:\\Program Files\\walk\\walk.exe\"")]
    [TestCase("/Applications/walk.app/Contents/MacOS/walk", false, "open -n -a \"/Applications/walk.app\" --args \"<repository folder>\"")]
    [TestCase("/Users/me/walk/bin/walk", false, "\"/Users/me/walk/bin/walk\" \"<repository folder>\" > /dev/null 2>&1 &")]
    public void Test_OpenCommand_WhereWalkIs_StartsItWithoutWaiting(string walk, bool isWindows, string expected)
    {
        // Act
        var command = WalkSkill.OpenCommand(walk, isWindows);

        // Assert
        Assert.That(command, Does.Contain(expected));
    }

    [Test]
    public void Test_Content_Walkthrough_HasClaudeCodeFillInTheSession()
    {
        // Act
        var content = new WalkSkill(Path.GetTempPath()).Content;

        // Assert
        Assert.That(content, Does.Contain("\"session\": \"${CLAUDE_SESSION_ID}\""));
    }
}
