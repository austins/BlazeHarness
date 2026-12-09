using BlazeHarness.Core.Config;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Integration.Config;

internal sealed class JsonFileStoreTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-store-");
    private readonly JsonFileStore<Doc> _sut;

    public JsonFileStoreTests()
    {
        _sut = new JsonFileStore<Doc>(Path.Combine(_temp.Root, "doc.json"), NullLogger<JsonFileStore<Doc>>.Instance, TimeProvider.System, watch: false);
    }

    public void Dispose()
    {
        _sut.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task UpdateAsync_WritesFile_AndLeavesNoTempFiles(CancellationToken cancellationToken)
    {
        // Act
        await _sut.UpdateAsync(d => d with { Count = 3 }, cancellationToken);

        // Assert
        await Assert.That(_sut.Current.Count).IsEqualTo(3);
        await Assert.That(Directory.GetFiles(_temp.Root).Select(f => Path.GetFileName(f))).IsEquivalentTo(["doc.json"]);
        await new FileInfo(_temp.Combine("doc.json")).ShouldBeOwnerOnly();
    }

    [Test]
    public async Task OnExternalChange_EditorReplacesPrivateFile_ReloadsAndCanSaveAgain(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.UpdateAsync(d => d with { Count = 1 }, cancellationToken);
        var edited = _temp.Combine("editor.tmp");
        await File.WriteAllTextAsync(edited, """{"count": 8}""", cancellationToken);

        // Act
        File.Move(edited, _temp.Combine("doc.json"), overwrite: true);
        _sut.OnExternalChange();
        var reloaded = _sut.Current.Count;
        await _sut.UpdateAsync(d => d with { Count = d.Count + 1 }, cancellationToken);

        // Assert
        await Assert.That(reloaded).IsEqualTo(8);
        await Assert.That(_sut.Current.Count).IsEqualTo(9);
        await new FileInfo(_temp.Combine("doc.json")).ShouldBeOwnerOnly();
    }

    [Test]
    public async Task UpdateAsync_Concurrent_DoesNotLoseUpdates(CancellationToken cancellationToken)
    {
        // Act
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _sut.UpdateAsync(d => d with { Count = d.Count + 1 }, cancellationToken)));

        // Assert
        await Assert.That(_sut.Current.Count).IsEqualTo(20);
    }

    [Test]
    public async Task ExternalEdit_IsPickedUp(CancellationToken cancellationToken)
    {
        // Arrange
        var time = new FakeTimeProvider();
        using var sut = new JsonFileStore<Doc>(Path.Combine(_temp.Root, "watched.json"), NullLogger<JsonFileStore<Doc>>.Instance, time: time);
        var changed = new TaskCompletionSource<Doc>(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.ExternalChange += (_, e) => changed.TrySetResult(e.Value);

        // Act
        await File.WriteAllTextAsync(Path.Combine(_temp.Root, "watched.json"), """{"count": 99}""", cancellationToken);
        var result = await time.AdvanceUntilAsync(changed.Task, TimeSpan.FromMilliseconds(250), cancellationToken);

        // Assert
        await Assert.That(result.Count).IsEqualTo(99);
        await Assert.That(sut.Current.Count).IsEqualTo(99);
    }

    [Test]
    public async Task OnExternalChange_HandlerThrows_IsLoggedAndDoesNotEscape(CancellationToken cancellationToken)
    {
        // Arrange
        var logger = Mock.Logger<JsonFileStore<Doc>>();
        using var sut = new JsonFileStore<Doc>(Path.Combine(_temp.Root, "handler.json"), logger, TimeProvider.System, watch: false);
        sut.ExternalChange += (_, _) => throw new InvalidOperationException("boom");
        await File.WriteAllTextAsync(Path.Combine(_temp.Root, "handler.json"), """{"count": 5}""", cancellationToken);

        // Act
        var act = sut.OnExternalChange;

        // Assert
        await Assert.That(act).ThrowsNothing();
        await Assert.That(sut.Current.Count).IsEqualTo(5);
        await Assert.That(logger.Entries.Where(e => e.LogLevel == LogLevel.Error)).HasSingleItem();
    }

    [Test]
    public async Task OnExternalChange_HandlerUpdatesTheStore_DoesNotDeadlock(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new JsonFileStore<Doc>(Path.Combine(_temp.Root, "reenter.json"), NullLogger<JsonFileStore<Doc>>.Instance, TimeProvider.System, watch: false);
#pragma warning disable VSTHRD002 // The event handler is synchronous.
        sut.ExternalChange += (_, e) => sut.UpdateAsync(d => d with { Count = e.Value.Count + 1 }, cancellationToken).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        await File.WriteAllTextAsync(Path.Combine(_temp.Root, "reenter.json"), """{"count": 5}""", cancellationToken);

        // Act
        await Task.Run(sut.OnExternalChange, cancellationToken).WaitAsync(TestTimeouts.Default, cancellationToken);

        // Assert
        await Assert.That(sut.Current.Count).IsEqualTo(6);
    }

    [Test]
    public async Task OnExternalChange_AfterDispose_DoesNotThrow()
    {
        // Arrange
        var sut = new JsonFileStore<Doc>(Path.Combine(_temp.Root, "gone.json"), NullLogger<JsonFileStore<Doc>>.Instance, TimeProvider.System, watch: false);
#pragma warning disable IDISP016, IDISP017 // Raising the callback after disposal is the scenario.
        sut.Dispose();

        // Act
        var act = sut.OnExternalChange;
#pragma warning restore IDISP016, IDISP017

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    [Test]
    public async Task Constructor_InvalidJson_FallsBackToDefault(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(_temp.Root, "bad", "doc.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "{ not json", cancellationToken);

        // Act
        using var sut = new JsonFileStore<Doc>(path, NullLogger<JsonFileStore<Doc>>.Instance, TimeProvider.System, watch: false);

        // Assert
        await Assert.That(sut.Current.Count).IsEqualTo(0);
    }

    internal sealed record Doc
    {
        public int Count { get; init; }
    }
}
