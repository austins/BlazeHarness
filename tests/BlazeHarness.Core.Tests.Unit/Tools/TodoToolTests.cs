using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Tools;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Tools;

internal sealed class TodoToolTests
{
    private readonly TodoTool _sut = new();
    private readonly ToolContext _context = new(Path.GetTempPath());

    [Test]
    public async Task ExecuteAsync_ValidList_ReportsTheProgress(CancellationToken cancellationToken)
    {
        // Arrange
        var arguments = ToolArguments.Parse("""{"items":[{"text":"a","status":"completed"},{"text":"b","status":"in_progress"},{"text":"c","status":"pending"}]}""");

        // Act
        var result = await _sut.ExecuteAsync(arguments, _context, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).StartsWith(TodoList.UpdatedPrefix);
        await Assert.That(result.Output).Contains("1 of 3 done");
    }

    [Test]
    public async Task ExecuteAsync_EmptyList_ClearsTheList(CancellationToken cancellationToken)
    {
        // Arrange
        var arguments = ToolArguments.Parse("""{"items":[]}""");

        // Act
        var result = await _sut.ExecuteAsync(arguments, _context, cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("0 of 0 done");
    }

    [Test]
    public async Task ExecuteAsync_MaximumItemsAndTextLength_Succeeds(CancellationToken cancellationToken)
    {
        // Arrange
        var item = $$"""{"text":"{{new string('x', TodoList.MaxTextLength)}}","status":"pending"}""";
        var arguments = ToolArguments.Parse($$"""{"items":[{{string.Join(',', Enumerable.Repeat(item, TodoList.MaxItems))}}]}""");

        // Act
        var result = await _sut.ExecuteAsync(arguments, _context, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
    }

    [Test]
    [Arguments("{}", "*'items'*")]
    [Arguments("""{"items":"a"}""", "*'items'*array*")]
    [Arguments("""{"items":["a"]}""", "*Item 1*object*")]
    [Arguments("""{"items":[{"status":"pending"}]}""", "*Item 1*'text'*")]
    [Arguments("""{"items":[{"text":"  ","status":"pending"}]}""", "*Item 1*empty text*")]
    [Arguments("""{"items":[{"text":"a\nb","status":"pending"}]}""", "*Item 1*one line*")]
    [Arguments("""{"items":[{"text":"a","status":"done"}]}""", "*Item 1*'status'*pending*in_progress*completed*")]
    [Arguments("""{"items":[{"text":"a"}]}""", "*Item 1*'status'*")]
    public async Task ExecuteAsync_BadInput_ThrowsAClearError(string json, string message, CancellationToken cancellationToken)
    {
        // Arrange
        var arguments = ToolArguments.Parse(json);

        // Act
        Func<Task<ToolResult?>> act = async () => await _sut.ExecuteAsync(arguments, _context, cancellationToken);

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>().WithMessageMatching(message);
    }

    [Test]
    public async Task ExecuteAsync_TextOverTheLimit_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        var arguments = ToolArguments.Parse($$"""{"items":[{"text":"{{new string('x', TodoList.MaxTextLength + 1)}}","status":"pending"}]}""");

        // Act
        Func<Task<ToolResult?>> act = async () => await _sut.ExecuteAsync(arguments, _context, cancellationToken);

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>().WithMessageMatching($"*Item 1*{TodoList.MaxTextLength}*");
    }

    [Test]
    public async Task ExecuteAsync_TooManyItems_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        var item = """{"text":"a","status":"pending"}""";
        var arguments = ToolArguments.Parse($$"""{"items":[{{string.Join(',', Enumerable.Repeat(item, TodoList.MaxItems + 1))}}]}""");

        // Act
        Func<Task<ToolResult?>> act = async () => await _sut.ExecuteAsync(arguments, _context, cancellationToken);

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>().WithMessageMatching($"*{TodoList.MaxItems}*");
    }

    [Test]
    public async Task ExecuteAsync_BadInputThroughAToolSet_BecomesAnErrorResult(CancellationToken cancellationToken)
    {
        // Arrange
        var tools = new ToolSet([_sut], _context, TimeProvider.System);

        // Act
        var result = await tools.ExecuteAsync(_sut, """{"items":[{"text":"a","status":"nope"}]}""", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("status");
    }

    [Test]
    public async Task Summarize_ValidList_ShowsTheProgress()
    {
        // Arrange
        using var document = JsonDocument.Parse("""{"items":[{"text":"a","status":"completed"},{"text":"b","status":"pending"}]}""");

        // Act
        var summary = _sut.Summarize(document.RootElement);

        // Assert
        await Assert.That(summary).IsEqualTo("1 of 2 done");
    }

    [Test]
    public async Task Summarize_BadList_IsEmpty()
    {
        // Arrange
        using var document = JsonDocument.Parse("{}");

        // Act
        var summary = _sut.Summarize(document.RootElement);

        // Assert
        await Assert.That(summary).IsEmpty();
    }

    [Test]
    public async Task Description_TellsTheModelWhenToUseIt()
    {
        // Arrange & Act
        var description = _sut.Description;

        // Assert
        await Assert.That(description).Contains("exactly one");
        await Assert.That(description).Contains("not for");
    }

    [Test]
    public async Task IsReadOnly_AndNoPathArguments_SoItNeedsNoApproval()
    {
        // Arrange & Act & Assert
        await Assert.That(_sut.IsReadOnly).IsTrue();
        await Assert.That(((ITool)_sut).PathArguments).IsEmpty();
    }
}
