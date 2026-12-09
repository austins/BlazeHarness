using BlazeHarness.Core.Attachments;

namespace BlazeHarness.Core.Tests.Unit.Attachments;

internal sealed class FileSizeTests
{
    [Test]
    [Arguments(500L, "500 bytes")]
    [Arguments(2048L, "2 KB")]
    [Arguments(1536L, "1.5 KB")]
    [Arguments(3L * 1024 * 1024, "3 MB")]
    public async Task Format_Bytes_ReadsNaturally(long bytes, string expected)
    {
        // Act
        var text = FileSize.Format(bytes);

        // Assert
        await Assert.That(text).IsEqualTo(expected);
    }
}
