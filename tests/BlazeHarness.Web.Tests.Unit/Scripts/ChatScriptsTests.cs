using BlazeHarness.Web.Scripts;
using Microsoft.JSInterop;

namespace BlazeHarness.Web.Tests.Unit.Scripts;

internal sealed class ChatScriptsTests
{
    private readonly RecordingJsRuntime _js = new();
    private readonly ChatScripts _sut;

    public ChatScriptsTests()
    {
        _sut = new ChatScripts(_js);
    }

    [Test]
    public async Task CopyTextAsync_ScriptSucceeds_ReturnsTrue()
    {
        // Arrange
        _js.Result = true;

        // Act
        var copied = await _sut.CopyTextAsync("hello");

        // Assert
        await Assert.That(copied).IsTrue();
        var call = await Assert.That(_js.Calls).HasSingleItem();
        await Assert.That(call.Identifier).IsEqualTo("bhChat.copyText");
        await Assert.That(call.Args).IsEquivalentTo(new object?[] { "hello" }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task CopyTextAsync_CircuitIsGone_ReturnsFalse()
    {
        // Arrange
        _js.Failure = new JSDisconnectedException("gone");

        // Act
        var copied = await _sut.CopyTextAsync("hello");

        // Assert
        await Assert.That(copied).IsFalse();
    }

    [Test]
    public async Task HighlightAsync_EntryId_PassesItAsText()
    {
        // Arrange
        var id = Guid.NewGuid();

        // Act
        await _sut.HighlightAsync(default, "query", id);

        // Assert
        var call = await Assert.That(_js.Calls).HasSingleItem();
        await Assert.That(call.Args.TakeLast(2)).IsEquivalentTo(new object?[] { "query", id.ToString() }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ClearHighlightAsync_CallIsCanceled_DoesNotThrow()
    {
        // Arrange
        _js.Failure = new TaskCanceledException();

        // Act
        var act = async () => await _sut.ClearHighlightAsync();

        // Assert
        await Assert.That(act).ThrowsNothing();
    }
}
