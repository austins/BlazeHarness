using BlazeHarness.Core.Config;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Config;

internal sealed class JsonFileStoreLoggingTests : IDisposable
{
    private const string Secret = "sk-SECRET-config-value";

    private readonly TempFolder _temp = new("bh-store-leak-");

    [Test]
    public async Task Current_CorruptFileHoldingASecret_LogsWithoutTheSecret(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(_temp.Root, "config.json");
        await File.WriteAllTextAsync(path, $$"""{"apiKey": "{{Secret}}", broken""", cancellationToken);
        var logger = Mock.Logger<JsonFileStore<Dictionary<string, string>>>();

        // Act
        using var sut = new JsonFileStore<Dictionary<string, string>>(path, logger, TimeProvider.System, watch: false);

        // Assert
        await Assert.That(logger.Entries).IsNotEmpty();
        await Assert.That(logger.Entries).All(e => !e.Message.Contains(Secret, StringComparison.Ordinal) && (e.Exception == null || !e.Exception.ToString().Contains(Secret, StringComparison.Ordinal)));
    }

    public void Dispose()
    {
        _temp.Dispose();
    }
}
