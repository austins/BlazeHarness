using BlazeHarness.Core.Tools;

namespace BlazeHarness.Core.Tests.Unit.Tools;

internal sealed class ToolSupportTests
{
    [Test]
    [Arguments(new byte[] { 0xEF, 0xBB, 0xBF, 0x61 })]
    [Arguments(new byte[] { 0xFF, 0xFE, 0x61, 0x00 })]
    [Arguments(new byte[] { 0xFE, 0xFF, 0x00, 0x61 })]
    [Arguments(new byte[] { 0x00, 0x00, 0xFE, 0xFF, 0x00, 0x00, 0x00, 0x61 })]
    public async Task LooksBinary_TextWithAByteOrderMark_IsText(byte[] bytes)
    {
        // Act
        var result = ToolSupport.LooksBinary(bytes);

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task LooksBinary_ZeroByteWithoutAByteOrderMark_IsBinary()
    {
        // Act
        var result = ToolSupport.LooksBinary([0x61, 0x00, 0x62]);

        // Assert
        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task LooksBinary_ZeroByteBeyondTheSample_IsText()
    {
        // Arrange
        var bytes = new byte[9000];
        Array.Fill(bytes, (byte)'a');
        bytes[8500] = 0;

        // Act
        var result = ToolSupport.LooksBinary(bytes);

        // Assert
        await Assert.That(result).IsFalse();
    }
}
