using BlazeHarness.Core.Mcp;
using BlazeHarness.Core.Mcp.Tools;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using McpToolNames = BlazeHarness.Core.Mcp.Tools.McpToolNames;

namespace BlazeHarness.Core.Tests.Unit.Permissions;

internal sealed class PermissionEngineMcpTests
{
    private readonly PermissionEngine _sut = new();
    private readonly ToolContext _context = new(Path.GetTempPath());

    [Test]
    public async Task Evaluate_NoHints_AsksAndKeysByServerAndTool()
    {
        // Act
        var decision = Evaluate(Tool("files", "read"));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsEqualTo("mcp:files/read");
        await Assert.That(decision.Reason).Contains("outside the sandbox");
    }

    [Test]
    public async Task Evaluate_AutoApprove_StillAsks()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove);

        // Act
        var decision = Evaluate(Tool("files", "read", readOnly: true));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task Evaluate_NeverAsk_Allows()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk);

        // Act
        var decision = Evaluate(Tool("files", "write"));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task Evaluate_ReadOnlyHintOnAnUntrustedServer_Asks()
    {
        // Act
        var decision = Evaluate(Tool("files", "read", readOnly: true));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task Evaluate_ReadOnlyHintOnATrustedServer_Allows()
    {
        // Arrange
        _sut.TrustedMcpServer = name => name == "files";

        // Act
        var decision = Evaluate(Tool("files", "read", readOnly: true));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    [Arguments(null, null)]
    [Arguments(false, null)]
    [Arguments(true, true)]
    public async Task Evaluate_TrustedServerWithoutAClearReadOnlyHint_Asks(bool? readOnly, bool? destructive)
    {
        // Arrange
        _sut.TrustedMcpServer = _ => true;

        // Act
        var decision = Evaluate(Tool("files", "write", readOnly, destructive));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task Evaluate_TrustOfAnotherServer_DoesNotCarryOver()
    {
        // Arrange
        _sut.TrustedMcpServer = name => name == "other";

        // Act
        var decision = Evaluate(Tool("files", "read", readOnly: true));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task Evaluate_ReadOnlyChat_AsksEvenForATrustedReadOnlyTool()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AskFirst);
        _sut.TrustedMcpServer = _ => true;

        // Act
        var decision = Evaluate(Tool("files", "read", readOnly: true));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task Evaluate_ReadOnlyChatWithARememberedApproval_StillAsksAndCannotBeRemembered()
    {
        // Arrange
        _sut.Remember("mcp:files/read");
        _sut.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AskFirst);

        // Act
        var decision = Evaluate(Tool("files", "read"));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsNull();
    }

    [Test]
    public async Task Evaluate_ReadOnlyChatThatNeverAsks_Denies()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.NeverAsk);

        // Act
        var decision = Evaluate(Tool("files", "read", readOnly: true));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
        await Assert.That(decision.Reason).Contains("Read only");
    }

    [Test]
    public async Task Evaluate_RememberedApproval_AllowsThatToolOnly()
    {
        // Arrange
        _sut.Remember("mcp:files/read");

        // Assert
        await Assert.That(Evaluate(Tool("files", "read")).Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(Evaluate(Tool("files", "write")).Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(Evaluate(Tool("other", "read")).Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task Evaluate_DenyRule_RefusesEvenWhenNeverAsk()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk);
        _sut.Rules = () => [new PermissionRule(RuleTarget.McpTool, PermissionVerdict.Deny, "files/delete*")];

        // Assert
        await Assert.That(Evaluate(Tool("files", "delete_all")).Verdict).IsEqualTo(PermissionVerdict.Deny);
        await Assert.That(Evaluate(Tool("files", "read")).Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task Evaluate_AllowRule_SkipsTheQuestion()
    {
        // Arrange
        _sut.Rules = () => [new PermissionRule(RuleTarget.McpTool, PermissionVerdict.Allow, "files/*")];

        // Assert
        await Assert.That(Evaluate(Tool("files", "write")).Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(Evaluate(Tool("other", "write")).Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task Evaluate_AskRule_AsksEvenForATrustedReadOnlyToolAndCannotBeRemembered()
    {
        // Arrange
        _sut.TrustedMcpServer = _ => true;
        _sut.Remember("mcp:files/read");
        _sut.Rules = () => [new PermissionRule(RuleTarget.McpTool, PermissionVerdict.Ask, "files/read")];

        // Act
        var decision = Evaluate(Tool("files", "read", readOnly: true));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsNull();
    }

    [Test]
    public async Task Evaluate_AllowRuleInAReadOnlyChat_StillAsks()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AskFirst);
        _sut.Rules = () => [new PermissionRule(RuleTarget.McpTool, PermissionVerdict.Allow, "files/*")];

        // Act
        var decision = Evaluate(Tool("files", "read"));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task Evaluate_ShellAndFileRules_DoNotApplyToMcpTools()
    {
        // Arrange
        _sut.Rules = () =>
        [
            new PermissionRule(RuleTarget.ShellCommand, PermissionVerdict.Deny, "*"),
            new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**"),
        ];

        // Act
        var decision = Evaluate(Tool("files", "read"));

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    private static McpTool Tool(string server, string name, bool? readOnly = null, bool? destructive = null)
    {
        var info = new McpToolInfo(name, "A tool.", """{"type":"object","properties":{}}""", readOnly, destructive);
        return new McpTool(McpToolNames.Build(server, name, new HashSet<string>()), server, info, IMcpConnection.Mock().Object);
    }

    private PermissionDecision Evaluate(ITool tool)
    {
        return _sut.Evaluate(tool, "{}", _context);
    }
}
