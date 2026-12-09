using BlazeHarness.Core.Tools.Files;

namespace BlazeHarness.Core.Tests.Unit.Tools.Files;

internal sealed class ReadFileToolTests
{
    [Test]
    public async Task ReadLines_PageLimit_DoesNotReadPastTheLookahead(CancellationToken cancellationToken)
    {
        // Arrange
        var reader = TextReader.Mock();
        var reads = 0;
        reader.Read(Any<char[]>(), Any<int>(), Any<int>()).Returns((char[] buffer, int index, int count) =>
        {
            if (++reads > 1)
            {
                throw new InvalidOperationException("The unread tail must not be scanned.");
            }

            const string Text = "first\nnext\n";
            Text.CopyTo(0, buffer, index, Text.Length);
            return Text.Length;
        });

        // Act
        var result = ReadFileTool.ReadLines("data.txt", reader.Object, 1, 1, cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo("first\n[Showing lines 1-1. Call again with offset=2 to continue.]");
        await Assert.That(reads).IsEqualTo(1);
    }
}
