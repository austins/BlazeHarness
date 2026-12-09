using BlazeHarness.Core.Tools;

namespace BlazeHarness.Core.Tests.Unit.Tools;

internal sealed class SendToChatToolTests
{
    private readonly ToolContext _context = new(Path.GetTempPath());
    private readonly List<(string Chat, string? Folder, string Message)> _resolved = [];
    private readonly List<SendToChatPlan> _delivered = [];
    private readonly SendToChatTool _sut;

    public SendToChatToolTests()
    {
        _sut = new SendToChatTool(
            (chat, folder, message) =>
            {
                _resolved.Add((chat, folder, message));
                return new SendToChatResolution(new SendToChatPlan("abc", "Story 2", null, SameScope: true, message));
            },
            (plan, _) =>
            {
                _delivered.Add(plan);
                return Task.FromResult(ToolResult.Ok("sent"));
            });
    }

    [Test]
    public async Task ExecuteAsync_ValidArguments_ResolvesAndDelivers(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync("""{"chat":"Story 2","message":"go","folder":"none"}""", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        var resolved = await Assert.That(_resolved).HasSingleItem();
        await Assert.That(resolved).IsEqualTo(("Story 2", "none", "go"));
        var delivered = await Assert.That(_delivered).HasSingleItem();
        await Assert.That(delivered.Message).IsEqualTo("go");
    }

    [Test]
    [Arguments("""{"chat":"","message":"go"}""")]
    [Arguments("""{"chat":"abc","message":"  "}""")]
    [Arguments("""{"message":"go"}""")]
    public async Task ExecuteAsync_MissingArguments_ReturnsAnErrorAndDeliversNothing(string json, CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(json, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(_delivered).IsEmpty();
    }

    [Test]
    public async Task ExecuteAsync_MessageOverTheLimit_ReturnsAnError(CancellationToken cancellationToken)
    {
        // Arrange
        var message = new string('x', SendToChatPlan.MaxMessageLength + 1);

        // Act
        var result = await RunAsync($$"""{"chat":"abc","message":"{{message}}"}""", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("shorten");
        await Assert.That(_delivered).IsEmpty();
    }

    [Test]
    public async Task ExecuteAsync_UnresolvedChat_ReturnsTheResolverError(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new SendToChatTool((_, _, _) => new SendToChatResolution(null, "No such chat."), (_, _) => throw new InvalidOperationException());

        // Act
        var result = await sut.ExecuteAsync(ToolArguments.Parse("""{"chat":"x","message":"go"}"""), _context, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).IsEqualTo("No such chat.");
    }

    [Test]
    public async Task Reason_NewChat_NamesTheFolderAndLeavesTheMessageToTheArguments()
    {
        // Arrange
        var plan = new SendToChatPlan(null, null, "/work", SameScope: true, "line one\nline two");

        // Act
        var reason = plan.Reason;

        // Assert
        await Assert.That(plan.Creates).IsTrue();
        await Assert.That(reason)
            .Contains("a new chat")
            .And.Contains("/work")
            .And.DoesNotContain("line one");
    }

    private Task<ToolResult> RunAsync(string json, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(ToolArguments.Parse(json), _context, cancellationToken);
    }
}
