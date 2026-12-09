using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;

namespace BlazeHarness.Core.Tests.Unit.Permissions;

internal sealed class PermissionEngineSendToChatTests
{
    private const string Arguments = """{"chat":"chat:abc","message":"hello"}""";

    private static readonly SendToChatResolution DefaultResolution = new(new SendToChatPlan("abc", "Story 2", "/work", SameScope: true, "hello"));

    private readonly PermissionEngine _sut = new();
    private readonly ToolContext _context = new(Path.GetTempPath());

    [Test]
    public async Task Evaluate_SameFolderAskFirst_AsksAndKeysByChat()
    {
        // Act
        var decision = Evaluate();

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsEqualTo("chat:abc");
        await Assert.That(decision.Reason).Contains("Story 2");
        await Assert.That(decision.Reason).DoesNotContain("hello");
    }

    [Test]
    public async Task Evaluate_NewChatAskFirst_AsksWithoutAGrantKey()
    {
        // Arrange
        var resolution = new SendToChatResolution(new SendToChatPlan(null, null, "/work", SameScope: true, "hello"));

        // Act
        var decision = Evaluate(resolution);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsNull();
    }

    [Test]
    public async Task Evaluate_RememberedApproval_Allows()
    {
        // Arrange
        _sut.Remember("chat:abc");

        // Act
        var decision = Evaluate();

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    [Arguments(ApprovalMode.AutoApprove)]
    [Arguments(ApprovalMode.NeverAsk)]
    public async Task Evaluate_SameFolderWithoutAsking_Allows(ApprovalMode approvals)
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, approvals);

        // Act
        var decision = Evaluate();

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    [Arguments(AccessLevel.WriteInFolder, ApprovalMode.AskFirst)]
    [Arguments(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove)]
    [Arguments(AccessLevel.Unrestricted, ApprovalMode.AutoApprove)]
    public async Task Evaluate_OtherFolder_AsksEveryTimeEvenWithARememberedApproval(AccessLevel access, ApprovalMode approvals)
    {
        // Arrange
        var resolution = new SendToChatResolution(new SendToChatPlan("abc", "Story 2", "/other", SameScope: false, "hello"));
        _sut.Remember("chat:abc");
        _sut.Settings = new PermissionSettings(access, approvals);

        // Act
        var decision = Evaluate(resolution);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.Sticky).IsTrue();
        await Assert.That(decision.GrantKey).IsNull();
    }

    [Test]
    [Arguments(AccessLevel.WriteInFolder)]
    [Arguments(AccessLevel.Unrestricted)]
    public async Task Evaluate_OtherFolderThatNeverAsks_Denies(AccessLevel access)
    {
        // Arrange
        var resolution = new SendToChatResolution(new SendToChatPlan("abc", "Story 2", "/other", SameScope: false, "hello"));
        _sut.Settings = new PermissionSettings(access, ApprovalMode.NeverAsk);

        // Act
        var decision = Evaluate(resolution);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task Evaluate_ReadOnlyChat_AsksEveryTime()
    {
        // Arrange
        _sut.Remember("chat:abc");
        _sut.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AutoApprove);

        // Act
        var decision = Evaluate();

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.Sticky).IsTrue();
    }

    [Test]
    public async Task Evaluate_ReadOnlyChatThatNeverAsks_Denies()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.NeverAsk);

        // Act
        var decision = Evaluate();

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task Evaluate_NoChatToSendTo_DeniesWithTheError()
    {
        // Arrange
        var resolution = new SendToChatResolution(null, "No chat has that title.");

        // Act
        var decision = Evaluate(resolution);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
        await Assert.That(decision.Reason).IsEqualTo("No chat has that title.");
    }

    [Test]
    public async Task Evaluate_AllowRulesOfEveryKind_DoNotSkipTheQuestion()
    {
        // Arrange
        _sut.Rules = () =>
        [
            new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Allow, "*"),
            new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Allow, "*"),
            new PermissionRule(RuleTarget.McpTool, PermissionVerdict.Allow, "*"),
            new PermissionRule(RuleTarget.WebHost, PermissionVerdict.Allow, "*"),
            new PermissionRule(RuleTarget.McpTool, PermissionVerdict.Allow, "send_to_chat"),
        ];
        var resolution = new SendToChatResolution(new SendToChatPlan("abc", "Story 2", "/other", SameScope: false, "hello"));

        // Act
        var decision = Evaluate(resolution);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.Sticky).IsTrue();
    }

    private PermissionDecision Evaluate(SendToChatResolution? resolution = null)
    {
        return _sut.Evaluate(new SendToChatTool((_, _, _) => resolution ?? DefaultResolution, (_, _) => Task.FromResult(ToolResult.Ok("sent"))), Arguments, _context);
    }
}
