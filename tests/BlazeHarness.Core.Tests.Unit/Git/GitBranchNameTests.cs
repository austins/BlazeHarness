using BlazeHarness.Core.Git;

namespace BlazeHarness.Core.Tests.Unit.Git;

internal sealed class GitBranchNameTests
{
    [Test]
    [Arguments("main")]
    [Arguments("feature/login-page")]
    [Arguments("v1.2")]
    public async Task IsValid_GoodName_IsTrue(string name)
    {
        await Assert.That(GitBranchName.IsValid(name)).IsTrue();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("@")]
    [Arguments("-f")]
    [Arguments("a..b")]
    [Arguments("a b")]
    [Arguments("a~1")]
    [Arguments("a:b")]
    [Arguments("a\\b")]
    [Arguments("a@{1}")]
    [Arguments("a/")]
    [Arguments("a.")]
    [Arguments("a//b")]
    [Arguments("a/.b")]
    [Arguments("a.lock")]
    public async Task IsValid_BadName_IsFalse(string? name)
    {
        await Assert.That(GitBranchName.IsValid(name)).IsFalse();
    }

    [Test]
    [Arguments("Fix the Login page!", "fix-the-login-page")]
    [Arguments("  ---  ", "chat-1")]
    [Arguments(null, "chat-1")]
    [Arguments("Ünïcode only ✓", "n-code-only")]
    [Arguments("a very long title that goes on and on past the limit", "a-very-long-title-that-goes-on-and-on")]
    public async Task Suggest_Text_ReturnsBranchName(string? text, string expected)
    {
        // Act
        var name = GitBranchName.Suggest(text, "chat-1");

        // Assert
        await Assert.That(name).IsEqualTo(expected);
        await Assert.That(GitBranchName.IsValid(name)).IsTrue();
    }
}
