using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Sandbox;
using BlazeHarness.Core.Tests.Integration.Tools;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Core.Tools.Shell;
using BlazeHarness.Tests.Shared;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Integration.Permissions;

internal sealed class PermissionEngineTests : IDisposable
{
    /// <summary>
    /// The shared empty background job registry for permission checks.
    /// </summary>
    /// <remarks>Permission checks never start a job, so one registry for the whole class is enough.</remarks>
    private static readonly BackgroundShells NoJobs = new(TimeProvider.System);

    private readonly TempRoot _root = new();
    private readonly TempFolder _temp = new("bh-else-");
    private readonly PermissionEngine _sut = new();

    public PermissionEngineTests()
    {
        Directory.CreateDirectory(_temp.Root);
        File.WriteAllText(Path.Combine(_temp.Root, "note.txt"), "hi");
    }

    private static SandboxStatus Available { get; } = new(true, "test", "A test sandbox.");

    public void Dispose()
    {
        _root.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task Evaluate_ReadInsideTheFolder_Allows()
    {
        // Act
        var decision = Evaluate(new ReadFileTool(), new { path = "a.txt" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(decision.AllowOutside).IsFalse();
    }

    [Test]
    public async Task Evaluate_ToolWithoutPathsOrCommands_Allows()
    {
        // Arrange
        var attachments = new Core.Attachments.ChatAttachments(_root.Root);
        _sut.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AskFirst);

        // Act
        var decision = Evaluate(new ReadAttachmentTool(attachments), new { id = "x" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    [Arguments(AccessLevel.ReadOnly, ApprovalMode.AskFirst)]
    [Arguments(AccessLevel.ReadOnly, ApprovalMode.AutoApprove)]
    [Arguments(AccessLevel.ReadOnly, ApprovalMode.NeverAsk)]
    [Arguments(AccessLevel.WriteInFolder, ApprovalMode.AskFirst)]
    [Arguments(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove)]
    [Arguments(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk)]
    [Arguments(AccessLevel.Unrestricted, ApprovalMode.AskFirst)]
    [Arguments(AccessLevel.Unrestricted, ApprovalMode.AutoApprove)]
    [Arguments(AccessLevel.Unrestricted, ApprovalMode.NeverAsk)]
    public async Task Evaluate_UpdateTodos_AllowsAtEveryLevel(AccessLevel access, ApprovalMode approvals)
    {
        // Arrange
        _sut.Settings = new PermissionSettings(access, approvals);

        // Act
        var decision = Evaluate(new TodoTool(), new { items = new[] { new { text = "a", status = "pending" } } });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task Evaluate_UpdateTodosWithRules_IgnoresRulesThatMatchOtherTargets()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AskFirst);
        _sut.Rules = () =>
        [
            new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**"),
            new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Deny, "*"),
        ];

        // Act
        var decision = Evaluate(new TodoTool(), new { items = new[] { new { text = ".env", status = "pending" } } });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task Evaluate_ReadFileOutsideTheFolder_AsksAndKeysByThatFile()
    {
        // Act
        var decision = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "note.txt") });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.AllowOutside).IsTrue();
        await Assert.That(decision.GrantKey).IsEqualTo("file:" + Path.Combine(RootedPath.CanonicalRoot(_temp.Root), "note.txt"));
    }

    [Test]
    public async Task Evaluate_ReadFileOutsideAfterGrant_AllowsThatFileOnly()
    {
        // Arrange
        var first = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "note.txt") });
        _sut.Remember(first.GrantKey!);

        // Act
        var again = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "note.txt") });
        var sibling = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "other.txt") });

        // Assert
        await Assert.That(again).IsEqualTo(PermissionDecision.Allow with { AllowOutside = true });
        await Assert.That(sibling.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task Evaluate_ReadFolderOutside_AsksAndKeysByFolder()
    {
        // Act
        var decision = Evaluate(new ListFilesTool(), new { path = _temp.Root });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsEqualTo("dir:" + RootedPath.CanonicalRoot(_temp.Root));
    }

    [Test]
    public async Task Evaluate_ReadFolderOutsideAfterGrant_AllowsThatFolderOnly()
    {
        // Arrange
        var first = Evaluate(new ListFilesTool(), new { path = _temp.Root });
        _sut.Remember(first.GrantKey!);

        // Act
        var inside = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "other.txt") });
        var elsewhere = Evaluate(new ListFilesTool(), new { path = Path.GetTempPath() });

        // Assert
        await Assert.That(inside).IsEqualTo(PermissionDecision.Allow with { AllowOutside = true });
        await Assert.That(elsewhere.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    [Arguments(AccessLevel.Unrestricted, ApprovalMode.AskFirst)]
    [Arguments(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk)]
    public async Task Evaluate_ReadOutsideWhenSettingsAllowIt_Allows(AccessLevel access, ApprovalMode approvals)
    {
        // Arrange
        _sut.Settings = new PermissionSettings(access, approvals);

        // Act
        var decision = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "note.txt") });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(decision.AllowOutside).IsTrue();
    }

    [Test]
    public async Task Evaluate_WriteInsideAskFirst_AsksAndCanBeRemembered()
    {
        // Act
        var decision = Evaluate(new WriteFileTool(), new { path = "a.txt", content = "x" });
        _sut.Remember(decision.GrantKey!);
        var again = Evaluate(new WriteFileTool(), new { path = "b.txt", content = "x" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsEqualTo("tool:write_file");
        await Assert.That(again.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task Evaluate_WriteInsideAutoApprove_Allows()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove);

        // Act
        var decision = Evaluate(new WriteFileTool(), new { path = "a.txt", content = "x" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task Evaluate_WriteWhenReadOnly_Denies()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.NeverAsk);

        // Act
        var decision = Evaluate(new WriteFileTool(), new { path = "a.txt", content = "x" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
        await Assert.That(decision.Reason).Contains("Read only");
    }

    [Test]
    public async Task Evaluate_WriteOutsideBelowUnrestricted_Denies()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk);

        // Act
        var decision = Evaluate(new WriteFileTool(), new { path = Path.Combine(_temp.Root, "new.txt"), content = "x" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task Evaluate_WriteOutsideUnrestricted_AsksWithoutAGrantKey()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.AskFirst);

        // Act
        var decision = Evaluate(new WriteFileTool(), new { path = Path.Combine(_temp.Root, "new.txt"), content = "x" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsNull();
        await Assert.That(decision.AllowOutside).IsTrue();
    }

    [Test]
    public async Task Evaluate_WriteOutsideUnrestrictedNeverAsk_AllowsOutside()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk);

        // Act
        var decision = Evaluate(new WriteFileTool(), new { path = Path.Combine(_temp.Root, "new.txt"), content = "x" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(decision.AllowOutside).IsTrue();
    }

    [Test]
    public async Task Evaluate_ReadInAReadableFolder_AllowsWithoutAsking()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AskFirst);
        _sut.ReadableFolders = () => [_temp.Root];

        // Act
        var decision = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "note.txt") });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(decision.AllowOutside).IsTrue();
    }

    [Test]
    public async Task Evaluate_WriteInAReadableFolder_StillDenied()
    {
        // Arrange
        _sut.ReadableFolders = () => [_temp.Root];

        // Act
        var decision = Evaluate(new WriteFileTool(), new { path = Path.Combine(_temp.Root, "note.txt"), content = "x" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task Evaluate_ShellWithAReadableFolder_CarriesIt()
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.ReadableFolders = () => [_temp.Root];

        // Act
        var decision = Evaluate(NewShell(), new { command = "ls" });

        // Assert
        var folder = await Assert.That(decision.ShellReadFolders).HasSingleItem();
        await Assert.That(folder).IsEqualTo(RootedPath.CanonicalRoot(_temp.Root));
    }

    [Test]
    [Arguments(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk)]
    [Arguments(AccessLevel.Unrestricted, ApprovalMode.NeverAsk)]
    public async Task Evaluate_ProtectedPath_DeniesAtEveryLevel(AccessLevel access, ApprovalMode approvals)
    {
        // Arrange
        _sut.Settings = new PermissionSettings(access, approvals);
        _sut.Sensitive = () => new SensitivePaths([_temp.Root]);

        // Act
        var read = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "note.txt") });
        var write = Evaluate(new WriteFileTool(), new { path = Path.Combine(_temp.Root, "note.txt"), content = "x" });

        // Assert
        await Assert.That(read.Verdict).IsEqualTo(PermissionVerdict.Deny);
        await Assert.That(write.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Evaluate_SymlinkIntoProtectedFolder_Denies()
    {
        // Arrange
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "innocent"), _temp.Root);
        _sut.Sensitive = () => new SensitivePaths([_temp.Root]);

        // Act
        var decision = Evaluate(new ReadFileTool(), new { path = "innocent/note.txt" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Evaluate_SymlinkOutOfTheFolder_CountsAsOutside()
    {
        // Arrange
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "link"), _temp.Root);

        // Act
        var read = Evaluate(new ReadFileTool(), new { path = "link/note.txt" });
        var write = Evaluate(new WriteFileTool(), new { path = "link/new.txt", content = "x" });

        // Assert
        await Assert.That(read.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(write.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task Evaluate_DotDotEscape_CountsAsOutside()
    {
        // Arrange
        var escape = "../" + Path.GetFileName(_temp.Root) + "/note.txt";

        // Act
        var decision = Evaluate(new ReadFileTool(), new { path = escape });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    [Arguments(AccessLevel.ReadOnly)]
    [Arguments(AccessLevel.WriteInFolder)]
    public async Task Evaluate_ShellWithoutSandbox_DeniesAndExplainsWhy(AccessLevel access)
    {
        // Arrange
        _sut.Sandbox = SandboxStatus.Unavailable("Intel Macs are not supported.");
        _sut.Settings = new PermissionSettings(access, ApprovalMode.NeverAsk);

        // Act
        var decision = Evaluate(NewShell(), new { command = "ls" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
        await Assert.That(decision.Reason).Contains("Intel Macs are not supported.");
        await Assert.That(decision.Reason).Contains("Unrestricted");
    }

    [Test]
    [Arguments(AccessLevel.ReadOnly, ShellMode.ReadOnly)]
    [Arguments(AccessLevel.WriteInFolder, ShellMode.Writable)]
    public async Task Evaluate_ShellWithSandbox_RunsConfinedToTheAccessLevel(AccessLevel access, ShellMode expected)
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.Settings = new PermissionSettings(access, ApprovalMode.AutoApprove);

        // Act
        var decision = Evaluate(NewShell(), new { command = "ls" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(decision.Shell).IsEqualTo(expected);
    }

    [Test]
    public async Task Evaluate_ShellWithSandboxAskFirst_Asks()
    {
        // Arrange
        _sut.Sandbox = Available;

        // Act
        var decision = Evaluate(NewShell(), new { command = "ls" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsEqualTo("shell:ls");
        await Assert.That(decision.Shell).IsEqualTo(ShellMode.Writable);
    }

    [Test]
    [Arguments(ApprovalMode.AskFirst, PermissionVerdict.Ask)]
    [Arguments(ApprovalMode.AutoApprove, PermissionVerdict.Allow)]
    [Arguments(ApprovalMode.NeverAsk, PermissionVerdict.Allow)]
    public async Task Evaluate_ShellUnrestricted_FollowsTheApprovalModeWithoutASandbox(ApprovalMode approvals, PermissionVerdict expected)
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.Unrestricted, approvals);

        // Act
        var decision = Evaluate(NewShell(), new { command = "ls" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(expected);
        await Assert.That(decision.Shell).IsEqualTo(ShellMode.Unconfined);
    }

    [Test]
    public async Task Evaluate_ShellUnrestrictedWithARefusedFilePath_SaysRefusedFilesAreInReach()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.AskFirst);
        _sut.Rules = () => [new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**/.env")];

        // Act
        var decision = Evaluate(NewShell(), new { command = "ls" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.Reason).Contains("outside the sandbox");
        await Assert.That(decision.Reason).Contains("refuse");
    }

    [Test]
    public async Task Settings_BypassNotAllowed_ReadsAsTheSaferOptions()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk);
        _sut.BypassAllowed = () => false;

        // Act
        var settings = _sut.Settings;

        // Assert
        await Assert.That(settings).IsEqualTo(new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove));
    }

    [Test]
    public async Task Evaluate_UnrestrictedWhileBypassNotAllowed_StillGuardsPathsOutsideTheFolder()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk);
        _sut.BypassAllowed = () => false;

        // Act
        var decision = Evaluate(new WriteFileTool(), new { path = Path.Combine(_temp.Root, "new.txt"), content = "x" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task Evaluate_ShellAfterAnApprovedFolderRead_CarriesTheApprovedFolder()
    {
        // Arrange
        _sut.Sandbox = Available;
        var read = Evaluate(new ListFilesTool(), new { path = _temp.Root });
        _sut.Remember(read.GrantKey!);

        // Act
        var decision = Evaluate(NewShell(), new { command = "cat note.txt" });

        // Assert
        var folder = await Assert.That(decision.ShellReadFolders).HasSingleItem();
        await Assert.That(folder).IsEqualTo(RootedPath.CanonicalRoot(_temp.Root));
    }

    [Test]
    public async Task Evaluate_ShellAfterAnApprovedFileRead_CarriesNoFolder()
    {
        // Arrange
        _sut.Sandbox = Available;
        var read = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "note.txt") });
        _sut.Remember(read.GrantKey!);

        // Act
        var decision = Evaluate(NewShell(), new { command = "cat note.txt" });

        // Assert
        await Assert.That(decision.ShellReadFolders).IsEmpty();
    }

    [Test]
    public async Task Evaluate_ShellWithoutApprovedReads_CarriesNoFolders()
    {
        // Arrange
        _sut.Sandbox = Available;

        // Act
        var decision = Evaluate(NewShell(), new { command = "ls" });

        // Assert
        await Assert.That(decision.ShellReadFolders).IsEmpty();
    }

    [Test]
    public async Task Evaluate_ShellGrant_AllowsOnlyThatCommand()
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.Remember("shell:ls");

        // Act
        var same = Evaluate(NewShell(), new { command = "ls " });
        var other = Evaluate(NewShell(), new { command = "rm -rf x" });

        // Assert
        await Assert.That(same.Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(same.Shell).IsEqualTo(ShellMode.Writable);
        await Assert.That(other.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    [Arguments(ApprovalMode.AskFirst)]
    [Arguments(ApprovalMode.AutoApprove)]
    public async Task Evaluate_ForbiddenShellCommand_AsksUnderEveryApprovalModeThatAsks(ApprovalMode approvals)
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, approvals);

        // Act
        var decision = Evaluate(NewShell(), new { command = "echo ok && rm -rf build" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.Reason).Contains("every time");
        await Assert.That(decision.GrantKey).IsNull();
        await Assert.That(decision.Shell).IsEqualTo(ShellMode.Writable);
    }

    [Test]
    public async Task Evaluate_ForbiddenShellCommandNeverAsk_Denies()
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk);

        // Act
        var decision = Evaluate(NewShell(), new { command = "echo ok && rm -rf build" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
        await Assert.That(decision.Reason).Contains("never asks");
    }

    [Test]
    public async Task Evaluate_ForbiddenShellCommandWithAllowRule_StillAsks()
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.Rules = () => [new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Allow, "rm *")];

        // Act
        var decision = Evaluate(NewShell(), new { command = "rm -rf build" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsNull();
    }

    [Test]
    public async Task Evaluate_ForbiddenShellCommandWithGrantForSameText_StillAsks()
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.Remember("shell:rm -rf build");

        // Act
        var decision = Evaluate(NewShell(), new { command = "rm -rf build" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task Evaluate_ForbiddenShellCommandUnrestricted_FollowsTheApprovalMode()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk);

        // Act
        var decision = Evaluate(NewShell(), new { command = "rm -rf build" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(decision.Shell).IsEqualTo(ShellMode.Unconfined);
    }

    [Test]
    public async Task Evaluate_ForbiddenShellCommandWithEmptyList_Runs()
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.Forbidden = ForbiddenCommands.None;
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove);

        // Act
        var decision = Evaluate(NewShell(), new { command = "rm -rf build" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task Evaluate_MalformedArguments_DoesNotThrow()
    {
        // The tool parses the same text with the same parser and refuses it, so allowing here cannot run anything.
        // Act
        var decision = _sut.Evaluate(new ReadFileTool(), "{not json", _root.Context);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task Evaluate_RefuseRuleOnACommand_DeniesEvenWhenUnrestricted()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk);
        _sut.Rules = () => [new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Deny, "git push*")];

        // Act
        var decision = Evaluate(NewShell(), new { command = "git push origin main" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task Evaluate_AskRuleOnACommand_AsksUnderAutoApproveAndCannotBeRemembered()
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove);
        _sut.Rules = () => [new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Ask, "git push*")];

        // Act
        var decision = Evaluate(NewShell(), new { command = "git push" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsNull();
    }

    [Test]
    public async Task Evaluate_AskRuleOnACommandNeverAsk_Denies()
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk);
        _sut.Rules = () => [new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Ask, "git push*")];

        // Act
        var decision = Evaluate(NewShell(), new { command = "git push" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
        await Assert.That(decision.Reason).Contains("git push*");
        await Assert.That(decision.Reason).Contains("never asks");
    }

    [Test]
    public async Task Evaluate_AllowRuleOnACommand_SkipsTheQuestionButStaysSandboxed()
    {
        // Arrange
        _sut.Sandbox = Available;
        _sut.Rules = () => [new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Allow, "git status*")];

        // Act
        var decision = Evaluate(NewShell(), new { command = "git status" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(decision.Shell).IsEqualTo(ShellMode.Writable);
    }

    [Test]
    public async Task Evaluate_AllowRuleWithoutASandbox_StillDenies()
    {
        // Arrange
        _sut.Rules = () => [new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Allow, "*")];

        // Act
        var decision = Evaluate(NewShell(), new { command = "ls" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task Evaluate_AllowRuleOnAProtectedPath_StillDenies()
    {
        // Arrange
        _sut.Sensitive = () => new SensitivePaths([_temp.Root]);
        _sut.Rules = () => [new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Allow, "**")];

        // Act
        var decision = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "note.txt") });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task Evaluate_AllowRuleOnAFileOutsideTheFolder_SkipsTheQuestionToRead()
    {
        // Arrange
        _sut.Rules = () => [new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Allow, RootedPath.CanonicalRoot(_temp.Root).Replace('\\', '/') + "/**")];

        // Act
        var decision = Evaluate(new ReadFileTool(), new { path = Path.Combine(_temp.Root, "note.txt") });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(decision.AllowOutside).IsTrue();
    }

    [Test]
    public async Task Evaluate_RefuseRuleOnAFilePath_DeniesAReadInsideTheFolder()
    {
        // Arrange
        _sut.Rules = () => [new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "a.txt")];

        // Act
        var decision = Evaluate(new ReadFileTool(), new { path = "a.txt" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    [Arguments(AccessLevel.ReadOnly, ApprovalMode.AskFirst)]
    [Arguments(AccessLevel.ReadOnly, ApprovalMode.AutoApprove)]
    [Arguments(AccessLevel.ReadOnly, ApprovalMode.NeverAsk)]
    [Arguments(AccessLevel.WriteInFolder, ApprovalMode.AskFirst)]
    [Arguments(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove)]
    [Arguments(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk)]
    [Arguments(AccessLevel.Unrestricted, ApprovalMode.AskFirst)]
    [Arguments(AccessLevel.Unrestricted, ApprovalMode.AutoApprove)]
    [Arguments(AccessLevel.Unrestricted, ApprovalMode.NeverAsk)]
    public async Task Evaluate_AskUser_AllowsAtEveryLevel(AccessLevel access, ApprovalMode approvals)
    {
        // Arrange
        _sut.Settings = new PermissionSettings(access, approvals);
        _sut.Rules = () =>
        [
            new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**"),
            new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Deny, "*"),
        ];

        // Act
        var decision = Evaluate(new AskUserTool(), new { question = "Which?", options = "A,B" });

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    private static ShellTool NewShell()
    {
        return new(
        ShellInfo.DetectCurrent() ?? new ShellInfo("sh", "/bin/sh", IsPowerShell: false),
        new NoShellSandbox("none"),
        Path.GetTempPath(),
        NoJobs,
        TimeProvider.System);
    }

    private PermissionDecision Evaluate(ITool tool, object arguments)
    {
        return _sut.Evaluate(tool, JsonSerializer.Serialize(arguments), _root.Context);
    }
}
