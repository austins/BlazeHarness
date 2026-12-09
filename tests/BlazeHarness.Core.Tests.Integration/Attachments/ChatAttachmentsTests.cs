using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Tests.Integration.Config;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Attachments;

internal sealed class ChatAttachmentsTests : IDisposable
{
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];

    private readonly TempFolder _temp = new("bh-attach-");
    private readonly ChatAttachments _sut;

    public ChatAttachmentsTests()
    {
        _sut = new ChatAttachments(Path.Combine(_temp.Root, "attachments"));
    }

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task SaveAsync_TextFile_KeepsItAndCountsLines(CancellationToken cancellationToken)
    {
        // Act
        var info = await _sut.SaveAsync("notes.md", "one\ntwo\nthree\n");

        // Assert
        await Assert.That(info).Satisfies(i => i is not null && i.Name == "notes.md" && i.MediaType == "text/plain" && i.Size == 14 && i.Lines == 3 && i.Id.Length == 8);
        await Assert.That(_sut.Find(info.Id)).Satisfies(f => f is not null && f.Name == "notes.md" && f.MediaType == "text/plain");
        await Assert.That(await File.ReadAllTextAsync(_sut.Find(info.Id)!.Path, cancellationToken)).IsEqualTo("one\ntwo\nthree\n");
        await new FileInfo(_sut.Find(info.Id)!.Path).ShouldBeOwnerOnly();
    }

    [Test]
    public async Task SaveAsync_PngNamedAsText_IsAnImageWithTheRightExtension()
    {
        // Act
        var info = await _sut.SaveAsync("screenshot.txt", PngHeader);

        // Assert
        await Assert.That(info).Satisfies(i => i is not null && i.Name == "screenshot.png" && i.MediaType == "image/png" && i.Lines == 0 && i.IsImage);
    }

    [Test]
    [Arguments(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0 }, "image/jpeg", "a.jpg")]
    [Arguments(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', 0, 0, 0, 0, 0, 0 }, "image/gif", "a.gif")]
    [Arguments(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 1, 2, 3, 4, (byte)'W', (byte)'E', (byte)'B', (byte)'P' }, "image/webp", "a.webp")]
    public async Task SaveAsync_OtherImageFormats_AreRecognizedFromTheirContent(byte[] content, string mediaType, string name)
    {
        // Act
        var info = await _sut.SaveAsync("a.bin", content);

        // Assert
        await Assert.That((info.MediaType, info.Name)).IsEqualTo((mediaType, name));
    }

    [Test]
    public async Task SaveAsync_LongNameOfATextFileNamedAsAnImage_StaysWithinTheNameLimit()
    {
        // Act
        var info = await _sut.SaveAsync(new string('n', 200) + ".png", "just words");

        // Assert
        await Assert.That(info.Name).Length().IsEqualTo(80);
        await Assert.That(info.Name).EndsWith(".txt");
    }

    [Test]
    public async Task SaveAsync_LongNameOfAnImageWithTheWrongExtension_StaysWithinTheNameLimit()
    {
        // Act
        var info = await _sut.SaveAsync(new string('n', 200) + ".txt", PngHeader);

        // Assert
        await Assert.That(info.Name).Length().IsEqualTo(80);
        await Assert.That(info.Name).EndsWith(".png");
    }

    [Test]
    public async Task SaveAsync_TextNamedAsAnImage_GetsATextExtension()
    {
        // Act
        var info = await _sut.SaveAsync("fake.png", "just words");

        // Assert
        await Assert.That((info.MediaType, info.Name)).IsEqualTo(("text/plain", "fake.png.txt"));
        await Assert.That(_sut.Find(info.Id)!.MediaType).IsEqualTo("text/plain");
    }

    [Test]
    public async Task SaveAsync_BinaryFile_IsRejectedAndLeavesNothingBehind()
    {
        // Act
        Func<Task<AttachmentInfo?>> act = async () => await _sut.SaveAsync("doc.pdf", [(byte)'%', (byte)'P', (byte)'D', (byte)'F', 0, 1, 2, 3, 4, 5, 6, 7]);

        // Assert
        var error = await Assert.That(act).Throws<AttachmentException>();
        await Assert.That(error!.Message).Matches("doc\\.pdf.*Only images");
        await Assert.That(error.Error).IsEqualTo(AttachmentError.Unsupported);
        await Assert.That(Directory.GetFileSystemEntries(_sut.Directory)).IsEmpty();
    }

    [Test]
    public async Task SaveAsync_EmptyFile_IsRejected()
    {
        // Act
        Func<Task<AttachmentInfo?>> act = async () => await _sut.SaveAsync("empty.txt", []);

        // Assert
        var error = await Assert.That(act).Throws<AttachmentException>();
        await Assert.That(error!.Message).Contains("empty");
        await Assert.That(error.Error).IsEqualTo(AttachmentError.Empty);
    }

    [Test]
    public async Task SaveAsync_FileOverTheLimit_IsRejectedAndLeavesNothingBehind()
    {
        // Act
        Func<Task<AttachmentInfo?>> act = async () => await _sut.SaveAsync("big.txt", new byte[ChatAttachments.MaxFileBytes + 1]);

        // Assert
        var error = await Assert.That(act).Throws<AttachmentException>();
        await Assert.That(error!.Message).Contains("larger than 20 MB");
        await Assert.That(error.Error).IsEqualTo(AttachmentError.TooLarge);
        await Assert.That(Directory.GetFileSystemEntries(_sut.Directory)).IsEmpty();
    }

    [Test]
    [Arguments("../../etc/passwd", "passwd")]
    [Arguments("C:\\Users\\me\\notes.txt", "notes.txt")]
    [Arguments("a/b/c.txt", "c.txt")]
    [Arguments("", "file")]
    [Arguments("  ..  ", "file")]
    [Arguments("bad\u0001name.txt", "bad_name.txt")]
    public async Task SaveAsync_ClientSuppliedName_NeverBecomesAPath(string given, string expected)
    {
        // Act
        var info = await _sut.SaveAsync(given, "text");

        // Assert
        await Assert.That(info.Name).IsEqualTo(expected);
        await Assert.That(Path.GetDirectoryName(_sut.Find(info.Id)!.Path)).IsEqualTo(_sut.Directory);
    }

    [Test]
    public async Task SaveAsync_VeryLongName_IsShortenedKeepingTheExtension()
    {
        // Act
        var info = await _sut.SaveAsync(new string('a', 300) + ".txt", "text");

        // Assert
        await Assert.That(info.Name).Length().IsEqualTo(80);
        await Assert.That(info.Name).EndsWith(".txt");
    }

    [Test]
    [Arguments("../x")]
    [Arguments("ab")]
    [Arguments("zzzzzzzz")]
    [Arguments("ABCDEF12")]
    [Arguments("*")]
    [Arguments(null)]
    public async Task Find_InvalidId_ReturnsNull(string? id)
    {
        // Act
        var file = _sut.Find(id);

        // Assert
        await Assert.That(file).IsNull();
    }

    [Test]
    public async Task Find_WellFormedUnknownId_ReturnsNull()
    {
        // Arrange
        await _sut.SaveAsync("a.txt", "x");

        // Act
        var file = _sut.Find("0123abcd");

        // Assert
        await Assert.That(file).IsNull();
    }
}
