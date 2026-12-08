using BlazeHarness.Core.Chats.Titles;
using BlazeHarness.Core.Config;
using BlazeHarness.Core.Folders;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Text.Json;

namespace BlazeHarness.Core.Chats;

/// <summary>
/// The chats on disk: one folder each under the chats directory, with an in-memory index of their metadata.
/// </summary>
/// <remarks>
/// <para>
/// The index is read once at startup, then kept in step with every change made through the store.
/// Metadata files are written atomically, and a delete moves the folder aside before removing it,
/// so a crash cannot leave a half-deleted chat that still shows up.
/// </para>
/// <para>
/// Members are safe to call from any thread. <see cref="Changed"/> is raised on the thread that made the change.
/// </para>
/// </remarks>
public sealed partial class ChatStore : IDisposable
{
    private const string MetadataFile = "chat.json";
    private const string LogFile = "messages.jsonl";
    private const string TrashPrefix = ".trash-";

    private readonly AppPaths _paths;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger<ChatStore> _logger;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, ChatInfo> _index = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ChatLog> _logs = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatStore"/> class and loads the index.
    /// </summary>
    /// <param name="paths">Resolves the chats directory.</param>
    /// <param name="loggers">Creates loggers for the store and its message logs.</param>
    /// <param name="time">The clock for timestamps.</param>
    public ChatStore(AppPaths paths, ILoggerFactory loggers, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(loggers);
        ArgumentNullException.ThrowIfNull(time);
        _paths = paths;
        _loggers = loggers;
        _logger = loggers.CreateLogger<ChatStore>();
        _time = time;
        LoadIndex();
    }

    /// <summary>
    /// Raised after a chat is created, changed or deleted.
    /// </summary>
    public event EventHandler<ChatStoreChangedEventArgs>? Changed;

    /// <summary>
    /// Gets the app's folders.
    /// </summary>
    public AppPaths Paths => _paths;

    /// <summary>
    /// Get chats, newest activity first.
    /// </summary>
    /// <param name="titleFilter">Keep only chats whose title contains this text, ignoring case; null or blank keeps all.</param>
    /// <returns>The matching chats.</returns>
    public IReadOnlyList<ChatInfo> List(string? titleFilter = null)
    {
        var all = _index.Values.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(titleFilter))
        {
            var filter = titleFilter.Trim();
            all = all.Where(s => s.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase));
        }

        return [.. all.OrderByDescending(s => s.UpdatedAt).ThenBy(s => s.Id, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Find a chat.
    /// </summary>
    /// <param name="id">The chat id.</param>
    /// <returns>The chat, or null when there is none with that id.</returns>
    public ChatInfo? Find(string id)
    {
        return _index.GetValueOrDefault(id);
    }

    /// <summary>
    /// Get the folder a chat's confined shell commands keep their home and temporary files in.
    /// </summary>
    /// <param name="id">The chat id.</param>
    /// <returns>The folder path, which may not exist yet.</returns>
    public string ShellDirectory(string id)
    {
        return _paths.ChatShellDirectory(id);
    }

    /// <summary>
    /// Get the folder where a chat without a folder works: the model's working directory and the only place it may write there.
    /// </summary>
    /// <param name="id">The chat id.</param>
    /// <returns>The folder path, which may not exist yet.</returns>
    public string OutputsDirectory(string id)
    {
        return _paths.ChatOutputsDirectory(id);
    }

    /// <summary>
    /// Get the folder a chat keeps its attached files in.
    /// </summary>
    /// <param name="id">The chat id.</param>
    /// <returns>The full path.</returns>
    public string AttachmentsDirectory(string id)
    {
        return _paths.ChatAttachmentsDirectory(id);
    }

    /// <summary>
    /// Get the message log of a chat.
    /// </summary>
    /// <remarks>
    /// The same instance is returned for a chat every time, so appends from different callers stay serialized.
    /// </remarks>
    /// <param name="id">The chat id.</param>
    /// <returns>The log, which is created on disk on its first append.</returns>
    public ChatLog GetLog(string id)
    {
        return _logs.GetOrAdd(id, key => new ChatLog(Path.Combine(_paths.ChatDirectory(key), LogFile), _loggers.CreateLogger<ChatLog>()));
    }

    /// <summary>
    /// Create a new, empty chat.
    /// </summary>
    /// <param name="folderPath">The folder the chat works in, or null for none.</param>
    /// <param name="cancellationToken">A token to cancel the write.</param>
    /// <returns>The new chat.</returns>
    public async Task<ChatInfo> CreateAsync(string? folderPath = null, CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var info = new ChatInfo
        {
            Id = Guid.CreateVersion7().ToString("N"),
            CreatedAt = now,
            UpdatedAt = now,
            FolderPath = folderPath,
        };

        await _lock.WaitAsync(cancellationToken);
        try
        {
            await WriteAsync(info, cancellationToken);
            _index[info.Id] = info;
        }
        finally
        {
            _lock.Release();
        }

        RaiseChanged(info.Id);
        return info;
    }

    /// <summary>
    /// Change a chat's metadata.
    /// </summary>
    /// <param name="id">The chat id.</param>
    /// <param name="mutate">Returns the new metadata from the current one. The id cannot be changed.</param>
    /// <param name="touch">Whether to set <see cref="ChatInfo.UpdatedAt"/> to now, so the chat moves to the top of the list.</param>
    /// <param name="cancellationToken">A token to cancel the write.</param>
    /// <returns>The updated chat, or null when it no longer exists.</returns>
    public async Task<ChatInfo?> UpdateAsync(string id, Func<ChatInfo, ChatInfo> mutate, bool touch = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        ChatInfo updated;
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (!_index.TryGetValue(id, out var current))
            {
                return null;
            }

            updated = mutate(current) with { Id = id };
            if (touch)
            {
                updated = updated with { UpdatedAt = _time.GetUtcNow() };
            }

            await WriteAsync(updated, cancellationToken);
            _index[id] = updated;
        }
        finally
        {
            _lock.Release();
        }

        RaiseChanged(id);
        return updated;
    }

    /// <summary>
    /// Move every chat that works in one folder to another folder, or detach them from any folder.
    /// </summary>
    /// <param name="oldPath">The folder the chats currently work in.</param>
    /// <param name="newPath">The folder to move them to, or null to detach them.</param>
    /// <param name="cancellationToken">A token to cancel before the first write; once begun, every chat is moved, so none is left behind in the old folder.</param>
    /// <returns>The number of chats that were changed.</returns>
    public async Task<int> RepointFolderAsync(string oldPath, string? newPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var moved = 0;
        var ids = _index.Values.Where(s => s.HomeFolder is { } path && FolderPaths.Comparer.Equals(path, oldPath)).Select(s => s.Id).ToList();
        foreach (var id in ids)
        {
            // A worktree chat keeps working in its worktree, which stays valid while the repository moves or leaves the list.
            var updated = await UpdateAsync(id, s => s.Worktree is { } worktree ? s with { Worktree = worktree with { RepositoryPath = newPath ?? worktree.RepositoryPath } } : s with { FolderPath = newPath }, cancellationToken: CancellationToken.None);
            moved += updated is null ? 0 : 1;
        }

        return moved;
    }

    /// <summary>
    /// Rename a chat to a title the user chose, which generated titles never replace.
    /// </summary>
    /// <param name="id">The chat id.</param>
    /// <param name="title">The new title; surrounding white space is trimmed.</param>
    /// <param name="cancellationToken">A token to cancel the write.</param>
    /// <returns>The updated chat, or null when it no longer exists.</returns>
    public Task<ChatInfo?> RenameAsync(string id, string title, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(title);
        var trimmed = title.Trim();
        return UpdateAsync(id, s => s with { Title = trimmed, TitleSource = TitleSource.User }, touch: false, cancellationToken);
    }

    /// <summary>
    /// Delete a chat and everything stored for it.
    /// </summary>
    /// <remarks>
    /// The folder is renamed first and removed after, so a crash in between leaves no chat that looks half deleted.
    /// Files the model created in the user's own folders are never touched.
    /// </remarks>
    /// <param name="id">The chat id.</param>
    /// <param name="cancellationToken">A token to cancel the wait for the store.</param>
    /// <returns>A task that completes when the chat is gone.</returns>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        var directory = _paths.ChatDirectory(id);

        string? trash = null;
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_logs.TryRemove(id, out var log))
            {
                log.Dispose();
            }

            // Move before touching the index, so a failed move leaves the chat listed.
            if (Directory.Exists(directory))
            {
                trash = Path.Combine(_paths.ChatsDirectory, TrashPrefix + Guid.NewGuid().ToString("N")[..8]);
                Directory.Move(directory, trash);
            }

            _index.TryRemove(id, out _);
        }
        finally
        {
            _lock.Release();
        }

        if (trash is not null)
        {
            RemoveTrash(trash);
        }

        RaiseChanged(id);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var log in _logs.Values)
        {
            log.Dispose();
        }

        _lock.Dispose();
    }

    private void LoadIndex()
    {
        var root = _paths.ChatsDirectory;
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(directory);
            if (name.StartsWith(TrashPrefix, StringComparison.Ordinal))
            {
                RemoveTrash(directory);
                continue;
            }

            try
            {
                var info = JsonSerializer.Deserialize<ChatInfo>(File.ReadAllText(Path.Combine(directory, MetadataFile)), JsonDefaults.Options);
                if (info is not null)
                {
                    _index[name] = info with { Id = name };
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                LogUnreadableChat(ex, name);
            }
        }
    }

    private Task WriteAsync(ChatInfo info, CancellationToken cancellationToken)
    {
        var path = Path.Combine(_paths.ChatDirectory(info.Id), MetadataFile);
        return AtomicFile.WriteAllOwnerOnlyTextAsync(path, JsonSerializer.Serialize(info, JsonDefaults.Options), cancellationToken);
    }

    private void RemoveTrash(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogTrashNotRemoved(ex, Path.GetFileName(directory));
        }
    }

    private void RaiseChanged(string id)
    {
        Changed?.Invoke(this, new ChatStoreChangedEventArgs(id));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping chat {Chat}: its metadata could not be read.")]
    private partial void LogUnreadableChat(Exception ex, string chat);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove the deleted chat folder {Folder}; it will be retried at the next start.")]
    private partial void LogTrashNotRemoved(Exception ex, string folder);
}
