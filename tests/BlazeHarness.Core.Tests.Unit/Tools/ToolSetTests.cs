using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Time.Testing;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Tools;

internal sealed class ToolSetTests
{
    private readonly ToolContext _context = new(Path.GetTempPath());

    [Test]
    public async Task Constructor_DuplicateNames_Throws()
    {
        // Act
        var act = () => new ToolSet([new ReadFileTool(), new ReadFileTool()], _context, TimeProvider.System);

        // Assert
        await Assert.That(act).Throws<ArgumentException>().WithMessageMatching("*read_file*");
    }

    [Test]
    public async Task With_ExtraTools_AreOfferedAfterTheExistingOnes()
    {
        // Arrange
        var sut = new ToolSet([new ReadFileTool()], _context, TimeProvider.System);

        // Act
        var more = sut.With([Named("extra_one"), Named("extra_two")]);

        // Assert
        await Assert.That(more.Tools.Select(t => t.Name)).IsEquivalentTo(["read_file", "extra_one", "extra_two"], CollectionOrdering.Matching);
        await Assert.That(more.Declarations).Count().IsEqualTo(3);
        await Assert.That(more.Context).IsSameReferenceAs(sut.Context);
        await Assert.That(sut.Tools).Count().IsEqualTo(1);
    }

    [Test]
    public async Task With_ExtraTools_ReusesTheExistingDeclarations()
    {
        // Arrange
        var sut = new ToolSet([new ReadFileTool()], _context, TimeProvider.System);

        // Act
        var more = sut.With([Named("extra_one")]);

        // Assert
        await Assert.That(more.Declarations[0]).IsSameReferenceAs(sut.Declarations[0]);
        await Assert.That(more.Declarations.Select(d => d.Name)).IsEquivalentTo(["read_file", "extra_one"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task With_NameAlreadyTaken_KeepsTheExistingToolAndSkipsTheNewOne()
    {
        // Arrange
        var sut = new ToolSet([new ReadFileTool()], _context, TimeProvider.System);

        // Act
        var more = sut.With([Named("read_file"), Named("fresh"), Named("fresh")]);

        // Assert
        await Assert.That(more.Tools.Select(t => t.Name)).IsEquivalentTo(["read_file", "fresh"], CollectionOrdering.Matching);
        await Assert.That(more.Find("read_file")).IsTypeOf<ReadFileTool>();
    }

    [Test]
    public async Task With_NothingNew_ReturnsTheSameSet()
    {
        // Arrange
        var sut = new ToolSet([new ReadFileTool()], _context, TimeProvider.System);

        // Assert
        await Assert.That(sut.With([])).IsSameReferenceAs(sut);
    }

    [Test]
    public async Task Declarations_BuiltInTools_HaveNamesAndSchemas()
    {
        // Act
        var sut = new ToolSet([new ReadFileTool(), new WriteFileTool(), new EditFileTool(), new ListFilesTool(), new SearchFilesTool()], _context, TimeProvider.System);

        // Assert
        await Assert.That(sut.Declarations.Select(d => d.Name)).IsEquivalentTo(["read_file", "write_file", "edit_file", "list_files", "search_files"], CollectionOrdering.Matching);
        await Assert.That(sut.Tools.Select(t => JsonElement.Parse(t.InputSchema).GetProperty("type").GetString())).All(type => type == "object");
    }

    [Test]
    public async Task Limit_LongText_IsCutWithANote()
    {
        // Act
        var result = ToolSet.Limit(new string('a', ToolSet.MaxOutputCharacters + 25));

        // Assert
        await Assert.That(result).StartsWith(new string('a', ToolSet.MaxOutputCharacters));
        await Assert.That(result).EndsWith("[Output cut: 25 more characters were left out.]");
    }

    [Test]
    public async Task Limit_CutInsideASurrogatePair_KeepsTheTextValid()
    {
        // Arrange
        var text = new string('a', ToolSet.MaxOutputCharacters - 1) + "😀tail";

        // Act
        var result = ToolSet.Limit(text);

        // Assert
        await Assert.That(result).DoesNotContain("\uD83D");
    }

    [Test]
    public async Task Limit_ShortText_IsUnchanged()
    {
        // Act
        var result = ToolSet.Limit("short");

        // Assert
        await Assert.That(result).IsEqualTo("short");
    }

    [Test]
    public async Task ExecuteAsync_BadArguments_BecomesAnErrorResult(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ToolSet([new ReadFileTool()], _context, TimeProvider.System);

        // Act
        var missing = await sut.ExecuteAsync(sut.Find("read_file")!, "{}", cancellationToken);
        var broken = await sut.ExecuteAsync(sut.Find("read_file")!, "{oops", cancellationToken);

        // Assert
        await Assert.That(missing).IsEqualTo(ToolResult.Error("The 'path' argument is required."));
        await Assert.That(broken.IsError).IsTrue();
    }

    [Test]
    public async Task ExecuteAsync_IoFailure_BecomesAnErrorResult(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ToolSet([Tool(TimeSpan.FromSeconds(5), (_, _, _) => throw new IOException("disk on fire"))], _context, TimeProvider.System);

        // Act
        var result = await sut.ExecuteAsync(sut.Tools[0], "{}", cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Error("disk on fire"));
    }

    [Test]
    public async Task ExecuteAsync_ToolRunsTooLong_IsStoppedWithATimeoutResult(CancellationToken cancellationToken)
    {
        // Arrange
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var time = new FakeTimeProvider();
        var sut = new ToolSet([Hanging(TimeSpan.FromSeconds(5), started)], _context, time);

        // Act
        var run = sut.ExecuteAsync(sut.Tools[0], "{}", cancellationToken);
        await started.Task.Bounded();
        time.Advance(TimeSpan.FromSeconds(6));
        var result = await run.Bounded();

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("took longer");
    }

    [Test]
    public async Task ExecuteAsync_CallerCancels_Throws()
    {
        // Arrange
        var sut = new ToolSet([Hanging(TimeSpan.FromMinutes(1), started: null)], _context, TimeProvider.System);
        var cancelled = new CancellationToken(canceled: true);

        // Act
        Func<Task<ToolResult?>> act = async () => await sut.ExecuteAsync(sut.Tools[0], "{}", cancelled);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
    }

    [Test]
    public async Task ExecuteAsync_HugeOutput_IsLimited(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ToolSet([Tool(TimeSpan.FromSeconds(5), (_, _, _) => Task.FromResult(ToolResult.Ok(new string('x', ToolSet.MaxOutputCharacters * 2))))], _context, TimeProvider.System);

        // Act
        var result = await sut.ExecuteAsync(sut.Tools[0], "{}", cancellationToken);

        // Assert
        await Assert.That(result.Output.Length).IsLessThan(ToolSet.MaxOutputCharacters + 100);
    }

    [Test]
    public async Task Summarize_UnreadableArguments_IsEmpty()
    {
        // Act
        var result = ToolSet.Summarize(new ReadFileTool(), "{oops");

        // Assert
        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task Summarize_PathArgument_IsThePath()
    {
        // Act
        var result = ToolSet.Summarize(new ReadFileTool(), """{"path":"src/a.cs"}""");

        // Assert
        await Assert.That(result).IsEqualTo("src/a.cs");
    }

    [Test]
    public async Task ExecuteAsync_ToolBlockedInSynchronousIo_IsAbandonedWhenTheCallerCancels(CancellationToken cancellationToken)
    {
        // Arrange
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new ManualResetEventSlim();
        var blocking = Tool(TimeSpan.FromMinutes(1), (_, _, token) =>
        {
            started.SetResult();
            release.Wait(cancellationToken);
            return Task.FromResult(ToolResult.Ok("late"));
        });
        var sut = new ToolSet([blocking], _context, TimeProvider.System);
        var cancel = new CancellationTokenSource();
        try
        {
            var call = sut.ExecuteAsync(sut.Tools[0], "{}", cancel.Token);
            await started.Task.WaitAsync(TestTimeouts.Default, cancellationToken);

            // Act
            await cancel.CancelAsync();
            Func<Task<ToolResult?>> act = async () => await call.WaitAsync(TestTimeouts.Default, cancellationToken);

            // Assert
            await Assert.That(act).Throws<OperationCanceledException>();
        }
        finally
        {
            release.Set();
            release.Dispose();
            cancel.Dispose();
        }
    }

    private static ITool Tool(TimeSpan timeout, Func<ToolArguments, ToolContext, CancellationToken, Task<ToolResult>> run)
    {
        var tool = ITool.Mock();
        tool.Name.Returns("fake");
        tool.Description.Returns("A fake tool.");
        tool.InputSchema.Returns("""{"type":"object"}""");
        tool.IsReadOnly.Returns(true);
        tool.Timeout.Returns(timeout);
        tool.Summarize(Any<JsonElement>()).Returns(string.Empty);
        tool.ExecuteAsync(Any<ToolArguments>(), Any<ToolContext>(), Any<CancellationToken>()).Returns(run);
        return tool.Object;
    }

    private static ITool Named(string name)
    {
        var tool = ITool.Mock();
        tool.Name.Returns(name);
        tool.Description.Returns("A fake tool.");
        tool.InputSchema.Returns("""{"type":"object"}""");
        return tool.Object;
    }

    private static ITool Hanging(TimeSpan timeout, TaskCompletionSource? started)
    {
        return Tool(timeout, async (_, _, token) =>
        {
            started?.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return ToolResult.Ok("never");
        });
    }
}
