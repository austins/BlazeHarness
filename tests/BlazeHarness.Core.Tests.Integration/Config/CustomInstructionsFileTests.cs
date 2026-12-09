using BlazeHarness.Core.Config;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Integration.Config;

internal sealed class CustomInstructionsFileTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-instructions-");
    private readonly string _path;

    public CustomInstructionsFileTests()
    {
        Directory.CreateDirectory(_temp.Root);
        _path = Path.Combine(_temp.Root, "instructions.md");
    }

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task Constructor_NoFile_IsEmpty()
    {
        // Act
        using var sut = Create();

        // Assert
        await Assert.That(sut.Text).IsEmpty();
    }

    [Test]
    public async Task Constructor_ExistingFile_ReadsIt(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, "Reply briefly.", cancellationToken);

        // Act
        using var sut = Create();

        // Assert
        await Assert.That(sut.Text).IsEqualTo("Reply briefly.");
    }

    [Test]
    public async Task SaveAsync_Text_WritesTheTextAsGivenAndDoesNotRaiseExternalChange(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        var raised = 0;
        sut.ExternalChange += (_, _) => raised++;

        // Act
        await sut.SaveAsync("# Rules\n\nBe kind.", cancellationToken);
        sut.OnExternalChange();

        // Assert
        await Assert.That(sut.Text).IsEqualTo("# Rules\n\nBe kind.");
        await Assert.That(await File.ReadAllTextAsync(_path, cancellationToken)).IsEqualTo("# Rules\n\nBe kind.");
        await Assert.That(raised).IsEqualTo(0);
        await new FileInfo(_path).ShouldBeOwnerOnly();
    }

    [Test]
    public async Task OnExternalChange_EditedOnDisk_ReloadsAndRaisesExternalChange(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = Create();
        var raised = 0;
        sut.ExternalChange += (_, _) => raised++;
        await File.WriteAllTextAsync(_path, "Reply briefly.", cancellationToken);

        // Act
        sut.OnExternalChange();

        // Assert
        await Assert.That(raised).IsEqualTo(1);
        await Assert.That(sut.Text).IsEqualTo("Reply briefly.");
    }

    [Test]
    public async Task OnExternalChange_FileDeleted_BecomesEmpty(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, "Reply briefly.", cancellationToken);
        using var sut = Create();
        File.Delete(_path);

        // Act
        sut.OnExternalChange();

        // Assert
        await Assert.That(sut.Text).IsEmpty();
    }

    [Test]
    public async Task OnExternalChange_FileCannotBeRead_KeepsTheLoadedTextAndRetries(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_path, "Reply briefly.", cancellationToken);
        var time = new FakeTimeProvider();
        using var sut = Create(time);
        var raised = 0;
        sut.ExternalChange += (_, _) => raised++;
        var locked = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act
        sut.OnExternalChange();
        var keptWhileLocked = (raised, sut.Text);
        await locked.DisposeAsync();
        await File.WriteAllTextAsync(_path, "Be kind.", cancellationToken);
        time.Advance(TimeSpan.FromSeconds(1));

        // Assert
        await Assert.That(keptWhileLocked).IsEqualTo((0, "Reply briefly."));
        await Assert.That(raised).IsEqualTo(1);
        await Assert.That(sut.Text).IsEqualTo("Be kind.");
    }

    [Test]
#pragma warning disable IDISP016, IDISP017 // Using the file after disposal is the point of the test.
    public async Task OnExternalChange_AfterDispose_DoesNotThrow()
    {
        // Arrange
        var sut = Create();
        sut.Dispose();

        // Act
        var act = sut.OnExternalChange;

        // Assert
        await Assert.That(act).ThrowsNothing();
    }
#pragma warning restore IDISP016, IDISP017

    private CustomInstructionsFile Create(TimeProvider? time = null)
    {
        return new CustomInstructionsFile(_path, NullLogger<CustomInstructionsFile>.Instance, time ?? TimeProvider.System, watch: false);
    }
}
