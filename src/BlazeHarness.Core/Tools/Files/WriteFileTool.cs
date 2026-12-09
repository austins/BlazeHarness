using BlazeHarness.Core.Config;
using BlazeHarness.Core.Diff;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace BlazeHarness.Core.Tools.Files;

/// <summary>
/// Creates a file or replaces its whole content.
/// </summary>
public sealed class WriteFileTool : ITool, IPreviewsChange
{
    /// <summary>
    /// The name of the tool.
    /// </summary>
    public const string ToolName = "write_file";

    /// <summary>
    /// The argument that names the file.
    /// </summary>
    public const string PathArgument = "path";

    /// <summary>
    /// The argument that holds the new content of the file.
    /// </summary>
    public const string ContentArgument = "content";

    /// <summary>
    /// The largest file, and the longest new content, that a preview compares.
    /// </summary>
    internal const int MaxPreviewCharacters = 1024 * 1024;

    /// <summary>
    /// The most lines a preview may have; a larger change is shown as the new content instead.
    /// </summary>
    internal const int MaxPreviewLines = 5000;

    private const int SampleBytes = 8192;

    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <inheritdoc />
    public string Name => ToolName;

    /// <inheritdoc />
    public string Description =>
        "Create a file inside the working folder, or replace an existing file completely. Missing folders are created. " +
        "To change part of an existing file, use edit_file instead. " +
        "For very large files, write an initial version or structure first and expand it with edit_file rather than sending one huge call. " +
        "A file that uses CRLF line endings keeps them when the new content uses plain line feeds.";

    /// <inheritdoc />
    public string InputSchema => """
        {
          "type": "object",
          "properties": {
            "path": { "type": "string", "description": "The file path, relative to the working folder." },
            "content": { "type": "string", "description": "The complete new content of the file." }
          },
          "required": ["path", "content"]
        }
        """;

    /// <inheritdoc />
    public bool IsReadOnly => false;

    /// <inheritdoc />
    public IReadOnlyList<string> PathArguments { get; } = [PathArgument];

    /// <inheritdoc />
    public TimeSpan Timeout { get; } = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public string Summarize(JsonElement arguments)
    {
        return ToolSupport.Text(arguments, PathArgument);
    }

    /// <inheritdoc />
    public Task<ToolResult> ExecuteAsync(ToolArguments arguments, ToolContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(context);

        var content = arguments.RequiredString(ContentArgument);
        if (!context.TryResolve(arguments.RequiredString(PathArgument), out var full, out var error))
        {
            return Task.FromResult(ToolResult.Error(error));
        }

        if (ToolSupport.FolderInsteadOfFile(context, full) is { } folder)
        {
            return Task.FromResult(ToolResult.Error(folder));
        }

        var existed = File.Exists(full);
        var keepBom = existed && StartsWithUtf8Bom(full);
        var text = existed && !content.Contains('\r', StringComparison.Ordinal) && UsesCrlf(full)
            ? content.Replace("\n", "\r\n", StringComparison.Ordinal)
            : content;
        var bytes = Utf8WithoutBom.GetBytes(text);
        if (keepBom)
        {
            bytes = [.. Encoding.UTF8.GetPreamble(), .. bytes];
        }

        AtomicFile.Write(full, bytes);
        var lines = 0;
        if (content.Length > 0)
        {
            lines = content.Count(c => c == '\n');
            if (!content.EndsWith('\n', StringComparison.Ordinal))
            {
                lines++;
            }
        }

        return Task.FromResult(ToolResult.Ok(string.Create(
            CultureInfo.InvariantCulture,
            $"{(existed ? "Replaced" : "Created")} {context.Relative(full)} ({lines} lines, {bytes.Length} bytes).")));
    }

    /// <inheritdoc />
    IReadOnlyList<DiffLine>? IPreviewsChange.PreviewChange(ToolArguments arguments, ToolContext context)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(context);

        var content = arguments.RequiredString(ContentArgument);
        if (content.Length > MaxPreviewCharacters
            || !context.TryResolve(arguments.RequiredString(PathArgument), out var full, out _)
            || Directory.Exists(full))
        {
            return null;
        }

        var old = string.Empty;
        if (File.Exists(full))
        {
            if (new FileInfo(full).Length > MaxPreviewCharacters || ToolSupport.LooksBinary(full))
            {
                return null;
            }

            old = File.ReadAllText(full, Encoding.UTF8);
        }

        var lines = LineDiff.Compare(old, content);
        return lines.Count > MaxPreviewLines ? null : lines;
    }

    private static bool UsesCrlf(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[SampleBytes];
        var read = stream.Read(buffer);
        var first = buffer.AsSpan(0, read).IndexOf((byte)'\n');
        return first > 0 && buffer[first - 1] == '\r';
    }

    private static bool StartsWithUtf8Bom(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> head = stackalloc byte[3];
        return stream.Read(head) == 3 && head.SequenceEqual(Encoding.UTF8.GetPreamble());
    }
}
