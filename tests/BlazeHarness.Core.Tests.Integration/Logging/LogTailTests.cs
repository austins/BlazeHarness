using BlazeHarness.Core.Logging;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Logging;

internal sealed class LogTailTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-tail-");

    public LogTailTests()
    {
        Directory.CreateDirectory(_temp.Root);
    }

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task ReadAsync_NoFolder_ReturnsNothing(CancellationToken cancellationToken)
    {
        // Act
        var lines = await LogTail.ReadAsync(Path.Combine(_temp.Root, "missing"), 10, cancellationToken);

        // Assert
        await Assert.That(lines).IsEmpty();
    }

    [Test]
    public async Task ReadAsync_SeveralFiles_ReadsTheLastLinesOfTheNewest(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(Path.Combine(_temp.Root, "blazeharness-20260309.log"), "yesterday\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(_temp.Root, "blazeharness-20260310.log"), "one\ntwo\nthree\n", cancellationToken);

        // Act
        var lines = await LogTail.ReadAsync(_temp.Root, 2, cancellationToken);

        // Assert
        await Assert.That(lines).IsEquivalentTo(["two", "three"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ReadAsync_LargeFile_ReadsOnlyWholeLinesFromTheEnd(CancellationToken cancellationToken)
    {
        // Arrange
        var line = new string('x', 99) + "\n";
        await File.WriteAllTextAsync(Path.Combine(_temp.Root, "blazeharness-20260310.log"), string.Concat(Enumerable.Repeat(line, 10_000)) + "last\n", cancellationToken);

        // Act
        var lines = await LogTail.ReadAsync(_temp.Root, 100_000, cancellationToken);

        // Assert
        await Assert.That(lines.Count).IsLessThan(10_001);
        await Assert.That(lines[^1]).IsEqualTo("last");
        await Assert.That(lines.Take(lines.Count - 1)).All(l => l.Length == 99);
    }
}
