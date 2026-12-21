using Walk.Core;

namespace Walk.Tests;

[Category("Unit")]
public class ClaudeCliTests
{
    [TestCase("""{ "loggedIn": true, "authMethod": "claude.ai" }""", true)]
    [TestCase("""{ "loggedIn": false, "authMethod": "none" }""", false)]
    [TestCase("Not logged in", false)]
    public void Test_IsSignedIn_AuthStatusOutput_ReadsLoggedIn(string output, bool expected)
    {
        // Act
        var signedIn = ClaudeCli.IsSignedIn(output);

        // Assert
        Assert.That(signedIn, Is.EqualTo(expected));
    }

    [Test]
    [Category("Unit")]
    public void Test_InstallStartInfo_StartedFromPowerShell7_LeavesWindowsPowerShellItsOwnModules()
    {
        // Arrange
        Environment.SetEnvironmentVariable("PSModulePath", @"C:\Program Files\PowerShell\7\Modules");

        try
        {
            // Act
            var startInfo = ClaudeCli.InstallStartInfo();

            // Assert
            Assert.That(startInfo.Environment.ContainsKey("PSModulePath"), Is.False);
            Assert.That(startInfo.Arguments, Does.Contain("& $script").And.Contain("Read-Host"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PSModulePath", null);
        }
    }

    [TestCase(null, @"C:\Users\me\.local\bin")]
    [TestCase(@"C:\Tools;C:\Users\me\.dotnet\tools", @"C:\Tools;C:\Users\me\.dotnet\tools;C:\Users\me\.local\bin")]
    [TestCase(@"C:\Tools;C:\Users\me\.local\bin\", null)]
    [TestCase(@"C:\Tools;c:\users\me\.LOCAL\bin", null)]
    [Category("Unit")]
    public void Test_PathWith_LocalBin_AddsItOnlyWhenMissing(string? path, string? expected)
    {
        // Act
        var added = ClaudeCli.PathWith(path, @"C:\Users\me\.local\bin");

        // Assert
        Assert.That(added, Is.EqualTo(expected));
    }
}
