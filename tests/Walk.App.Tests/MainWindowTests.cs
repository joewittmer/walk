using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using TextMateSharp.Grammars;
using Walk.App;
using Walk.Core;

[assembly: AvaloniaTestApplication(typeof(Walk.App.Tests.HeadlessApp))]

namespace Walk.App.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<WalkApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

[Category("Integration")]
public class MainWindowTests
{
    private const string ConveyorPath = "PlcProgram/Conveyor/FB_Conveyor.TcPOU";

    private const string ClaudeConfigVariable = "CLAUDE_CONFIG_DIR";

    private static readonly RawInputModifiers CommandKey = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private string _root = "";

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "walk-app-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        Environment.SetEnvironmentVariable(AppSettings.PathVariable, _root + "-settings.json");
        Environment.SetEnvironmentVariable(RepositoryData.FolderVariable, _root + "-data");
        Git("init", "--quiet", "--initial-branch=main");
        Git("config", "user.name", "test");
        Git("config", "user.email", "test@example.invalid");
        WriteFile(ConveyorPath, ReadFixture("FB_Conveyor.before.TcPOU"));
        Git("add", ".");
        Git("commit", "--quiet", "-m", "before");
        WriteFile(ConveyorPath, ReadFixture("FB_Conveyor.after.TcPOU"));
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(ClaudeCli.ExecutableVariable, null);
        Environment.SetEnvironmentVariable(ClaudeConfigVariable, null);
        Environment.SetEnvironmentVariable(AppSettings.PathVariable, null);
        Environment.SetEnvironmentVariable(RepositoryData.FolderVariable, null);
        File.Delete(_root + "-settings.json");
        if (Directory.Exists(_root + "-data"))
        {
            Directory.Delete(_root + "-data", true);
        }

        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, true);
        if (Directory.Exists(_root + "-claude"))
        {
            Directory.Delete(_root + "-claude", true);
        }

        if (Directory.Exists(_root + "-plain"))
        {
            Directory.Delete(_root + "-plain", true);
        }
    }

    [AvaloniaTest]
    public async Task Test_LoadAsync_BranchOrDetachedCommit_ShowsItInTheStatusBar()
    {
        // Arrange
        Git("checkout", "--quiet", "-b", "feature/jw/review");
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();

        // Act
        await window.LoadAsync();
        var onBranch = window.Branch.Text;
        Git("checkout", "--quiet", "--detach");
        await window.LoadAsync();
        var detached = window.Branch.Text;

        // Assert
        Assert.That(onBranch, Is.EqualTo("feature/jw/review"));
        Assert.That(detached, Does.Match("^[0-9a-f]{7,}$"));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_LoadAsync_BranchWithACommitAndCleanup_ShowsTheCommittedChangesAsDone()
    {
        // Arrange
        Git("checkout", "--quiet", "-b", "feature/jw/review");
        Git("add", ".");
        Git("commit", "--quiet", "-m", "add ramp");
        WriteFile(ConveyorPath, ReadFixture("FB_Conveyor.after.TcPOU").Replace("_speed + 0.05", "_speed + 0.1"));
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();

        // Act
        await window.LoadAsync();

        // Assert
        Assert.That(window.Branch.Text, Is.EqualTo("feature/jw/review · 1 commit since main"));
        var file = window.Changes.Items.Cast<TreeViewItem>().Single();
        Assert.That(MarkOf(UnitItem(file, "Method UpdateSpeed")), Is.EqualTo("committed on the branch"));
        Assert.That(MarkOf(UnitItem(file, "Method Ramp")), Is.Null);
        window.Changes.SelectedItem = file;
        Dispatcher.UIThread.RunJobs();
        var approvals = window.Compare.Blocks.Select(window.Compare.ApprovalOfBlock).Distinct().ToList();
        Assert.That(approvals, Is.EquivalentTo(new Approval?[] { Approval.Committed, Approval.None }));
        SavePreview(window, "walk-branch.png");
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_LoadAsync_ModifiedPou_ListsUnitsAndShowsTheSelectedMethod()
    {
        // Arrange
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();

        // Act
        await window.LoadAsync();
        var file = window.Changes.Items.Cast<TreeViewItem>().Single();
        window.Changes.SelectedItem = file.Items[1];
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.That(file.Items, Has.Count.EqualTo(7));
        var rows = window.Compare.Rows;
        Assert.That(rows.Select(row => row.NewText).Take(3), Is.EqualTo(new[] { "POU FB_Conveyor (PlcProgram/Conveyor)", "Method FB_Conveyor.UpdateSpeed", "Body" }));
        var changed = rows.Where(row => row.IsChange).Select(row => (row.Kind, row.OldText.Trim(), row.NewText.Trim()));
        Assert.That(changed, Is.EqualTo(new[]
        {
            (CompareRowKind.Changed, "_speed := requestedSpeed;", "_targetSpeed := requestedSpeed;"),
            (CompareRowKind.Inserted, "", "Ramp();"),
        }));
        SavePreview(window, "walk-unit.png");
        window.Changes.SelectedItem = file;
        Dispatcher.UIThread.RunJobs();
        SavePreview(window, "walk-file.png");
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_IgnoreWhitespace_FormattingOnlyMethod_ShowsNoChanges()
    {
        // Arrange
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        var file = window.Changes.Items.Cast<TreeViewItem>().Single();
        window.Changes.SelectedItem = file.Items[5];
        Dispatcher.UIThread.RunJobs();
        var changesBefore = window.Compare.Rows.Count(row => row.IsChange);

        // Act
        window.CreateSettingsWindow(new WalkSkill(_root + "-skills")).IgnoreWhitespace.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.That(changesBefore, Is.GreaterThan(0));
        Assert.That(window.Compare.Rows.Where(row => row.IsChange), Is.Empty);
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_ArrowClicked_CallThatNeedsANewMethod_ApprovesBothAndSuggestsTheMessage()
    {
        // Arrange
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        var file = window.Changes.Items.Cast<TreeViewItem>().Single();
        window.Changes.SelectedItem = UnitItem(file, "Method UpdateSpeed");
        Dispatcher.UIThread.RunJobs();
        var block = window.Compare.Blocks[0];
        var before = window.Compare.ApprovalOfBlock(block);

        // Act
        window.Compare.ClickArrow(block);
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.That(before, Is.EqualTo(Approval.None));
        Assert.That(window.Compare.ApprovalOfBlock(block), Is.EqualTo(Approval.Fully));
        Assert.That(MarkOf(UnitItem(file, "Method UpdateSpeed")), Is.EqualTo("approved"));
        Assert.That(MarkOf(UnitItem(file, "Method Ramp")), Is.EqualTo("approved"));
        Assert.That(MarkOf(file), Is.EqualTo("partly approved"));
        Assert.That(window.Commit.Content, Is.EqualTo("Commit 1 approved"));
        Assert.That(window.Message.Text, Is.EqualTo("add fb_conveyor.ramp and update fb_conveyor.updatespeed"));
        Assert.That(window.Commit.IsEnabled, Is.True);
        SavePreview(window, "walk-approve.png");
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_ApproveShown_SelectedFileTwice_ApprovesAllThenTakesItBack()
    {
        // Arrange
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        var file = window.Changes.Items.Cast<TreeViewItem>().Single();

        // Act
        window.ApproveShown.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var afterFirst = (MarkOf(file), window.ApproveShown.Content);
        window.ApproveShown.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        // Assert
        Assert.That(afterFirst, Is.EqualTo(("approved", (object)"Unapprove all")));
        Assert.That(MarkOf(file), Is.Null);
        Assert.That(window.ApproveShown.Content, Is.EqualTo("Approve all"));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_CommitAsync_ApprovedMethod_CommitsItAndListsTheRest()
    {
        // Arrange
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        var file = window.Changes.Items.Cast<TreeViewItem>().Single();
        window.Changes.SelectedItem = UnitItem(file, "Method ResetFaults");
        Dispatcher.UIThread.RunJobs();
        window.ApproveShown.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.Message.Text = "rename clear faults";
        Dispatcher.UIThread.RunJobs();

        // Act
        await window.CommitAsync();

        // Assert
        Assert.That(GitOutput("log", "-1", "--format=%s"), Is.EqualTo("rename clear faults\n"));
        file = window.Changes.Items.Cast<TreeViewItem>().Single();
        Assert.That(file.Items, Has.Count.EqualTo(6));
        Assert.That(window.Status.Text, Does.Contain("committed").And.Contain("rename clear faults"));
        Assert.That(window.Message.Text, Is.Empty);
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_CommitAsync_UntilTheChangesAreReadAgain_LocksTheMessageAndButton()
    {
        // Arrange
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        var file = window.Changes.Items.Cast<TreeViewItem>().Single();
        window.Changes.SelectedItem = UnitItem(file, "Method ResetFaults");
        Dispatcher.UIThread.RunJobs();
        window.ApproveShown.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.Message.Text = "rename clear faults";
        Dispatcher.UIThread.RunJobs();

        // Act
        var committing = window.CommitAsync();
        var lockedWhileCommitting = (Message: !window.Message.IsEffectivelyEnabled, Commit: !window.Commit.IsEffectivelyEnabled);
        await committing;

        // Assert
        Assert.That(lockedWhileCommitting, Is.EqualTo((true, true)));
        Assert.That(window.Message.IsEffectivelyEnabled, Is.True);
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_StepSelected_Walkthrough_ShowsItsMethodExplanationAndChatContext()
    {
        // Arrange
        var walkthroughPath = Path.Combine(_root, "walkthrough.json");
        File.WriteAllText(walkthroughPath, """
            {
              "title": "Conveyor ramp",
              "overview": "Why the conveyor ramps.",
              "chapters": [
                { "title": "Ramp", "steps": [
                  { "id": "s01", "title": "Ramp the speed", "explain": "`UpdateSpeed` now **ramps** through `Ramp`.",
                    "check": "- The ramp ends at the target.", "select": [ { "file": "FB_Conveyor.TcPOU", "new": [[49, 50]] } ] }
                ] }
              ]
            }
            """);
        var window = new MainWindow(new CompareRequest(_root, walkthroughPath), null);
        window.Show();
        await window.LoadAsync();
        var chapter = window.Steps.Items.Cast<TreeViewItem>().Single();

        // Act
        window.Steps.SelectedItem = chapter.Items[0];
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.That(window.Tabs.SelectedIndex, Is.Zero);
        Assert.That(window.Compare.Rows.Select(row => row.NewText).Take(2), Is.EqualTo(new[] { "POU FB_Conveyor (PlcProgram/Conveyor)", "Method FB_Conveyor.UpdateSpeed" }));
        Assert.That(window.Compare.Rows.Where(row => row.IsChange).Select(row => row.NewText.Trim()), Does.Contain("Ramp();"));
        Assert.That(window.Message.Text, Is.EqualTo("ramp the speed"));
        var context = window.Chat.Context!();
        Assert.That(context, Does.Contain("step 1: Ramp the speed").And.Contain("+_targetSpeed := requestedSpeed;").And.Contain("The ramp ends at the target."));
        SavePreview(window, "walk-step.png");
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_StepSelected_UncommittedOnTopOfBranchCommits_ShowsItAgainstTheLastCommit()
    {
        // Arrange
        WriteFile("changelog.md", "# Log\n\n## Released\n");
        WriteFile("Kept.txt", "kept\n");
        Git("add", ".");
        Git("commit", "--quiet", "-m", "base");
        Git("checkout", "--quiet", "-b", "feature/jw/cleanup");
        WriteFile("changelog.md", "# Log\n\n## 0.2\n- first\n- second\n\n## Released\n");
        File.Delete(Path.Combine(_root, "Kept.txt"));
        Git("add", ".");
        Git("commit", "--quiet", "-m", "branch work");
        WriteFile("Kept.txt", "kept\n");
        WriteFile("changelog.md", "# Log\n\n## 0.2\n- first, reworded\n- second\n- third\n\n## Released\n");
        var walkthroughPath = Path.Combine(_root + "-data", "walkthrough.json");
        Directory.CreateDirectory(Path.GetDirectoryName(walkthroughPath)!);
        File.WriteAllText(walkthroughPath, """
            {
              "title": "Cleanup",
              "overview": "Restore a file and reword the log.",
              "chapters": [
                { "title": "Cleanup", "steps": [
                  { "id": "s01", "title": "Restore the kept file", "explain": "It comes back.",
                    "select": [ { "file": "Kept.txt" }, { "file": "changelog.md", "old": [[4, 4]], "new": [[4, 4]] } ] },
                  { "id": "s02", "title": "Log the third change", "explain": "A new bullet.",
                    "select": [ { "file": "changelog.md", "new": [[6, 6]] } ] }
                ] }
              ]
            }
            """);
        var window = new MainWindow(new CompareRequest(_root, walkthroughPath), null);
        window.Show();
        await window.LoadAsync();
        var chapter = window.Steps.Items.Cast<TreeViewItem>().Single();

        // Act
        window.Steps.SelectedItem = chapter.Items[0];
        Dispatcher.UIThread.RunJobs();

        // Assert
        var changed = window.Compare.Rows.Where(row => row.IsChange).Select(row => row.NewText.Trim()).ToList();
        Assert.That(changed, Is.EquivalentTo(new[] { "kept", "- first, reworded", "- third" }));
        var approvals = window.Compare.Blocks.Select(window.Compare.ApprovalOfBlock).ToList();
        Assert.That(approvals, Is.EquivalentTo(new Approval?[] { Approval.None, Approval.None, null }), "the third bullet is the next step's");
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_StepSelected_AlreadyCommitted_SuggestsWhatTheNewChangesUpdate()
    {
        // Arrange
        var walkthroughPath = RepositoryData.WalkthroughFor(_root);
        Directory.CreateDirectory(Path.GetDirectoryName(walkthroughPath)!);
        File.WriteAllText(walkthroughPath, """
            {
              "title": "Conveyor ramp",
              "overview": "Why the conveyor ramps.",
              "chapters": [
                { "title": "Ramp", "steps": [
                  { "id": "s01", "title": "Ramp the speed", "explain": "Ramps.", "select": [ { "file": "FB_Conveyor.TcPOU", "new": [[49, 50]] } ] }
                ] }
              ]
            }
            """);
        WalkthroughProgress.Load(RepositoryData.ProgressFor(_root), walkthroughPath).AddCommit("s01", "abc1234");
        var window = new MainWindow(new CompareRequest(_root, walkthroughPath), null);
        window.Show();
        await window.LoadAsync();
        window.Steps.SelectedItem = window.Steps.Items.Cast<TreeViewItem>().Single().Items[0];
        Dispatcher.UIThread.RunJobs();

        // Act
        window.ApproveShown.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.That(window.Message.Text, Is.EqualTo("add fb_conveyor.ramp and update fb_conveyor.updatespeed"));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_CommitAsync_ApprovedStepOfTheRepositorysWalkthrough_MarksItCommittedAndMovesToTheNext()
    {
        // Arrange
        var walkthroughPath = RepositoryData.WalkthroughFor(_root);
        Directory.CreateDirectory(Path.GetDirectoryName(walkthroughPath)!);
        File.WriteAllText(walkthroughPath, """
            {
              "title": "Conveyor ramp",
              "overview": "Why the conveyor ramps.",
              "chapters": [
                { "title": "Ramp", "steps": [
                  { "id": "s01", "title": "Ramp the speed", "explain": "Ramps.", "select": [ { "file": "FB_Conveyor.TcPOU", "new": [[49, 50]] } ] },
                  { "id": "s02", "title": "Everything else", "explain": "The rest.", "select": [ { "file": "FB_Conveyor.TcPOU" } ] }
                ] }
              ]
            }
            """);
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        var first = window.Steps.Items.Cast<TreeViewItem>().Single().Items.Cast<TreeViewItem>().First();
        window.Steps.SelectedItem = first;
        Dispatcher.UIThread.RunJobs();
        Assert.That(StepStatus(first), Is.EqualTo(Approval.None));
        window.ApproveShown.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.That(StepStatus(first), Is.EqualTo(Approval.Fully));
        Assert.That(StepDot(first), Is.EqualTo("#ffd6a032"), "amber while it waits to be committed");
        Assert.That(StepCount(first), Is.EqualTo("1 change"));

        // Act
        await window.CommitAsync();

        // Assert
        var steps = window.Steps.Items.Cast<TreeViewItem>().Single().Items.Cast<TreeViewItem>().ToList();
        Assert.That(GitOutput("log", "-1", "--format=%s"), Is.EqualTo("ramp the speed\n"));
        Assert.That(window.Steps.SelectedItem, Is.SameAs(steps[1]));
        Assert.That(StepStatus(steps[0]), Is.EqualTo(Approval.Fully));
        Assert.That(StepDot(steps[0]), Is.EqualTo("#ff2e8c46"), "green once committed");
        Assert.That(((StackPanel)steps[0].Header!).Children.OfType<TextBlock>().Last().Text, Does.StartWith("committed "));
        Assert.That(StepStatus(steps[1]), Is.EqualTo(Approval.None));
        Assert.That(Directory.Exists(Path.Combine(_root, ".git", "walk")), Is.False);
        var progress = File.ReadAllText(RepositoryData.ProgressFor(_root));
        Assert.That(progress, Does.Contain("\"s01\"").And.Contain(GitOutput("rev-parse", "--short", "HEAD").Trim()));
        SavePreview(window, "walk-steps.png");
        window.Close();
        var reopened = new MainWindow(new CompareRequest(_root), null);
        reopened.Show();
        await reopened.LoadAsync();
        var reopenedSteps = reopened.Steps.Items.Cast<TreeViewItem>().Single().Items.Cast<TreeViewItem>().ToList();
        Assert.That(reopened.Steps.SelectedItem, Is.SameAs(reopenedSteps[1]));
        reopened.Close();
    }

    [AvaloniaTest]
    public async Task Test_ApproveShown_StepSharingAMethodWithAnother_ApprovesOnlyItsOwnChange()
    {
        // Arrange
        var walkthroughPath = RepositoryData.WalkthroughFor(_root);
        Directory.CreateDirectory(Path.GetDirectoryName(walkthroughPath)!);
        File.WriteAllText(walkthroughPath, """
            {
              "title": "Faults",
              "overview": "Faults.",
              "chapters": [
                { "title": "Faults", "steps": [
                  { "id": "s01", "title": "Rename ClearFaults", "explain": "Renames.", "select": [ { "file": "FB_Conveyor.TcPOU", "new": [[66, 67]] } ] },
                  { "id": "s02", "title": "Return TRUE", "explain": "Returns.", "select": [ { "file": "FB_Conveyor.TcPOU", "new": [[71, 71]] } ] }
                ] }
              ]
            }
            """);
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        var steps = window.Steps.Items.Cast<TreeViewItem>().Single().Items.Cast<TreeViewItem>().ToList();
        window.Steps.SelectedItem = steps[0];
        Dispatcher.UIThread.RunJobs();

        // Act
        window.ApproveShown.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        // Assert
        var arrows = window.Compare.Blocks.Select(window.Compare.ApprovalOfBlock).ToList();
        Assert.That(arrows, Has.Count.GreaterThan(1));
        Assert.That(arrows.Where(approval => approval is not null), Is.EqualTo(new Approval?[] { Approval.Fully }));
        Assert.That((StepCount(steps[0]), StepCount(steps[1])), Is.EqualTo(("1 change", "1 change")));
        Assert.That((StepStatus(steps[0]), StepStatus(steps[1])), Is.EqualTo((Approval.Fully, Approval.None)));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_CommitAsync_FileOfAStepFromChanges_CreditsTheStepAndSelectsTheNextFile()
    {
        // Arrange
        File.WriteAllText(Path.Combine(_root, "A_notes.txt"), "notes\n");
        File.WriteAllText(Path.Combine(_root, "M_notes.txt"), "notes\n");
        File.WriteAllText(Path.Combine(_root, "Z_notes.txt"), "notes\n");
        GitOutput("add", "A_notes.txt", "M_notes.txt", "Z_notes.txt");
        GitOutput("commit", "-m", "notes");
        File.WriteAllText(Path.Combine(_root, "A_notes.txt"), "more notes\n");
        File.WriteAllText(Path.Combine(_root, "M_notes.txt"), "more notes\n");
        File.WriteAllText(Path.Combine(_root, "Z_notes.txt"), "more notes\n");
        var walkthroughPath = RepositoryData.WalkthroughFor(_root);
        Directory.CreateDirectory(Path.GetDirectoryName(walkthroughPath)!);
        File.WriteAllText(walkthroughPath, """
            {
              "title": "Notes",
              "overview": "Notes.",
              "chapters": [
                { "title": "Notes", "steps": [
                  { "id": "s01", "title": "Notes", "explain": "Notes.", "select": [ { "file": "M_notes.txt" } ] },
                  { "id": "s02", "title": "Conveyor", "explain": "Conveyor.", "select": [ { "file": "FB_Conveyor.TcPOU" } ] }
                ] }
              ]
            }
            """);
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        window.Tabs.SelectedIndex = 1;
        var before = window.Changes.Items.Cast<TreeViewItem>().Select(NameOf).ToList();
        var index = before.IndexOf("M_notes.txt");
        window.Changes.SelectedItem = window.Changes.Items[index];
        Dispatcher.UIThread.RunJobs();
        window.ApproveShown.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        // Act
        await window.CommitAsync();

        // Assert
        var steps = window.Steps.Items.Cast<TreeViewItem>().Single().Items.Cast<TreeViewItem>().ToList();
        Assert.That(GitOutput("log", "-1", "--format=%s"), Is.EqualTo("update m_notes.txt\n"));
        Assert.That(StepStatus(steps[0]), Is.EqualTo(Approval.Fully));
        Assert.That(StepStatus(steps[1]), Is.EqualTo(Approval.None));
        var files = window.Changes.Items.Cast<TreeViewItem>().ToList();
        Assert.That(index, Is.GreaterThan(0));
        Assert.That(files.Select(NameOf), Is.EqualTo(before.Where(name => name != "M_notes.txt")));
        Assert.That(window.Changes.SelectedItem, Is.SameAs(files[index]));
        window.Close();
    }

    private static string? NameOf(TreeViewItem file) =>
        ((StackPanel)file.Header!).Children.OfType<TextBlock>().ElementAt(1).Text;

    private static string? StepCount(TreeViewItem step) =>
        ((StackPanel)step.Header!).Children.OfType<TextBlock>().ElementAt(2).Text;

    private static Approval StepStatus(TreeViewItem step) => (Approval)((StackPanel)step.Header!).Children.OfType<Border>().Single().Tag!;

    private static string? StepDot(TreeViewItem step) => ((StackPanel)step.Header!).Children.OfType<Border>().Single().Background?.ToString();

    [AvaloniaTest]
    public async Task Test_CheckAsync_NoClaudeCode_OffersToInstallIt()
    {
        // Arrange
        Environment.SetEnvironmentVariable(ClaudeCli.ExecutableVariable, Path.Combine(_root, "missing", "claude.exe"));
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();

        // Act
        await window.Chat.CheckAsync();

        // Assert
        Assert.That(window.Chat.Readiness, Is.EqualTo(ClaudeReadiness.NotInstalled));
        Assert.That(window.Chat.Setup.IsVisible, Is.True);
        Assert.That(window.Chat.Setup.GetLogicalDescendants().OfType<Button>().Select(button => button.Content),
            Is.EqualTo(new[] { "Set up…", "Check again" }));
        Assert.That(window.Chat.Question.IsEnabled, Is.False);
        SavePreview(window, "walk-setup.png");
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_AskAsync_SignedInClaudeCode_ShowsTheQuestionAndTheAnswer()
    {
        // Arrange
        WriteFakeClaude(
            """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"Read","input":{"file_path":"FB_Conveyor.TcPOU"}}]}}""",
            """{"type":"stream_event","event":{"delta":{"type":"text_delta","text":"**UpdateSpeed** no longer jumps: it sets `_targetSpeed`, and `Ramp` moves `_speed` toward it every cycle.\n\n- The ramp stops at the target.\n- A stop still sets the speed at once."}}}""");
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        await window.Chat.CheckAsync();
        window.Changes.SelectedItem = UnitItem(window.Changes.Items.Cast<TreeViewItem>().Single(), "Method UpdateSpeed");
        Dispatcher.UIThread.RunJobs();

        // Act
        window.Chat.Question.Text = "Why does the speed ramp now?";
        await window.Chat.AskAsync();
        IReadOnlyList<string?> MessageText() => window.Chat.Messages.GetLogicalDescendants().OfType<SelectableTextBlock>()
            .Select(block => block.Inlines?.Count > 0 ? string.Concat(block.Inlines.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text)) : block.Text)
            .ToList();
        for (var wait = 0; wait < 100 && MessageText().Count < 4; wait++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }

        // Assert
        Assert.That(window.Chat.Readiness, Is.EqualTo(ClaudeReadiness.Ready));
        Assert.That(window.Chat.Setup.IsVisible, Is.False);
        var text = MessageText();
        Assert.That(text, Is.EqualTo(new[]
        {
            "Why does the speed ramp now?",
            "UpdateSpeed no longer jumps: it sets _targetSpeed, and Ramp moves _speed toward it every cycle.",
            "The ramp stops at the target.",
            "A stop still sets the speed at once.",
        }));
        HandoffButtons(window).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100);
        Dispatcher.UIThread.RunJobs();
        var copied = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(TopLevel.GetTopLevel(window)!.Clipboard!);
        Assert.That(copied, Does.StartWith("Handoff from a walk review.")
            .And.Contain("FB_Conveyor")
            .And.Contain("Question: Why does the speed ramp now?")
            .And.Contain("Claude's answer:\n**UpdateSpeed** no longer jumps")
            .And.Not.Contain("[walk context]"));
        SavePreview(window, "walk-chat.png");
        window.Compare.DiffLayout = DiffLayout.Unified;
        Dispatcher.UIThread.RunJobs();
        Assert.That(AppSettings.Load(window.Settings.FilePath).Layout, Is.EqualTo(DiffLayout.Unified));
        SavePreview(window, "walk-unified.png");
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_ContinueInTerminal_WalkthroughSession_ChatCopiesItThenHandsItsOwnOver()
    {
        // Arrange
        const string walkSession = "7c9e6679-7425-40de-944b-e07fc1f90ae7";
        Environment.SetEnvironmentVariable(ClaudeConfigVariable, Path.Combine(_root + "-claude", "config"));
        SaveTranscript(walkSession);
        var walkthroughPath = RepositoryData.WalkthroughFor(_root);
        Directory.CreateDirectory(Path.GetDirectoryName(walkthroughPath)!);
        File.WriteAllText(walkthroughPath, $$"""
            { "title": "Conveyor ramp", "overview": "Why the conveyor ramps.", "session": "{{walkSession}}",
              "chapters": [ { "title": "Ramp", "steps": [
                { "id": "s01", "title": "Ramp the speed", "explain": "Ramps.", "select": [ { "file": "FB_Conveyor.TcPOU" } ] } ] } ] }
            """);
        WriteFakeClaude("""{"type":"stream_event","event":{"delta":{"type":"text_delta","text":"It ramps."}}}""");
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        await window.Chat.CheckAsync();

        // Act
        await AskAndWaitAsync(window, "Why does it ramp?");
        window.Chat.ContinueInTerminal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100);
        Dispatcher.UIThread.RunJobs();
        var copied = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(TopLevel.GetTopLevel(window)!.Clipboard!);
        var chatSession = ValueAfter(StartedArguments()[0], "--session-id");
        SaveTranscript(chatSession);
        await AskAndWaitAsync(window, "And when it stops?");

        // Assert
        var (first, second) = (StartedArguments()[0], StartedArguments()[1]);
        Assert.That((ValueAfter(first, "--resume"), first.Contains("--fork-session")), Is.EqualTo((walkSession, true)));
        var root = (await GitRepository.OpenAsync(_root, CancellationToken.None)).Root;
        Assert.That(copied, Is.EqualTo(ChatPane.ResumeCommand(root, chatSession)));
        Assert.That((ValueAfter(second, "--resume"), second.Contains("--fork-session")), Is.EqualTo((chatSession, true)));
        Assert.That(ValueAfter(second, "--session-id"), Is.Not.EqualTo(chatSession));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_SettingsWindow_FontSizeModelAndContext_SavesAndApplies()
    {
        // Arrange
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        var settings = window.CreateSettingsWindow(new WalkSkill(_root + "-skills"));
        settings.Show();

        // Act
        settings.CodeFontSize.Value = 15;
        settings.Model.SelectedIndex = 1;
        settings.ContextLines.SelectedIndex = 0;
        settings.TextFontSize.Value = 12;

        // Assert
        Assert.That((window.Compare.CodeFontSize, window.Compare.ContextLines), Is.EqualTo((15.0, 1)));
        Assert.That(TextElement.GetFontSize(window.Chat), Is.EqualTo(12.0));
        var saved = AppSettings.Load(window.Settings.FilePath);
        Assert.That((saved.CodeFontSize, saved.Model, saved.TextFontSize), Is.EqualTo((15.0, "opus", 12.0)));
        SavePreview(settings, "walk-settings.png");
        settings.Close();
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_SettingsWindow_LightTheme_ColorsTheCodeAtOnceAndSavesIt()
    {
        // Arrange
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        var settings = window.CreateSettingsWindow(new WalkSkill(_root + "-skills"));
        settings.Show();

        try
        {
            // Act
            settings.Themes.SelectedIndex = CodeHighlighting.Themes.ToList().FindIndex(theme => theme.Theme == ThemeName.LightPlus);

            // Assert
            Assert.That((CodeHighlighting.IsLight, CodeHighlighting.CodeBackground.ToString()), Is.EqualTo((true, "White")));
            Assert.That(AppSettings.Load(window.Settings.FilePath).Theme, Is.EqualTo(ThemeName.LightPlus));
            SavePreview(window, "walk-light-code.png");
        }
        finally
        {
            CodeHighlighting.Use(ThemeName.DarkPlus, isXaeStructuredText: true);
            settings.Close();
            window.Close();
        }
    }

    [AvaloniaTest]
    public async Task Test_CollapseExplanation_Clicked_FoldsItAwayAndRemembersIt()
    {
        // Arrange
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();

        // Act
        window.CollapseExplanation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.That(window.Explanation.IsVisible, Is.False);
        Assert.That(AppSettings.Load(window.Settings.FilePath).IsExplanationCollapsed, Is.True);
        SavePreview(window, "walk-folded.png");
        window.CollapseExplanation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That(window.Explanation.IsVisible, Is.True);
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_SetupWindow_NoClaudeCliAndNoSkill_ShowsAtStartAndInstallsTheSkill()
    {
        // Arrange
        Environment.SetEnvironmentVariable(ClaudeCli.ExecutableVariable, Path.Combine(_root, "missing", "claude.exe"));
        var settings = AppSettings.Load(AppSettings.DefaultPath);
        var skill = new WalkSkill(_root + "-skills");
        var isNeeded = await SetupWindow.IsNeededAsync(settings, skill);
        var setup = new SetupWindow(settings, skill);
        setup.Show();
        await setup.CheckClaudeAsync();

        // Act
        setup.SkillInstall.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        // Assert
        Assert.That(isNeeded, Is.True);
        Assert.That(setup.ClaudeAction.Content, Is.EqualTo("Install Claude CLI"));
        Assert.That(skill.State, Is.EqualTo(SkillState.Installed));
        Assert.That(File.ReadAllText(skill.FilePath), Does.Contain("name: walk").And.Contain(Environment.ProcessPath!));
        Assert.That((setup.SkillInstall.IsVisible, setup.SkillRemove.IsVisible), Is.EqualTo((false, true)));
        Assert.That(setup.Done.Content, Is.EqualTo("Later"));
        SavePreview(setup, "walk-setup-window.png");

        setup.SkillRemove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That(skill.State, Is.EqualTo(SkillState.NotInstalled));
        Assert.That(Directory.Exists(Path.Combine(_root + "-skills", "walk")), Is.False);
        setup.Close();
    }

    // A stand-in for the Claude CLI that logs its arguments up to the system prompt, one per line after a line
    // "-p" for each start, and answers each message with the JSON lines given.
    private void WriteFakeClaude(params string[] answer)
    {
        var folder = _root + "-claude";
        Directory.CreateDirectory(folder);
        string claude;
        string[] script;
        if (OperatingSystem.IsWindows())
        {
            claude = Path.Combine(folder, "claude.cmd");
            script =
            [
                "@echo off",
                "if \"%~1\"==\"auth\" goto auth",
                ":argument",
                "if \"%~1\"==\"--append-system-prompt\" goto answer",
                "echo %~1>>\"%~dp0arguments.txt\"",
                "shift /1",
                "goto argument",
                ":answer",
                .. answer.Select(line => $"echo {line}"),
                "echo {\"type\":\"result\",\"is_error\":false,\"result\":\"done\"}",
                "ping -n 60 127.0.0.1 >nul",
                "exit /b 0",
                ":auth",
                "echo {\"loggedIn\": true}",
            ];
        }
        else
        {
            claude = Path.Combine(folder, "claude");
            script =
            [
                "#!/bin/sh",
                "if [ \"$1\" = auth ]; then echo '{\"loggedIn\": true}'; exit 0; fi",
                "while [ $# -gt 0 ] && [ \"$1\" != --append-system-prompt ]; do",
                "    printf '%s\\n' \"$1\" >> \"$(dirname \"$0\")/arguments.txt\"",
                "    shift",
                "done",
                .. answer.Select(line => $"printf '%s\\n' '{line}'"),
                "echo '{\"type\":\"result\",\"is_error\":false,\"result\":\"done\"}'",
                "sleep 60",
            ];
        }

        File.WriteAllLines(claude, script);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(claude, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Environment.SetEnvironmentVariable(ClaudeCli.ExecutableVariable, claude);
    }

    private List<List<string>> StartedArguments()
    {
        var starts = new List<List<string>>();
        foreach (var line in File.ReadAllLines(Path.Combine(_root + "-claude", "arguments.txt")))
        {
            if (line == "-p")
            {
                starts.Add([]);
            }

            starts[^1].Add(line);
        }

        return starts;
    }

    private static string ValueAfter(List<string> arguments, string option) => arguments[arguments.IndexOf(option) + 1];

    private void SaveTranscript(string session)
    {
        var project = Path.Combine(_root + "-claude", "config", "projects", "repository");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, $"{session}.jsonl"), "");
    }

    private static List<Button> HandoffButtons(MainWindow window) => window.Chat.Messages.GetLogicalDescendants()
        .OfType<Button>()
        .Where(button => Equals(button.Content, "Copy as handoff"))
        .ToList();

    // Each answer ends with its own Copy as handoff.
    private static async Task AskAndWaitAsync(MainWindow window, string question)
    {
        var answers = HandoffButtons(window).Count + 1;
        window.Chat.Question.Text = question;
        await window.Chat.AskAsync();
        for (var wait = 0; wait < 100 && HandoffButtons(window).Count < answers; wait++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static TreeViewItem UnitItem(TreeViewItem file, string text) => file.Items.Cast<TreeViewItem>()
        .Single(item => ((StackPanel)item.Header!).Children.OfType<TextBlock>().Any(block => block.Text == text));

    private static object? MarkOf(TreeViewItem item) =>
        ToolTip.GetTip(((StackPanel)item.Header!).Children.OfType<Avalonia.Controls.Shapes.Path>().Single());

    // Set WALK_UI_PREVIEW to a folder to save what the window draws.
    private static void SavePreview(Window window, string fileName)
    {
        if (Environment.GetEnvironmentVariable("WALK_UI_PREVIEW") is not { Length: > 0 } folder)
        {
            return;
        }

        using var frame = window.CaptureRenderedFrame();
        frame!.Save(Path.Combine(folder, fileName));
    }

    [AvaloniaTest]
    public async Task Test_LoadAsync_FolderOutsideARepository_AsksToOpenOneWithoutAnError()
    {
        // Arrange
        var folder = Directory.CreateDirectory(_root + "-plain").FullName;
        var window = new MainWindow(new CompareRequest(folder), null);
        window.Show();

        // Act
        await window.LoadAsync();

        // Assert
        Assert.That(window.Status.Text, Is.EqualTo("Open a repository with File > Open Folder…"));
        Assert.That(window.Changes.Items, Is.Empty);
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_LoadAsync_WalkthroughSavedAfterWalkOpened_ShowsItsSteps()
    {
        // Arrange
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        var walkthroughPath = RepositoryData.WalkthroughFor(_root);
        bool ShowsSteps() => window.Steps.Items.Cast<TreeViewItem>().Any(chapter => chapter.Items.Cast<TreeViewItem>().Any(step => step.Tag is WalkthroughStep));
        var showedSteps = ShowsSteps();

        // Act
        File.WriteAllText(walkthroughPath, """
            {
              "title": "Conveyor ramp",
              "overview": "Why the conveyor ramps.",
              "chapters": [
                { "title": "Ramp", "steps": [
                  { "id": "s01", "title": "Ramp the speed", "explain": "Ramps.", "select": [ { "file": "FB_Conveyor.TcPOU", "new": [[49, 50]] } ] }
                ] }
              ]
            }
            """);
        for (var wait = 0; wait < 50 && !ShowsSteps(); wait++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }

        // Assert
        Assert.That(showedSteps, Is.False);
        Assert.That(ShowsSteps(), Is.True);
        Assert.That(window.Tabs.SelectedIndex, Is.EqualTo(0));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_EditRequested_LineOfAMethod_OpensItsBodyOnThatLine()
    {
        // Arrange
        var window = await ShowConveyorAsync();

        // Act
        EditLine(window, "_speed + 0.05", 5);

        // Assert
        var editor = window.PartEditor;
        Assert.That((editor.IsVisible, window.Compare.IsVisible), Is.EqualTo((true, false)));
        Assert.That(editor.Title, Is.EqualTo("Method FB_Conveyor.Ramp · Body"));
        var caretLine = editor.Editor.Document.GetLineByNumber(editor.Editor.TextArea.Caret.Line);
        Assert.That(editor.Editor.Document.GetText(caretLine), Does.Contain("_speed + 0.05"));
        Assert.That(editor.ChangedLines, Is.Not.Empty);
        SavePreview(window, "walk-edit.png");
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_DoubleClick_LineOfTheNewSide_OpensTheEditor()
    {
        // Arrange
        var window = await ShowConveyorAsync();
        var view = window.Compare.NewEditor;
        var document = view.Document;
        var line = document.Lines.First(line => document.GetText(line).Contains("_speed + 0.05", StringComparison.Ordinal));
        view.ScrollToLine(line.LineNumber);
        Dispatcher.UIThread.RunJobs();
        var textView = view.TextArea.TextView;
        var inView = textView.GetVisualPosition(new TextViewPosition(line.LineNumber, 5), VisualYPosition.LineMiddle) - textView.ScrollOffset;
        var point = textView.TranslatePoint(inView, window)!.Value;

        // Act
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.That(window.PartEditor.Title, Is.EqualTo("Method FB_Conveyor.Ramp · Body"));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_PartEditor_ChangedMethodSideBySide_ShowsTheOldSideAndMarksTheChanges()
    {
        // Arrange
        var window = await ShowConveyorAsync();

        SavePreview(window, "walk-diff-pencils.png");

        // Act
        EditLine(window, "_targetSpeed := requestedSpeed", 1);

        // Assert
        var editor = window.PartEditor;
        SavePreview(window, "walk-edit-side-by-side.png");
        Assert.That((editor.ShowsBase, editor.Base.Text.Contains("_speed := requestedSpeed", StringComparison.Ordinal)), Is.EqualTo((true, true)));
        Assert.That(editor.ChangedLines.Values, Is.EquivalentTo(new[] { RowKind.Changed, RowKind.Inserted }));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_PartEditor_NextChangeThenRevert_StepsToTheChangeAndRestoresTheOldText()
    {
        // Arrange
        var window = await ShowConveyorAsync();
        EditLine(window, "_targetSpeed := requestedSpeed", 1);
        var editor = window.PartEditor;
        editor.Editor.TextArea.Caret.Line = 1;

        // Act
        editor.NextChange();
        var changeLine = editor.Editor.Document.GetText(editor.Editor.Document.GetLineByNumber(editor.Editor.TextArea.Caret.Line));
        editor.Revert();

        // Assert
        Assert.That(changeLine, Does.Contain("_targetSpeed"));
        Assert.That((editor.Editor.Text, editor.HasUnsavedChanges), Is.EqualTo((editor.Base.Text, true)));
        editor.Editor.Undo();
        Assert.That(editor.Editor.Text, Does.Contain("Ramp();"));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_EditAtCaretAndPartTitle_OpenTheEditorOnThatPart()
    {
        // Arrange
        var window = await ShowConveyorAsync();
        var view = window.Compare.NewEditor;
        var lines = view.Document.Lines.Select(line => view.Document.GetText(line)).ToList();
        view.TextArea.Caret.Line = lines.FindIndex(line => line.Contains("_targetSpeed := requestedSpeed", StringComparison.Ordinal)) + 1;

        // Act
        window.Compare.EditAtCaret();
        var atCaret = window.PartEditor.Title;
        PressKey(window, Key.Escape, RawInputModifiers.None);
        var rampTitle = lines.FindLastIndex(lines.FindIndex(line => line.Contains("_speed + 0.05", StringComparison.Ordinal)), line => line == " Body");
        window.Compare.EditPartTitledAt(rampTitle);
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.That(atCaret, Is.EqualTo("Method FB_Conveyor.UpdateSpeed · Body"));
        Assert.That((window.PartEditor.Title, window.PartEditor.Editor.TextArea.Caret.Line), Is.EqualTo(("Method FB_Conveyor.Ramp · Body", 1)));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_PartEditor_TypeUndoRedoAndSave_WritesTheFileAndKeepsTheHistory()
    {
        // Arrange
        var window = await ShowConveyorAsync();
        EditLine(window, "_speed + 0.05", 1);
        var editor = window.PartEditor.Editor;
        var start = editor.Document.GetLineByNumber(editor.TextArea.Caret.Line).Offset;

        // Act
        editor.Document.Insert(start, "    _ramps := _ramps + 1;\n    _lastRamp := _speed;\n");
        editor.Undo();
        var undone = editor.Text;
        editor.Redo();
        PressKey(window, Key.S, CommandKey);
        await window.LoadAsync();

        // Assert
        Assert.That(undone, Does.Not.Contain("_ramps"));
        Assert.That(File.ReadAllText(Path.Combine(_root, ConveyorPath)), Does.Contain("    _ramps := _ramps + 1;\r\n    _lastRamp := _speed;\r\n"));
        Assert.That(window.PartEditor.HasUnsavedChanges, Is.False);
        Assert.That(editor.CanUndo, Is.True);
        PressKey(window, Key.Escape, RawInputModifiers.None);
        Assert.That(window.Compare.IsVisible, Is.True);
        Assert.That(window.Compare.Rows.Select(row => row.NewText), Does.Contain("    _lastRamp := _speed;"));
        window.Close();
    }

    [AvaloniaTest]
    public async Task Test_PartEditor_CloseWithUnsavedChanges_AsksAndDiscardsOnDontSave()
    {
        // Arrange
        var window = await ShowConveyorAsync();
        EditLine(window, "_speed + 0.05", 1);
        var before = File.ReadAllText(Path.Combine(_root, ConveyorPath));
        window.PartEditor.Editor.Document.Insert(0, "(* draft *)\n");

        // Act
        PressKey(window, Key.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var dialog = window.OwnedWindows.OfType<ChoiceDialog>().Single();
        var stillOpen = window.PartEditor.IsVisible;
        dialog.Buttons.Single(button => (string?)button.Content == "Don't Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        // Assert
        Assert.That(stillOpen, Is.True);
        Assert.That((window.PartEditor.IsVisible, window.Compare.IsVisible), Is.EqualTo((false, true)));
        Assert.That(File.ReadAllText(Path.Combine(_root, ConveyorPath)), Is.EqualTo(before));
        window.Close();
    }

    private async Task<MainWindow> ShowConveyorAsync()
    {
        var window = new MainWindow(new CompareRequest(_root), null);
        window.Show();
        await window.LoadAsync();
        window.Changes.SelectedItem = window.Changes.Items.Cast<TreeViewItem>().Single();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    // Asks to edit the first line of the diff's new side that holds the text.
    private static void EditLine(MainWindow window, string text, int column)
    {
        var document = window.Compare.NewEditor.Document;
        window.Compare.RequestEdit(document.Lines.ToList().FindIndex(line => document.GetText(line).Contains(text, StringComparison.Ordinal)), column);
        Dispatcher.UIThread.RunJobs();
    }

    private static void PressKey(Window window, Key key, RawInputModifiers modifiers)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static string ReadFixture(string fileName) =>
        File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", fileName));

    private void WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void Git(params string[] arguments) => GitOutput(arguments);

    private string GitOutput(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.That(process.ExitCode, Is.Zero, error);
        return output;
    }
}
