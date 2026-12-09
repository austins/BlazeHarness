using BlazeHarness.Core.Web.Content;

namespace BlazeHarness.Core.Tests.Unit.Web.Content;

internal sealed class OfficeMediaTypesTests
{
    [Test]
    [Arguments("application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [Arguments("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [Arguments("application/vnd.openxmlformats-officedocument.presentationml.presentation")]
    [Arguments("APPLICATION/VND.OPENXMLFORMATS-OFFICEDOCUMENT.WORDPROCESSINGML.DOCUMENT")]
    public async Task IsOffice_OfficeType_ReturnsTrue(string mediaType)
    {
        // Act
        var result = OfficeMediaTypes.IsOffice(mediaType);

        // Assert
        await Assert.That(result).IsTrue();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("application/pdf")]
    [Arguments("application/msword")]
    [Arguments("application/zip")]
    public async Task IsOffice_OtherType_ReturnsFalse(string? mediaType)
    {
        // Act
        var result = OfficeMediaTypes.IsOffice(mediaType);

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("application/octet-stream")]
    [Arguments("application/zip")]
    [Arguments("application/x-zip-compressed")]
    [Arguments("Application/Octet-Stream")]
    public async Task IsGenericBinary_GenericType_ReturnsTrue(string? mediaType)
    {
        // Act
        var result = OfficeMediaTypes.IsGenericBinary(mediaType);

        // Assert
        await Assert.That(result).IsTrue();
    }

    [Test]
    [Arguments("text/html")]
    [Arguments("application/pdf")]
    [Arguments("application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    public async Task IsGenericBinary_SpecificType_ReturnsFalse(string mediaType)
    {
        // Act
        var result = OfficeMediaTypes.IsGenericBinary(mediaType);

        // Assert
        await Assert.That(result).IsFalse();
    }
}
