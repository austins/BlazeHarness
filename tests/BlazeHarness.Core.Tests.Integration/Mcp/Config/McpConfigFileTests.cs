using BlazeHarness.Core.Tests.Integration.Config;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using McpConfigFile = BlazeHarness.Core.Mcp.Config.McpConfigFile;

namespace BlazeHarness.Core.Tests.Integration.Mcp.Config;

internal sealed class McpConfigFileTests : IDisposable
{
    private const string OneServer = """{"mcpServers": {"files": {"command": "run"}}}""";

    private readonly TempFolder _temp = new("bh-mcp-");
    private readonly string _path;

    public McpConfigFileTests()
    {
        Directory.CreateDirectory(_temp.Root);
        _path = Path.Combine(_temp.Root, "mcp.json");
    }

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task Constructor_NoFile_IsEmpty()
    {
        // Act
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);

        // Assert
        await Assert.That(sut.Text).IsEmpty();
        await Assert.That(sut.Parsed.Servers).IsEmpty();
        await Assert.That(sut.Parsed.Errors).IsEmpty();
    }

    [Test]
    public async Task Constructor_ExistingFile_ParsesIt(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);

        // Act
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);

        // Assert
        var server = await Assert.That(sut.Parsed.Servers).HasSingleItem();
        await Assert.That(server.Name).IsEqualTo("files");
    }

    [Test]
    public async Task OnExternalChange_EditedOnDisk_ReloadsAndRaisesChanged(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);
        var raised = 0;
        sut.Changed += (_, _) => raised++;
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);

        // Act
        sut.OnExternalChange();

        // Assert
        await Assert.That(raised).IsEqualTo(1);
        await Assert.That(sut.Parsed.Servers).HasSingleItem();
    }

    [Test]
    public async Task OnExternalChange_FileCannotBeRead_KeepsTheLoadedServersAndRetries(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);
        var time = new FakeTimeProvider();
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, time, watch: false);
        var raised = 0;
        sut.Changed += (_, _) => raised++;
        var locked = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act
        sut.OnExternalChange();
        var keptWhileLocked = (raised, sut.Text, sut.Servers.Count);
        await locked.DisposeAsync();
        await File.WriteAllTextAsync(_path, """{"mcpServers": {}}""", cancellationToken);
        time.Advance(TimeSpan.FromSeconds(1));

        // Assert
        await Assert.That(keptWhileLocked).IsEqualTo((0, OneServer, 1));
        await Assert.That(raised).IsEqualTo(1);
        await Assert.That(sut.Servers).IsEmpty();
    }

    [Test]
    public async Task OnExternalChange_EditBreaksTheFile_ShowsTheErrorsAndKeepsTheServersUntilFixed(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);

        // Act
        await File.WriteAllTextAsync(_path, "{ nope", cancellationToken);
        sut.OnExternalChange();
        var whileBroken = (sut.Text, sut.Parsed.Errors.Count > 0, sut.Servers.Count);
        await File.WriteAllTextAsync(_path, """{"mcpServers": {}}""", cancellationToken);
        sut.OnExternalChange();

        // Assert
        await Assert.That(whileBroken).IsEqualTo(("{ nope", true, 1));
        await Assert.That(sut.Servers).IsEmpty();
    }

    [Test]
#pragma warning disable IDISP016, IDISP017 // Using the file after disposal is the point of the test.
    public async Task OnExternalChange_AfterDispose_DoesNotThrow()
    {
        // Arrange
        var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);
        sut.Dispose();

        // Act
        var act = sut.OnExternalChange;

        // Assert
        await Assert.That(act).ThrowsNothing();
    }
#pragma warning restore IDISP016, IDISP017

    [Test]
    public async Task SaveAsync_ValidText_WritesTheTextAsGiven(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);
        var raised = 0;
        sut.Changed += (_, _) => raised++;

        // Act
        var result = await sut.SaveAsync(OneServer, cancellationToken);

        // Assert
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(_path, cancellationToken)).IsEqualTo(OneServer);
        await Assert.That(sut.Text).IsEqualTo(OneServer);
        await Assert.That(sut.Parsed.Servers).Count().IsEqualTo(1);
        await Assert.That(raised).IsEqualTo(1);
        string[] expected = ["mcp.json"];
        await Assert.That(Directory.GetFiles(_temp.Root).Select(f => Path.GetFileName(f))).IsEquivalentTo(expected);
        await new FileInfo(_path).ShouldBeOwnerOnly();
    }

    [Test]
    public async Task SaveAsync_TextWithErrors_LeavesTheFileAlone(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);

        // Act
        var result = await sut.SaveAsync("{ nope", cancellationToken);

        // Assert
        await Assert.That(result.Errors).IsNotEmpty();
        await Assert.That(await File.ReadAllTextAsync(_path, cancellationToken)).IsEqualTo(OneServer);
        await Assert.That(sut.Text).IsEqualTo(OneServer);
    }

    [Test]
    public async Task SetDisabledAsync_KnownServer_WritesTheFlag(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);

        // Act
        var saved = await sut.SetDisabledAsync("files", disabled: true, cancellationToken);

        // Assert
        await Assert.That(saved).IsTrue();
        var server = await Assert.That(sut.Parsed.Servers).HasSingleItem();
        await Assert.That(server.Disabled).IsTrue();
    }

    [Test]
    public async Task SetToolExcludedAsync_ConcurrentCalls_KeepEveryChange(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);

        // Act
        var results = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(i => sut.SetToolExcludedAsync("files", $"tool-{i}", excluded: true, cancellationToken)));

        // Assert
        await Assert.That(results).All(r => r);
        var server = sut.Servers.Single();
        await Assert.That(Enumerable.Range(0, 8).All(i => server.IsExcluded($"tool-{i}"))).IsTrue();
    }

    [Test]
    public async Task OnExternalChange_HandlerThrows_DoesNotPropagate(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);
        sut.Changed += (_, _) => throw new InvalidOperationException("boom");
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);

        // Act
        var act = sut.OnExternalChange;

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    [Test]
    public async Task SetDisabledAsync_UnknownServer_ReturnsFalse(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);

        // Act
        var saved = await sut.SetDisabledAsync("other", disabled: true, cancellationToken);

        // Assert
        await Assert.That(saved).IsFalse();
        await Assert.That(sut.Text).IsEqualTo(OneServer);
    }

    [Test]
    public async Task SetToolExcludedAsync_KnownServer_WritesTheListAndTheServerSeesIt(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);

        // Act
        var excluded = await sut.SetToolExcludedAsync("files", "read", excluded: true, cancellationToken);
        var excludedNow = sut.Servers.Single().IsExcluded("read");
        var offered = await sut.SetToolExcludedAsync("files", "read", excluded: false, cancellationToken);

        // Assert
        await Assert.That(excluded).IsTrue();
        await Assert.That(excludedNow).IsTrue();
        await Assert.That(offered).IsTrue();
        await Assert.That(sut.Servers.Single().IsExcluded("read")).IsFalse();
    }

    [Test]
    public async Task SetToolExcludedAsync_UnknownServer_ReturnsFalse(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);

        // Act
        var saved = await sut.SetToolExcludedAsync("other", "read", excluded: true, cancellationToken);

        // Assert
        await Assert.That(saved).IsFalse();
        await Assert.That(sut.Text).IsEqualTo(OneServer);
    }

    [Test]
    public async Task ExternalEdit_IsPickedUpAndRaisesChanged(CancellationToken cancellationToken)
    {
        // Arrange
        var time = new FakeTimeProvider();
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, time: time);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.Changed += (_, _) => changed.TrySetResult();

        // Act
        await File.WriteAllTextAsync(_path, OneServer, cancellationToken);
        await time.AdvanceUntilAsync(changed.Task, TimeSpan.FromMilliseconds(250), cancellationToken);

        // Assert
        var server = await Assert.That(sut.Parsed.Servers).HasSingleItem();
        await Assert.That(server.Name).IsEqualTo("files");
    }

    [Test]
    public async Task ExternalEdit_WithErrors_IsKeptSoTheUserSeesThem(CancellationToken cancellationToken)
    {
        // Arrange
        var time = new FakeTimeProvider();
        using var sut = new McpConfigFile(_path, NullLogger<McpConfigFile>.Instance, time: time);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.Changed += (_, _) => changed.TrySetResult();

        // Act
        await File.WriteAllTextAsync(_path, "{ nope", cancellationToken);
        await time.AdvanceUntilAsync(changed.Task, TimeSpan.FromMilliseconds(250), cancellationToken);

        // Assert
        await Assert.That(sut.Parsed.Errors).IsNotEmpty();
        await Assert.That(sut.Text).IsEqualTo("{ nope");
    }
}
