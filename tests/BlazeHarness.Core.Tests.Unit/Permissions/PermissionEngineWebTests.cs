using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Web;

namespace BlazeHarness.Core.Tests.Unit.Permissions;

internal sealed class PermissionEngineWebTests
{
    private readonly PermissionEngine _sut = new();
    private readonly ToolContext _context = new(Path.GetTempPath());
    private readonly WebFetchTool _fetch = new(null!, "chat");

    [Test]
    public async Task Evaluate_Fetch_AsksAndKeysByHost()
    {
        // Act
        var decision = _sut.Evaluate(_fetch, """{"url":"https://example.com/a/b"}""", _context);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Ask);
        await Assert.That(decision.GrantKey).IsEqualTo("web:host:example.com");
    }

    [Test]
    public async Task Evaluate_FetchAfterRemember_Allows()
    {
        // Arrange
        _sut.Remember("web:host:example.com");

        // Act
        var decision = _sut.Evaluate(_fetch, """{"url":"https://example.com/other"}""", _context);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task Evaluate_Unrestricted_Allows()
    {
        // Arrange
        _sut.Settings = new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.AskFirst);

        // Act
        var decision = _sut.Evaluate(_fetch, """{"url":"https://example.com"}""", _context);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    public async Task Evaluate_DenyRuleForHost_Denies()
    {
        // Arrange
        _sut.Rules = () => [new PermissionRule(RuleTarget.WebHost, PermissionVerdict.Deny, "*.example.com")];

        // Act
        var decision = _sut.Evaluate(_fetch, """{"url":"https://docs.example.com"}""", _context);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    [Test]
    public async Task Evaluate_MalformedUrl_Allows()
    {
        // Act
        var decision = _sut.Evaluate(_fetch, """{"url":"file:///etc/passwd"}""", _context);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Allow);
    }

    [Test]
    [Arguments("Evil.com.")]
    [Arguments("EVIL.COM")]
    public async Task Evaluate_DenyRule_MatchesTrailingDotAndCase(string host)
    {
        // Arrange
        _sut.Rules = () => [new PermissionRule(RuleTarget.WebHost, PermissionVerdict.Deny, "Evil.com")];

        // Act
        var decision = _sut.Evaluate(_fetch, $$"""{"url":"https://{{host}}/x"}""", _context);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }
}
