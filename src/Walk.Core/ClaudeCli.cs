using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Walk.Core;

public enum ClaudeReadiness
{
    NotInstalled,
    SignedOut,
    Ready,
}

/// <summary>
/// Finds the Claude Code command line, checks that it is signed in, and starts its installer or sign-in in a window of
/// their own, so someone without it can set it up from walk.
/// </summary>
public static class ClaudeCli
{
    public const string ExecutableVariable = "WALK_CLAUDE";

    /// <summary>Anthropic's install command, as typed in PowerShell on Windows or in Terminal on macOS.</summary>
    public static readonly string InstallCommand = OperatingSystem.IsWindows()
        ? "irm https://claude.ai/install.ps1 | iex"
        : "curl -fsSL https://claude.ai/install.sh | bash";

    /// <summary>Where Windows' commands are typed, and macOS'.</summary>
    public static readonly string Terminal = OperatingSystem.IsWindows() ? "PowerShell" : "Terminal";

    // The native installer puts claude here and adds it to PATH, which a running app does not see until restarted.
    // An app opened from macOS' Finder never sees the PATH of a shell.
    private static readonly string InstalledPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".local",
        "bin",
        OperatingSystem.IsWindows() ? "claude.exe" : "claude");

    /// <summary>
    /// The claude executable: WALK_CLAUDE, else the one chosen in walk's settings, else claude on PATH, else
    /// where the installer puts it.
    /// </summary>
    public static string? Find(string? chosen = null)
    {
        if ((Environment.GetEnvironmentVariable(ExecutableVariable) ?? chosen) is { Length: > 0 } configured)
        {
            return File.Exists(configured) ? configured : null;
        }

        var onPath = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(folder => new[] { "claude.exe", "claude.cmd", "claude" }.Select(name => Path.Combine(folder, name)))
            .FirstOrDefault(File.Exists);
        return onPath ?? (File.Exists(InstalledPath) ? InstalledPath : null);
    }

    /// <summary>
    /// Puts the folder the installer puts claude.exe in on the user's PATH, which the installer only suggests, so
    /// claude works in any new terminal and Claude Code finds it. Returns whether it was added.
    /// </summary>
    public static bool AddToUserPath()
    {
        var folder = Path.GetDirectoryName(InstalledPath)!;
        if (!OperatingSystem.IsWindows() || !File.Exists(InstalledPath))
        {
            return false;
        }

        // Read and written as stored, so entries such as %USERPROFILE%\bin keep their variables.
        using var environment = Registry.CurrentUser.CreateSubKey("Environment");
        var stored = environment.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        if (PathWith(stored, folder) is not { } path)
        {
            return false;
        }

        var kind = stored is null ? RegistryValueKind.ExpandString : environment.GetValueKind("Path");
        environment.SetValue("Path", path, kind);
        SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "Environment", 0x0002, 1000, out _);
        return true;
    }

    /// <summary>The PATH with the folder added at the end, or null when it is there already.</summary>
    public static string? PathWith(string? path, string folder)
    {
        var entries = (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        return entries.Any(entry => string.Equals(
            Environment.ExpandEnvironmentVariables(entry).TrimEnd('\\'),
            folder.TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase))
            ? null
            : string.Join(';', [.. entries, folder]);
    }

    // Tells running programs, such as Explorer, that the environment changed, so terminals opened from now on see it.
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr window, uint message, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    public static async Task<ClaudeReadiness> CheckAsync(string? chosen = null, CancellationToken cancellationToken = default)
    {
        if (Find(chosen) is not { } executable)
        {
            return ClaudeReadiness.NotInstalled;
        }

        var startInfo = new ProcessStartInfo(executable)
        {
            ArgumentList = { "auth", "status", "--json" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        try
        {
            using var process = Process.Start(startInfo)!;
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return IsSignedIn(output) ? ClaudeReadiness.Ready : ClaudeReadiness.SignedOut;
        }
        catch (Win32Exception)
        {
            return ClaudeReadiness.NotInstalled;
        }
    }

    /// <summary>Reads the output of <c>claude auth status --json</c>.</summary>
    public static bool IsSignedIn(string statusJson)
    {
        try
        {
            return (bool?)JsonNode.Parse(statusJson)?["loggedIn"] == true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Runs Anthropic's installer in a window of its own, which waits for Enter so its result can be read, and
    /// returns once it is closed.
    /// </summary>
    public static async Task InstallAsync()
    {
        if (OperatingSystem.IsWindows())
        {
            using var install = Process.Start(InstallStartInfo())!;
            await install.WaitForExitAsync();
            return;
        }

        await RunInTerminalAsync(
            "echo 'Downloading the Claude CLI. This can take a few minutes; please wait.'\n"
            + $"{InstallCommand}\n"
            + "read -p 'Press Enter to close'");
    }

    /// <summary>
    /// The installer in a PowerShell window. The script is saved and run as a file: piped into Invoke-Expression,
    /// its exit and its stop-on-error setting would close the window before anyone could read why the install failed.
    /// Windows PowerShell started from PowerShell 7 inherits PowerShell 7's module folders and then misses
    /// cmdlets such as Get-FileHash, which the installer needs. Without the variable it finds its own.
    /// </summary>
    public static ProcessStartInfo InstallStartInfo()
    {
        var startInfo = new ProcessStartInfo("powershell.exe")
        {
            // The installer downloads about 300 MB without a word, so the window first says to wait.
            Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \""
                + "Write-Host 'Downloading the Claude CLI, about 300 MB. This can take a few minutes; please wait.' -ForegroundColor Cyan; "
                + "$script = Join-Path $env:TEMP 'claude-install.ps1'; "
                + "Invoke-RestMethod https://claude.ai/install.ps1 | Set-Content -Path $script -Encoding UTF8; "
                + "try { & $script } catch { Write-Host $_ -ForegroundColor Red }; "
                + "Read-Host 'Press Enter to close'\"",
            UseShellExecute = false,
        };
        startInfo.Environment.Remove("PSModulePath");
        return startInfo;
    }

    public static async Task SignOutAsync(string executable)
    {
        using var process = Process.Start(new ProcessStartInfo(executable)
        {
            ArgumentList = { "auth", "logout" },
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        await process.WaitForExitAsync();
    }

    /// <summary>Signs in from a console window of its own, which opens the browser and ends once signed in.</summary>
    public static async Task SignInAsync(string executable)
    {
        if (OperatingSystem.IsWindows())
        {
            using var signIn = Process.Start(new ProcessStartInfo(executable) { Arguments = "auth login", UseShellExecute = true })!;
            await signIn.WaitForExitAsync();
            return;
        }

        await RunInTerminalAsync($"'{executable.Replace("'", "'\\''")}' auth login");
    }

    /// <summary>
    /// macOS runs a .command file in a Terminal window. Terminal stays open after the script, so the script leaves
    /// a file once it is done, and that is what is waited for.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static async Task RunInTerminalAsync(string commands)
    {
        var folder = Directory.CreateTempSubdirectory("walk-").FullName;
        var (script, done) = (Path.Combine(folder, "claude.command"), Path.Combine(folder, "done"));
        await File.WriteAllTextAsync(script, $"#!/bin/bash\n{commands}\ntouch '{done}'\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        using var open = Process.Start(new ProcessStartInfo("open", [script]))!;
        while (!File.Exists(done))
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        Directory.Delete(folder, true);
    }
}
