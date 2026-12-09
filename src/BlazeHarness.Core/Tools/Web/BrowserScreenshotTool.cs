using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Config;
using BlazeHarness.Core.Web.Browser;
using Microsoft.Extensions.AI;
using System.Text.Json;

namespace BlazeHarness.Core.Tools.Web;

/// <summary>
/// Captures a picture of the page the browser has open and shows it to the user in the chat,
/// and to the model when it accepts images, optionally also saving a copy into the working folder.
/// </summary>
/// <remarks>
/// A picture larger than <see cref="ImageFiles.MaxViewableBytes"/> is not attached to the model result; the model reads the page through <c>browser_snapshot</c>.
/// </remarks>
public sealed class BrowserScreenshotTool : ITool, ICallPermissions
{
    /// <summary>
    /// The name the model calls the tool by.
    /// </summary>
    public const string ToolName = "browser_screenshot";

    /// <summary>
    /// The name of the argument that holds the optional path of the picture.
    /// </summary>
    public const string PathArgument = "path";

    private readonly IBrowserEngine _engine;
    private readonly string _chatId;

    internal BrowserScreenshotTool(IBrowserEngine engine, string chatId)
    {
        _engine = engine;
        _chatId = chatId;
    }

    /// <inheritdoc />
    public string Name => ToolName;

    /// <inheritdoc />
    public string Description =>
        "Capture a PNG picture of the page browser_navigate opened and show it in the chat for the user. " +
        "If you can view images, the picture follows the result so you can check the layout; read text and find elements with browser_snapshot. " +
        "Leave path out for visual checks; pass path only when you also want to save the PNG file in the working folder.";

    /// <inheritdoc />
    public string InputSchema => """
        {
          "type": "object",
          "properties": {
            "path": { "type": "string", "description": "Optional PNG file to also save in the working folder, relative to the working folder, such as screenshots/home.png. Omit it to show the picture in the chat without writing a file." },
            "full_page": { "type": "boolean", "description": "Capture the whole page rather than what fits the window. Defaults to false." }
          }
        }
        """;

    /// <inheritdoc />
    public bool IsReadOnly => false;

    /// <inheritdoc />
    public IReadOnlyList<string> PathArguments { get; } = [PathArgument];

    /// <inheritdoc />
    public TimeSpan Timeout { get; } = TimeSpan.FromSeconds(60);

    /// <inheritdoc />
    public bool IsReadOnlyCall(JsonElement arguments)
    {
        return string.IsNullOrWhiteSpace(ToolSupport.Text(arguments, PathArgument));
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetCallPathArguments(JsonElement arguments)
    {
        return IsReadOnlyCall(arguments) ? [] : PathArguments;
    }

    /// <inheritdoc />
    public string Summarize(JsonElement arguments)
    {
        return ToolSupport.Text(arguments, PathArgument);
    }

    /// <inheritdoc />
    public async Task<ToolResult> ExecuteAsync(ToolArguments arguments, ToolContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(context);

        var path = arguments.OptionalString(PathArgument);
        string? full = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            if (!context.TryResolve(path, out full, out var error))
            {
                return ToolResult.Error(error);
            }

            if (ToolSupport.FolderInsteadOfFile(context, full) is { } folder)
            {
                return ToolResult.Error(folder);
            }

            if (!string.Equals(Path.GetExtension(full), ".png", StringComparison.OrdinalIgnoreCase))
            {
                return ToolResult.Error("The picture is a PNG, so the file name has to end in .png.");
            }
        }

        try
        {
            var png = await _engine.ScreenshotAsync(_chatId, arguments.OptionalBool("full_page"), cancellationToken);
            if (full is not null)
            {
                AtomicFile.Write(full, png);
                var saved = $"Saved {context.Relative(full)} ({FileSize.Format(png.Length)}) and showed it to the user.";
                return png.Length > ImageFiles.MaxViewableBytes
                    ? ToolResult.Ok(saved + " It is too large to show you; capture the window rather than the full page to see it.")
                    : ToolResult.WithImage(saved, new DataContent(png, "image/png"));
            }

            if (png.Length > ImageFiles.MaxViewableBytes)
            {
                return ToolResult.Ok($"Captured the page ({FileSize.Format(png.Length)}), which is too large to show you or keep in the chat; capture the window rather than the full page, or pass path to save it to a file.");
            }

            return ToolResult.WithImage($"Captured the page ({FileSize.Format(png.Length)}) and showed it to the user.", new DataContent(png, "image/png"));
        }
        catch (BrowserException ex)
        {
            return ToolResult.Error(ex.Message);
        }
    }
}
