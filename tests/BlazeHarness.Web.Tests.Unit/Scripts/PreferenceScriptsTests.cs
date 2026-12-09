using BlazeHarness.Web.Scripts;
using Microsoft.JSInterop;

namespace BlazeHarness.Web.Tests.Unit.Scripts;

internal sealed class PreferenceScriptsTests
{
    private readonly RecordingJsRuntime _js = new();
    private readonly PreferenceScripts _sut;

    public PreferenceScriptsTests()
    {
        _sut = new PreferenceScripts(_js);
    }

    [Test]
    [Arguments(true, "ui")]
    [Arguments(false, "chat")]
    public async Task SetTextSizeAsync_Kind_PassesItsScriptName(bool ui, string name)
    {
        // Act
        await _sut.SetTextSizeAsync(ui ? TextSizeKind.Ui : TextSizeKind.Chat, "large");

        // Assert
        var call = await Assert.That(_js.Calls).HasSingleItem();
        await Assert.That(call.Identifier).IsEqualTo("bhSize.set");
        await Assert.That(call.Args).IsEquivalentTo(new object?[] { name, "large" }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SetDarkAsync_Dark_PassesTheThemeName()
    {
        // Act
        await _sut.SetDarkAsync(dark: true);

        // Assert
        var call = await Assert.That(_js.Calls).HasSingleItem();
        await Assert.That(call.Identifier).IsEqualTo("bhTheme.set");
        await Assert.That(call.Args).IsEquivalentTo(new object?[] { "dark" }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task GetTextSizeAsync_ScriptReturnsAStep_ReturnsIt()
    {
        // Arrange
        _js.Result = "large";

        // Act
        var step = await _sut.GetTextSizeAsync(TextSizeKind.Chat);

        // Assert
        await Assert.That(step).IsEqualTo("large");
    }

    [Test]
    public async Task GetTextSizeAsync_CircuitIsGone_ReturnsTheDefault()
    {
        // Arrange
        _js.Failure = new JSDisconnectedException("gone");

        // Act
        var step = await _sut.GetTextSizeAsync(TextSizeKind.Ui);

        // Assert
        await Assert.That(step).IsEqualTo("default");
    }

    [Test]
    public async Task SetFullChatWidthAsync_CircuitIsGone_DoesNotThrow()
    {
        // Arrange
        _js.Failure = new JSDisconnectedException("gone");

        // Act
        var act = async () => await _sut.SetFullChatWidthAsync(full: true);

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    [Test]
    public async Task SetFullChatWidthAsync_OtherFailure_Throws()
    {
        // Arrange
        _js.Failure = new JSException("broken");

        // Act
        var act = async () => await _sut.SetFullChatWidthAsync(full: true);

        // Assert
        await Assert.That(act).Throws<JSException>();
    }
}
