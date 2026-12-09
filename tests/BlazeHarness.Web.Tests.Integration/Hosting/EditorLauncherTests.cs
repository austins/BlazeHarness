using BlazeHarness.Core.Config;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Web.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace BlazeHarness.Web.Tests.Integration.Hosting;

internal sealed class EditorLauncherTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly JsonFileStore<AppConfig> _config;
    private readonly EditorLauncher _sut;

    public EditorLauncherTests()
    {
        _config = new JsonFileStore<AppConfig>(_temp.Combine("config.json"), NullLogger<JsonFileStore<AppConfig>>.Instance, TimeProvider.System, watch: false);
        _sut = new EditorLauncher(_config, NullLogger<EditorLauncher>.Instance);
        _temp.CreateDirectory("repo", "src");
        File.WriteAllText(_temp.Combine("repo", "src", "a.cs"), "class A;");
        File.WriteAllText(_temp.Combine("outside.cs"), "class B;");
    }

    public void Dispose()
    {
        _config.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task Resolve_FileInsideTheFolder_ReturnsItsFullPath()
    {
        // Act
        var path = EditorLauncher.Resolve(_temp.Combine("repo"), "src/a.cs");

        // Assert
        await Assert.That(path).IsEqualTo(_temp.Combine("repo", "src", "a.cs"));
    }

    [Test]
    [Arguments("../outside.cs")]
    [Arguments("src/missing.cs")]
    [Arguments("src")]
    [Arguments("")]
    public async Task Resolve_OutsideMissingOrNotAFile_ReturnsNull(string relativePath)
    {
        // Act
        var path = EditorLauncher.Resolve(_temp.Combine("repo"), relativePath);

        // Assert
        await Assert.That(path).IsNull();
    }

    [Test]
    public async Task Resolve_RootedPath_ReturnsNull()
    {
        // Act
        var path = EditorLauncher.Resolve(_temp.Combine("repo"), _temp.Combine("outside.cs"));

        // Assert
        await Assert.That(path).IsNull();
    }

    [Test]
    public async Task Resolve_ProtectedFile_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        var sensitive = new SensitivePaths([_temp.Combine("repo", "secret")]);
        _temp.CreateDirectory("repo", "secret");
        await File.WriteAllTextAsync(_temp.Combine("repo", "secret", "key.txt"), "secret", cancellationToken);

        // Act
        var resolved = EditorLauncher.Resolve(_temp.Combine("repo"), "secret/key.txt", sensitive);

        // Assert
        await Assert.That(resolved).IsNull();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Resolve_SymlinkOutsideTheFolder_ReturnsNull()
    {
        // Arrange
        var link = _temp.Combine("repo", "escape.cs");
        File.CreateSymbolicLink(link, _temp.Combine("outside.cs"));

        // Act
        var resolved = EditorLauncher.Resolve(_temp.Combine("repo"), "escape.cs");

        // Assert
        await Assert.That(resolved).IsNull();
    }

    [Test]
    public async Task OpenAsync_MissingFile_ReturnsNotFound(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.OpenAsync(_temp.Combine("repo"), "src/missing.cs", cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(EditorOpenResult.NotFound);
    }

    [Test]
    public async Task OpenAsync_ConfiguredEditorMissing_ReturnsFailed(CancellationToken cancellationToken)
    {
        // Arrange
        await _config.UpdateAsync(config => config with { EditorCommand = "bh-no-such-editor-" + Guid.NewGuid().ToString("N") + " -x" }, cancellationToken);

        // Act
        var result = await _sut.OpenAsync(_temp.Combine("repo"), "src/a.cs", cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(EditorOpenResult.Failed);
    }
}
