using BlazeHarness.Core.Logging;
using BlazeHarness.Core.Tests.Integration.Config;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Integration.Logging;

internal sealed class FileLoggerProviderTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-log-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 10, 8, 30, 15, 123, TimeSpan.Zero));

    private string Logs => _temp.Combine("logs");

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task Log_Warning_WritesALineInTodaysFileAndCreatesTheFolder(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new FileLoggerProvider(Logs, _time);
        var logger = sut.CreateLogger("Some.Category");

        // Act
        Write(logger, LogLevel.Warning, "Could not read config.json.");

        // Assert
        var text = await ReadLogAsync("blazeharness-20260310.log", cancellationToken);
        await Assert.That(text).IsEqualTo("2026-03-10T08:30:15.123Z WRN Some.Category Could not read config.json.\n");
        await new FileInfo(Path.Combine(Logs, "blazeharness-20260310.log")).ShouldBeOwnerOnly();
    }

    [Test]
    public async Task Log_Exception_WritesItsTypeButNotItsMessage(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new FileLoggerProvider(Logs, _time);
        var logger = sut.CreateLogger("C");

        // Act
        Write(logger, LogLevel.Error, "Failed", new InvalidOperationException("secret prompt text"));

        // Assert
        var text = await ReadLogAsync("blazeharness-20260310.log", cancellationToken);
        await Assert.That(text).StartsWith("2026-03-10T08:30:15.123Z ERR C Failed\nSystem.InvalidOperationException\n");
        await Assert.That(text).DoesNotContain("secret prompt text");
    }

    [Test]
    public async Task Log_MessageWithNewLines_StaysOnOneLine(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new FileLoggerProvider(Logs, _time);
        var logger = sut.CreateLogger("C");

        // Act
        Write(logger, LogLevel.Information, "one\r\ntwo");

        // Assert
        var text = await ReadLogAsync("blazeharness-20260310.log", cancellationToken);
        await Assert.That(text).EndsWith("INF C one two\n");
    }

    [Test]
    public async Task Log_NextDay_StartsANewFile(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new FileLoggerProvider(Logs, _time);
        var logger = sut.CreateLogger("C");
        Write(logger, LogLevel.Information, "today");

        // Act
        _time.Advance(TimeSpan.FromDays(1));
        Write(logger, LogLevel.Information, "tomorrow");

        // Assert
        await Assert.That(Directory.GetFiles(Logs).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal))
            .IsEquivalentTo(["blazeharness-20260310.log", "blazeharness-20260311.log"], CollectionOrdering.Matching);
        var tomorrow = await ReadLogAsync("blazeharness-20260311.log", cancellationToken);
        await Assert.That(tomorrow).Contains("tomorrow");
        await Assert.That(tomorrow).DoesNotContain("today");
        await new FileInfo(Path.Combine(Logs, "blazeharness-20260311.log")).ShouldBeOwnerOnly();
    }

    [Test]
    public async Task Log_FirstEntryOfADay_DeletesFilesPastTheRetentionOnly(CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateDirectory(Logs);
        await File.WriteAllTextAsync(Path.Combine(Logs, "blazeharness-20260303.log"), "old", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(Logs, "blazeharness-20260304.log"), "kept", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(Logs, "other.log"), "not ours", cancellationToken);
        using var sut = new FileLoggerProvider(Logs, _time);

        // Act
        Write(sut.CreateLogger("C"), LogLevel.Information, "now");

        // Assert
        await Assert.That(Directory.GetFiles(Logs).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal))
            .IsEquivalentTo(["blazeharness-20260304.log", "blazeharness-20260310.log", "other.log"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Log_FileAtTheSizeCap_IsNotGrown()
    {
        // Arrange
        Directory.CreateDirectory(Logs);
        var path = Path.Combine(Logs, "blazeharness-20260310.log");
        using (var file = File.Create(path))
        {
            file.SetLength(FileLoggerProvider.MaxFileBytes);
        }

        using var sut = new FileLoggerProvider(Logs, _time);

        // Act
        Write(sut.CreateLogger("C"), LogLevel.Error, "more");

        // Assert
        await Assert.That(new FileInfo(path).Length).IsEqualTo(FileLoggerProvider.MaxFileBytes);
    }

    [Test]
    public async Task Log_ExceptionWithStatusCode_WritesTheStatusAndInnerType(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new FileLoggerProvider(Logs, _time);
        var failure = new InvalidOperationException("outer", new HttpRequestException("echoed body", null, System.Net.HttpStatusCode.TooManyRequests));

        // Act
        Write(sut.CreateLogger("C"), LogLevel.Error, "Failed", failure);

        // Assert
        var text = await ReadLogAsync("blazeharness-20260310.log", cancellationToken);
        await Assert.That(text).Contains("System.Net.Http.HttpRequestException (HTTP 429)");
        await Assert.That(text).DoesNotContain("echoed body");
    }

    [Test]
    public async Task Log_EntryFillsTheFile_WritesOneFullMarkerAndDropsTheRest(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new FileLoggerProvider(Logs, _time);
        var logger = sut.CreateLogger("C");

        // Act
        Write(logger, LogLevel.Information, new string('x', (int)FileLoggerProvider.MaxFileBytes));
        Write(logger, LogLevel.Error, "dropped one");
        Write(logger, LogLevel.Error, "dropped two");

        // Assert
        var text = await ReadLogAsync("blazeharness-20260310.log", cancellationToken);
        await Assert.That(text).DoesNotContain("dropped one");
        await Assert.That(text).DoesNotContain("dropped two");
        await Assert.That(text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(line => line.Contains("Log file is full", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task Log_FolderCannotBeCreated_DoesNotThrow(CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateDirectory(Path.GetDirectoryName(Logs)!);
        await File.WriteAllTextAsync(Logs, "a file where the folder should be", cancellationToken);
        using var sut = new FileLoggerProvider(Logs, _time);

        // Act
        var act = () => Write(sut.CreateLogger("C"), LogLevel.Error, "lost");

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    private static void Write(ILogger logger, LogLevel level, string message, Exception? exception = null)
    {
        logger.Log(level, 0, message, exception, (text, _) => text);
    }

    private async Task<string> ReadLogAsync(string name, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(Path.Combine(Logs, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken);
    }
}
