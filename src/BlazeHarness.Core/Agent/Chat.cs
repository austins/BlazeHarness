using BlazeHarness.Core.Agent.Questions;
using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Chats;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Compaction;
using BlazeHarness.Core.Folders;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Providers;
using BlazeHarness.Core.Skills;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Shell;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Concurrent;
using System.Text.Json;

namespace BlazeHarness.Core.Agent;

/// <summary>
/// A conversation with a model: the messages the UI shows, the history sent to the model, and the running reply.
/// </summary>
/// <remarks>
/// <para>
/// The provider, model and level are chosen per message, so they can change in the middle of a chat.
/// The history holds plain messages only, so any model can continue it, and thinking text is never sent back.
/// </para>
/// <para>
/// A chat does not belong to a UI. A reply runs on the thread pool, so it carries on when the page that
/// started it is closed, and any number of pages can read <see cref="Entries"/> and listen to <see cref="Changed"/>.
/// <see cref="Changed"/> is raised on whatever thread made the change, so a UI must marshal to its own context.
/// Only one reply runs at a time.
/// </para>
/// <para>
/// With a <see cref="ChatLog"/>, every message is saved as it arrives, in batches rather than per token.
/// </para>
/// </remarks>
public sealed partial class Chat : IDisposable, IToolApprover, IRunInbox, IUserAsker, IToolImageKeeper
{
    /// <summary>
    /// How long a tool call waits for an answer before it is denied, so a turn nobody is watching ends by itself.
    /// </summary>
    public static readonly TimeSpan ApprovalTimeout = TimeSpan.FromMinutes(30);

    /// <summary>
    /// The placeholder for a reply that ended without content.
    /// </summary>
    /// <remarks>This keeps consecutive user messages apart, as strict chat templates require.</remarks>
    internal const string EmptyReplyText = "(No reply was produced.)";

    private static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(250);

    private readonly Lock _gate = new();
    private readonly Func<ChatTarget, CancellationToken, Task<IChatClient>> _clientFactory;
    private readonly IChatLog? _log;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly List<ChatEntry> _entries = [];
    private readonly List<ChatMessage> _history = [];
    private readonly List<QueuedMessage> _queued = [];
    private readonly List<(string Text, ChatSource Source)> _incoming = [];
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ApprovalChoice>> _approvals = new(StringComparer.Ordinal);
    private readonly TodoCache _todoCache = new();
    private IReadOnlyList<ChatEntry> _snapshot = [];
    private ChatSource? _takenSource;
    private ProjectContext? _project;
    private SkillSet? _skills;
    private ToolSetup _setup = new(null, null);
    private Func<CancellationToken, Task<IReadOnlyList<ITool>>>? _extraTools;
    private ChatAttachments? _attachments;
    private Action? _stop;
    private Action? _steerQueued;
    private ModelConfig? _replyModel;
    private long _runId;
    private bool _replying;
    private bool _closed;
    private bool _held;

    /// <summary>
    /// Initializes a new instance of the <see cref="Chat"/> class.
    /// </summary>
    /// <param name="clientFactory">Creates the chat client for a target. The chat disposes the client after each reply.</param>
    /// <param name="time">The clock for timestamps and save batching.</param>
    /// <param name="log">Where messages are saved, or null to keep the conversation in memory only.</param>
    /// <param name="logger">The logger for save failures.</param>
    public Chat(
        Func<ChatTarget, CancellationToken, Task<IChatClient>> clientFactory,
        TimeProvider time,
        IChatLog? log = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(clientFactory);
        ArgumentNullException.ThrowIfNull(time);
        _clientFactory = clientFactory;
        _log = log;
        _time = time;
        _logger = logger ?? NullLogger.Instance;
        BackgroundShells = new BackgroundShells(time);
        BackgroundShells.Changed += (_, _) => RaiseChanged();
    }

    /// <summary>
    /// Raised whenever an entry or the running state changes, on the thread that made the change.
    /// </summary>
    public event EventHandler? Changed;

    /// <inheritdoc />
    event Action? IRunInbox.SteerQueued
    {
        add
        {
            lock (_gate)
            {
                _steerQueued += value;
            }
        }

        remove
        {
            lock (_gate)
            {
                _steerQueued -= value;
            }
        }
    }

    /// <summary>
    /// Gets the commands the agent started in the background, which end when the chat is disposed.
    /// </summary>
    public BackgroundShells BackgroundShells { get; }

    /// <summary>
    /// Gets the messages in order, as a snapshot that stays valid while the conversation grows.
    /// </summary>
    public IReadOnlyList<ChatEntry> Entries => Volatile.Read(ref _snapshot);

    /// <summary>
    /// Gets the agent's to-do list, which is the one the last successful <c>update_todos</c> call set.
    /// </summary>
    /// <remarks>
    /// It is read from the messages each time, so it follows a rewind, an edit and a restored chat without being saved on its own.
    /// </remarks>
    public TodoList Todos => TodoList.FromCached(Entries, _todoCache);

    /// <summary>
    /// Gets or sets the project instructions sent to the model as a system message, or null for none.
    /// </summary>
    /// <remarks>
    /// A reply reads this once when it starts, so changing it never alters a reply that is running.
    /// </remarks>
    public ProjectContext? Project
    {
        get
        {
            return Volatile.Read(ref _project);
        }

        set
        {
            Volatile.Write(ref _project, value);
            RaiseChanged();
        }
    }

    /// <summary>
    /// Gets or sets the skills the chat offers the model, or null for none.
    /// </summary>
    /// <remarks>
    /// They are listed in the system prompt and loaded with the <c>load_skill</c> tool, so they only apply while the chat has tools.
    /// A reply reads this once when it starts, so changing it never alters a reply that is running.
    /// </remarks>
    public SkillSet? Skills
    {
        get
        {
            return Volatile.Read(ref _skills);
        }

        set
        {
            Volatile.Write(ref _skills, value);
            RaiseChanged();
        }
    }

    /// <summary>
    /// Gets or sets where the chat's attached files are kept, or null when it can't take attachments.
    /// </summary>
    /// <remarks>
    /// Set it before <see cref="Restore"/>, because rebuilding the history reads the attached files.
    /// </remarks>
    public ChatAttachments? Attachments
    {
        get => Volatile.Read(ref _attachments);
        set => Volatile.Write(ref _attachments, value);
    }

    /// <summary>
    /// Gets or sets the base system prompt that comes before the project instructions, or null for none.
    /// </summary>
    /// <remarks>
    /// A reply reads this once when it starts, so changing it never alters a reply that is running.
    /// Use <see cref="UseTools"/> to change it together with <see cref="Tools"/>.
    /// </remarks>
    public string? BasePrompt
    {
        get => Volatile.Read(ref _setup).BasePrompt;
        set => UpdateSetup(current => current with { BasePrompt = value });
    }

    /// <summary>
    /// Gets the permission check for this chat's tool calls, with the chat's settings and approvals it remembers.
    /// </summary>
    public PermissionEngine Permissions { get; } = new();

    /// <summary>
    /// Gets or sets the tools the model may call, or null for none.
    /// </summary>
    /// <remarks>
    /// A reply reads this once when it starts, so changing it never alters a reply that is running.
    /// Use <see cref="UseTools"/> to change it together with <see cref="BasePrompt"/>.
    /// </remarks>
    public ToolSet? Tools
    {
        get => Volatile.Read(ref _setup).Tools;
        set => UpdateSetup(current => current with { Tools = value });
    }

    /// <summary>
    /// Gets or sets where the tools that come and go between replies, such as MCP tools, are asked for.
    /// </summary>
    /// <remarks>
    /// A reply asks once when it starts and keeps those tools until it ends, so the list the model sees never changes within a reply.
    /// The tools are added to <see cref="Tools"/>, and are not offered when that is null.
    /// </remarks>
    public Func<CancellationToken, Task<IReadOnlyList<ITool>>>? ExtraTools
    {
        get => Volatile.Read(ref _extraTools);
        set => Volatile.Write(ref _extraTools, value);
    }

    /// <summary>
    /// Gets or sets where the way summaries are written is asked for each time a conversation is compacted, or null to always use the model.
    /// </summary>
    public Func<CompactionMode>? CompactionModeSource { get; set; }

    /// <summary>
    /// Gets or sets where the user's custom instructions are asked for each time the system prompt is built, or null for none.
    /// </summary>
    /// <remarks>
    /// The text is added after the base prompt and before the project instructions, so a change reaches the next reply of an open chat.
    /// </remarks>
    public Func<string?>? CustomInstructionsSource { get; set; }

    /// <summary>
    /// Gets a value indicating whether a reply is being produced.
    /// </summary>
    public bool IsRunning => Volatile.Read(ref _stop) is not null;

    /// <summary>
    /// Gets a value indicating whether a reply is being produced, which is when <see cref="Queue(string, QueueMode)"/> accepts a message.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="IsRunning"/>, it is false while the chat is only being compacted.
    /// </remarks>
    public bool IsReplying
    {
        get
        {
            lock (_gate)
            {
                return _replying;
            }
        }
    }

    /// <summary>
    /// Gets the identifier of the reply currently being produced, or 0 when no reply is running.
    /// </summary>
    public long ActiveRunId
    {
        get
        {
            lock (_gate)
            {
                return _replying ? _runId : 0;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the last reply failed, was stopped or was interrupted, or ended right after a message that was added to it, so it can be retried.
    /// </summary>
    public bool CanRetry => !IsRunning && Entries is [.., { Role: var role, Status: var status, Origin: var origin }]
        && (role == ChatRole.Assistant ? status is EntryStatus.Failed or EntryStatus.Cancelled or EntryStatus.Interrupted : role == ChatRole.User && origin is not null);

    /// <inheritdoc />
    bool IRunInbox.HasPendingSteer
    {
        get
        {
            lock (_gate)
            {
                return !IsWaitingForUser && _queued.Exists(m => m.Mode == QueueMode.Steer);
            }
        }
    }

    /// <summary>
    /// Gets the number of subscribers currently attached to <see cref="Changed"/>.
    /// </summary>
    internal int ListenerCount
    {
        get
        {
            var count = 0;
            foreach (var _ in Delegate.EnumerateInvocationList(Changed))
            {
                count++;
            }

            return count;
        }
    }

    /// <summary>
    /// Get a copy of the messages that are sent to the model.
    /// </summary>
    /// <returns>The messages, oldest first.</returns>
#pragma warning disable CA1024 // A property that copies a collection breaks S2365, and the copy has to be visible in the name.
    public IReadOnlyList<ChatMessage> GetHistory()
#pragma warning restore CA1024
    {
        lock (_gate)
        {
            return [.. _history];
        }
    }

    /// <summary>
    /// Get a copy of the messages that wait to be added to the running reply.
    /// </summary>
    /// <remarks>
    /// After a reply that was stopped or failed, what was still waiting stays here until <see cref="TakeQueued"/> takes it.
    /// </remarks>
    /// <returns>The waiting messages, oldest first.</returns>
#pragma warning disable CA1024 // A property that copies a collection breaks S2365, and the copy has to be visible in the name.
    public IReadOnlyList<QueuedMessage> GetQueued()
#pragma warning restore CA1024
    {
        lock (_gate)
        {
            return [.. _queued];
        }
    }

    /// <summary>
    /// Set the tools and the base system prompt in one step, so a reply never sees the tools of one with the prompt of the other.
    /// </summary>
    /// <param name="tools">The tools the model may call, or null for none.</param>
    /// <param name="basePrompt">The base system prompt, or null for none.</param>
    public void UseTools(ToolSet? tools, string? basePrompt)
    {
        Volatile.Write(ref _setup, new ToolSetup(tools, basePrompt));
    }

    /// <summary>
    /// Rebuild the conversation from a saved log.
    /// </summary>
    /// <remarks>
    /// A reply with no end event was cut off, so it is shown as <see cref="EntryStatus.Interrupted"/> with the text that was saved,
    /// and so is a reply whose tool calls had not all finished. Those calls are shown as <see cref="ToolCallStatus.Interrupted"/>.
    /// Rewound messages are dropped, as they were when the log was written.
    /// </remarks>
    /// <param name="events">The events read from the log, in order.</param>
    /// <exception cref="InvalidOperationException">The chat already has messages or is running.</exception>
    public void Restore(IReadOnlyList<ChatEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        lock (_gate)
        {
            EnsureRestorable();
        }

        // Rebuilding the history reads the attached files, so it happens before the lock is taken.
        var entries = ChatReplay.Replay(events);
        List<ChatMessage> history = [];
        foreach (var entry in entries)
        {
            entry.HistoryIndex = history.Count;
            AppendHistory(history, entry, Attachments);
        }

        lock (_gate)
        {
            EnsureRestorable();
            _entries.AddRange(entries);
            _history.AddRange(history);
            RefreshCompaction();
            _compactedAfter = _compaction is null ? null : _entries[^1];
            Publish();
        }

        RaiseChanged();
    }

    /// <summary>
    /// Send a user message and stream the reply.
    /// </summary>
    /// <param name="text">The message text.</param>
    /// <param name="target">The provider, model and level to use for this message.</param>
    /// <returns>A task that completes when the reply has ended; it does nothing when a reply is running or the text is empty.</returns>
    public Task SendAsync(string text, ChatTarget target)
    {
        return SendAsync(text, [], target);
    }

    /// <summary>
    /// Send a user message with attached files and stream the reply.
    /// </summary>
    /// <remarks>
    /// How each file reaches the model is decided here from the target model, and is kept with the message.
    /// </remarks>
    /// <param name="text">The message text, which may be empty when files are attached.</param>
    /// <param name="files">The files, already saved with <see cref="Attachments"/>.</param>
    /// <param name="target">The provider, model and level to use for this message.</param>
    /// <returns>A task that completes when the reply has ended; it does nothing when a reply is running or there is neither text nor a file.</returns>
    /// <exception cref="ArgumentException">
    /// There are more than <see cref="ChatAttachments.MaxFilesPerMessage"/> files, they add up to more than <see cref="ChatAttachments.MaxMessageBytes"/>,
    /// or a file was not saved with this chat.
    /// </exception>
    public Task SendAsync(string text, IReadOnlyList<AttachmentInfo> files, ChatTarget target)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(target);
        ValidateAttachments(files);

        if ((string.IsNullOrWhiteSpace(text) && files.Count == 0) || IsRunning)
        {
            return Task.CompletedTask;
        }

        var sentAt = _time.GetUtcNow();
        var sent = AttachmentPolicy.Plan(files, target.Model);
        var user = new ChatEntry(ChatRole.User, text) { Status = EntryStatus.Done, At = sentAt, Attachments = sent };

        // Reading the files can be slow, so it happens before the lock that readers of the history wait on.
        var message = AttachmentMessage.Build(text, sent, Attachments);
        return TurnAsync(
            target,
            () =>
            {
                user.HistoryIndex = _history.Count;
                _entries.Add(user);
                _history.Add(message);
                return true;
            },
            () => [new UserMessageEvent(sentAt, user.Id, text, sent)]);
    }

    /// <summary>
    /// Queue a message for the reply that is running.
    /// </summary>
    /// <remarks>
    /// A <see cref="QueueMode.Steer"/> message is added to the conversation after the tool results of the current round, or when the model would otherwise finish;
    /// a <see cref="QueueMode.AfterReply"/> message only when the model would otherwise finish. Either way the reply goes on.
    /// Messages that are added together are merged into one. A message still waiting when the reply is stopped or fails is kept in <see cref="GetQueued"/>.
    /// While an <c>ask_user</c> question waits, the message is its free-text answer instead and nothing is queued.
    /// </remarks>
    /// <param name="text">The message text.</param>
    /// <param name="mode">When the message is added.</param>
    /// <returns>True when the message was queued or answered a question; false when no reply is running, the chat is closed, or the text is blank.</returns>
    public bool Queue(string text, QueueMode mode = QueueMode.Steer)
    {
        return Queue(text, [], mode);
    }

    /// <summary>
    /// Queue a message with attached files for the reply that is running.
    /// </summary>
    /// <remarks>
    /// A <see cref="QueueMode.Steer"/> message is added to the conversation after the tool results of the current round, or when the model would otherwise finish;
    /// a <see cref="QueueMode.AfterReply"/> message only when the model would otherwise finish. Either way the reply goes on.
    /// Messages that are added together are merged into one, carrying every file attached to them.
    /// A message still waiting when the reply is stopped or fails is kept in <see cref="GetQueued"/>.
    /// While an <c>ask_user</c> question waits, a text-only message answers it instead; a message with files is refused.
    /// </remarks>
    /// <param name="text">The message text, which may be empty when files are attached.</param>
    /// <param name="files">The files, already saved with <see cref="Attachments"/>.</param>
    /// <param name="mode">When the message is added.</param>
    /// <param name="expectedRunId">When supplied, only queues if <see cref="ActiveRunId"/> still matches this run.</param>
    /// <returns>True when the message was queued or answered a question; false when no reply is running, the run changed, the chat is closed, there is neither text nor a file, or files were sent to answer a question.</returns>
    /// <exception cref="ArgumentException">
    /// There are more than <see cref="ChatAttachments.MaxFilesPerMessage"/> files, they add up to more than <see cref="ChatAttachments.MaxMessageBytes"/>,
    /// or a file was not saved with this chat.
    /// </exception>
    public bool Queue(string text, IReadOnlyList<AttachmentInfo> files, QueueMode mode = QueueMode.Steer, long? expectedRunId = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(files);
        ValidateAttachments(files);
        if (string.IsNullOrWhiteSpace(text) && files.Count == 0)
        {
            return false;
        }

        Action? onSteer = null;
        lock (_gate)
        {
            if (!_replying || _closed || (expectedRunId is { } expected && _runId != expected))
            {
                return false;
            }

            if (files.Count == 0 && TryAnswerWithText(text))
            {
                return true;
            }

            if (files.Count > 0 && IsWaitingForUser)
            {
                return false;
            }

            _queued.Add(new QueuedMessage(text, mode) { Attachments = files.Count > 0 ? [.. files] : [] });
            if (mode == QueueMode.Steer)
            {
                onSteer = _steerQueued;
            }
        }

        onSteer?.Invoke();
        RaiseChanged();
        return true;
    }

    /// <summary>
    /// Take the messages that wait, for example to give them back to the user after a stop.
    /// </summary>
    /// <returns>The messages, oldest first; empty when none waited.</returns>
    public IReadOnlyList<QueuedMessage> TakeQueued()
    {
        QueuedMessage[] taken;
        lock (_gate)
        {
            taken = [.. _queued];
            _queued.Clear();
        }

        if (taken.Length > 0)
        {
            RaiseChanged();
        }

        return taken;
    }

    /// <summary>
    /// Remove one message that waits, so it is never added to the reply.
    /// </summary>
    /// <param name="id">The message's <see cref="QueuedMessage.Id"/>.</param>
    /// <returns>True when the message was removed; false when it no longer waits.</returns>
    public bool RemoveQueued(Guid id)
    {
        lock (_gate)
        {
            var index = _queued.FindIndex(m => m.Id == id);
            if (index < 0)
            {
                return false;
            }

            _queued.RemoveAt(index);
        }

        RaiseChanged();
        return true;
    }

    /// <summary>
    /// Request a new reply after the last reply failed, was stopped or was interrupted.
    /// </summary>
    /// <remarks>
    /// A reply with no tool calls is dropped from the history, including any partial text, so the model never sees it.
    /// A reply that made tool calls stays, since the calls may have changed things, and the model continues from their results.
    /// </remarks>
    /// <param name="target">The provider, model and level to use, which may differ from the failed attempt.</param>
    /// <returns>A task that completes when the reply has ended; it does nothing when the last reply can't be retried.</returns>
    public Task RetryAsync(ChatTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        List<ChatEvent> rewind = [];
        return TurnAsync(
            target,
            () =>
            {
                // A message added to a reply that then ended has no reply of its own yet, so the retry just answers it.
                if (_entries is [.., { Role: var last, Origin: not null }] && last == ChatRole.User)
                {
                    return true;
                }

                if (_entries is not [.., { Role: var role, Status: EntryStatus.Failed or EntryStatus.Cancelled or EntryStatus.Interrupted } failed] || role != ChatRole.Assistant)
                {
                    return false;
                }

                if (failed.ToolCalls.Count == 0)
                {
                    _entries.RemoveAt(_entries.Count - 1);
                    _history.RemoveRange(failed.HistoryIndex, _history.Count - failed.HistoryIndex);
                    rewind.Add(new RewindEvent(_time.GetUtcNow(), _entries is [.., { Id: var kept }] ? kept : Guid.Empty));
                    RefreshCompaction();
                }

                return true;
            },
            () => rewind);
    }

    /// <summary>
    /// Get whether a message can be edited and sent again.
    /// </summary>
    /// <param name="entryId">The id of the message.</param>
    /// <returns>True when the message is one of the user's and no reply is running.</returns>
    public bool CanEdit(Guid entryId)
    {
        lock (_gate)
        {
            return _stop is null && _entries.Find(e => e.Id == entryId) is { Role: var role } && role == ChatRole.User;
        }
    }

    /// <summary>
    /// Replace one of the user's messages and stream a new reply to it.
    /// </summary>
    /// <remarks>
    /// The old message and everything after it is dropped from the conversation, so the model never sees it.
    /// The log keeps it behind a rewind marker.
    /// </remarks>
    /// <param name="entryId">The id of the message to replace.</param>
    /// <param name="text">The new message text.</param>
    /// <param name="target">The provider, model and level to use for the new reply.</param>
    /// <returns>A task that completes when the reply has ended; it does nothing when the message can't be edited, a reply is running or the text is empty.</returns>
    public Task EditAsync(Guid entryId, string text, ChatTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(text))
        {
            return Task.CompletedTask;
        }

        IReadOnlyList<SentAttachment>? previous;
        lock (_gate)
        {
            previous = _stop is null ? _entries.Find(e => e.Id == entryId && e.Role == ChatRole.User)?.Attachments : null;
        }

        if (previous is null)
        {
            return Task.CompletedTask;
        }

        // The files were planned for the model the message first went to; this reply may go to another one.
        var sentAt = _time.GetUtcNow();
        var sent = AttachmentPolicy.Plan([.. previous.Select(a => a.File)], target.Model);
        var user = new ChatEntry(ChatRole.User, text) { Status = EntryStatus.Done, At = sentAt, Attachments = sent };
        var message = AttachmentMessage.Build(text, sent, Attachments);
        var keep = Guid.Empty;
        return TurnAsync(
            target,
            () =>
            {
                var index = _entries.FindIndex(e => e.Id == entryId && e.Role == ChatRole.User);
                if (index < 0)
                {
                    return false;
                }

                keep = index == 0 ? Guid.Empty : _entries[index - 1].Id;
                var historyIndex = _entries[index].HistoryIndex;
                _entries.RemoveRange(index, _entries.Count - index);
                _history.RemoveRange(historyIndex, _history.Count - historyIndex);
                user.HistoryIndex = _history.Count;
                _entries.Add(user);
                _history.Add(message);
                RefreshCompaction();
                return true;
            },
            () => [new RewindEvent(sentAt, keep), new UserMessageEvent(sentAt, user.Id, text, sent)]);
    }

    /// <summary>
    /// Answer a tool call that waits for approval.
    /// </summary>
    /// <param name="callId">The id of the call, from <see cref="ToolCallEntry.CallId"/>.</param>
    /// <param name="choice">Whether the call may run, and whether that holds for the rest of the chat.</param>
    /// <returns>True when a call was waiting for the answer; false when it had already been answered or stopped.</returns>
    public bool Approve(string callId, ApprovalChoice choice)
    {
        ArgumentNullException.ThrowIfNull(callId);
        return _approvals.TryGetValue(callId, out var waiting) && waiting.TrySetResult(choice);
    }

    /// <summary>
    /// Change the access level and approvals the chat runs with, and record the change in its log.
    /// </summary>
    /// <remarks>
    /// A call that is already running keeps what it was allowed; the next call is checked against the new settings.
    /// </remarks>
    /// <param name="settings">The new settings.</param>
    /// <returns>A task that completes once the change is saved.</returns>
    public async Task SetPermissionsAsync(PermissionSettings settings)
    {
        if (Permissions.Settings == settings)
        {
            return;
        }

        Permissions.Settings = settings;
        LeaveQuestionsToModelIfNeverAsk();
        await SaveAsync([new PermissionsChangedEvent(_time.GetUtcNow(), settings.Access, settings.Approvals)]);
        RaiseChanged();
    }

    /// <inheritdoc />
    InboxMessage? IRunInbox.TakeMessages(bool replyEnded)
    {
        List<QueuedMessage>? taken = null;
        ModelConfig? model = null;
        lock (_gate)
        {
            // A waiting question is answered by the user's next message; a steer message must not jump the queue.
            if (IsWaitingForUser)
            {
                return null;
            }

            var matching = _queued.FindAll(m => replyEnded || m.Mode == QueueMode.Steer);
            if (matching.Count > 0)
            {
                _queued.RemoveAll(matching.Contains);
                _takenSource = null;
                taken = matching;
                model = _replyModel;
            }
            else if (replyEnded && _incoming.Count > 0)
            {
                // A message from another chat is never merged with the user's, and each one is its own entry.
                var (text, source) = _incoming[0];
                _incoming.RemoveAt(0);
                _takenSource = source;
                return new InboxMessage(text, [], new ChatMessage(ChatRole.User, text));
            }
            else
            {
                return null;
            }
        }

        return BuildInboxMessage(taken, model);
    }

    /// <inheritdoc />
    /// <remarks>The copy lets a resumed chat show the model the same picture after the tool's own file changes.</remarks>
    async Task<AttachmentInfo?> IToolImageKeeper.KeepAsync(string toolName, DataContent image)
    {
        if (Attachments is not { } store)
        {
            return null;
        }

        try
        {
            using var content = new MemoryStream(image.Data.ToArray(), writable: false);
            return await store.SaveAsync(toolName + ImageFiles.ExtensionOf(image.MediaType), content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AttachmentException)
        {
            LogImageNotKept(ex);
            return null;
        }
    }

    /// <inheritdoc />
    Task<ApprovalChoice> IToolApprover.RequestAsync(ApprovalRequest request, CancellationToken cancellationToken)
    {
        return WaitForApprovalAsync(request.CallId, cancellationToken);
    }

    /// <summary>
    /// Stop any reply that is being produced and every background command, so nothing keeps running after the chat is gone.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
        }

        Stop();
        BackgroundShells.Dispose();
    }

    /// <summary>
    /// Stop the reply that is being produced, keeping the text received so far.
    /// </summary>
    public void Stop()
    {
        try
        {
            Volatile.Read(ref _stop)?.Invoke();
        }
        catch (ObjectDisposedException)
        {
            // The reply ended just before the stop arrived.
        }
    }

    /// <summary>
    /// Start a turn with a message an agent in another chat sent.
    /// </summary>
    /// <param name="text">The message text, already built with <see cref="ChatSource.Format"/>.</param>
    /// <param name="source">The chat it came from.</param>
    /// <param name="target">The provider, model and level to use for the reply.</param>
    /// <returns>Whether a turn started, and the task that completes when the reply has ended. When no turn started, the task is already complete.</returns>
    internal (bool Started, Task Reply) StartFromChat(string text, ChatSource source, ChatTarget target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        var started = false;
        var sentAt = _time.GetUtcNow();
        var user = new ChatEntry(ChatRole.User, text) { Status = EntryStatus.Done, At = sentAt, Origin = UserMessageOrigin.FromChat, Source = source };

        // TurnAsync runs up to its first await before it returns, so the flag is final here.
        var reply = TurnAsync(
            target,
            () =>
            {
                user.HistoryIndex = _history.Count;
                _entries.Add(user);
                _history.Add(new ChatMessage(ChatRole.User, text));
                started = true;
                return true;
            },
            () => [new UserMessageEvent(sentAt, user.Id, text, null, UserMessageOrigin.FromChat, source)]);
        return (started, reply);
    }

    /// <summary>
    /// Queue a message an agent in another chat sent for the reply that is running.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="Queue(string, QueueMode)"/>, it never answers a question the chat is waiting on, so an agent can't answer for the user.
    /// It is added after the reply, like <see cref="QueueMode.AfterReply"/>, as its own message and never merged with the user's.
    /// When the reply is stopped or fails instead, it is added to the chat without a reply, so the user can retry; it is never handed back as the user's text.
    /// </remarks>
    /// <param name="text">The message text, already built with <see cref="ChatSource.Format"/>.</param>
    /// <param name="source">The chat it came from.</param>
    /// <returns>False when no reply is running or the chat is closed.</returns>
    internal bool QueueFromChat(string text, ChatSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(source);
        lock (_gate)
        {
            if (!_replying || _closed)
            {
                return false;
            }

            _incoming.Add((text, source));
        }

        RaiseChanged();
        return true;
    }

    /// <summary>
    /// Close the chat to new replies unless one is running; the check and the close happen together.
    /// </summary>
    /// <returns>False when a reply is running or the chat is held, and the chat was left open.</returns>
    internal bool TryClose()
    {
        lock (_gate)
        {
            if (_stop is not null || _held)
            {
                return false;
            }

            _closed = true;
            return true;
        }
    }

    /// <summary>
    /// Keep new replies from starting until <see cref="Release"/>, unless one is running or the chat is closed or held already.
    /// </summary>
    /// <remarks>
    /// For a change to the chat's folder that must not overlap a reply; the check and the hold happen together.
    /// </remarks>
    /// <returns>False when the chat could not be held.</returns>
    internal bool TryHold()
    {
        lock (_gate)
        {
            if (_stop is not null || _closed || _held)
            {
                return false;
            }

            _held = true;
            return true;
        }
    }

    /// <summary>
    /// Let replies start again after <see cref="TryHold"/>.
    /// </summary>
    internal void Release()
    {
        lock (_gate)
        {
            _held = false;
        }
    }

    private static void AppendHistory(List<ChatMessage> history, ChatEntry entry, ChatAttachments? attachments)
    {
        if (entry.Compaction is not null)
        {
            return;
        }

        if (entry.Role != ChatRole.Assistant)
        {
            history.Add(AttachmentMessage.Build(entry.Text, entry.Attachments, attachments));
            return;
        }

        List<AIContent> contents = [];
        if (entry.Text.Length > 0)
        {
            contents.Add(new TextContent(entry.Text));
        }

        contents.AddRange(entry.ToolCalls.Select(c => new FunctionCallContent(c.CallId, c.Name, ParseArguments(c.ArgumentsJson))));
        if (contents.Count == 0)
        {
            history.Add(new ChatMessage(ChatRole.Assistant, EmptyReplyText));
            return;
        }

        if (entry.Reasoning.Length > 0)
        {
            contents.Insert(0, new TextReasoningContent(entry.Reasoning));
        }

        history.Add(new ChatMessage(ChatRole.Assistant, contents));
        if (entry.ToolCalls.Count > 0)
        {
            history.Add(new ChatMessage(ChatRole.Tool, [.. entry.ToolCalls.Select(c => new FunctionResultContent(c.CallId, ToolCallEntry.ForModel(c.Status, c.Output)))]));
            if (AttachmentMessage.ForToolImages(entry.ToolCalls, attachments) is { } pictures)
            {
                history.Add(pictures);
            }
        }
    }

    private static Dictionary<string, object?>? ParseArguments(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, object?>>(json, AIJsonUtilities.DefaultOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task TurnAsync(ChatTarget target, Func<bool> change, Func<IReadOnlyList<ChatEvent>> leading)
    {
        using var run = new CancellationTokenSource();
        lock (_gate)
        {
            if (_stop is not null || _closed || _held || !change())
            {
                return;
            }

            // What an earlier reply left queued was shown to the user to take back; it must not leak into this one.
            _runId++;
            _queued.Clear();
            _takenSource = null;
            _replyModel = target.Model;
            _stop = run.Cancel;
            _replying = true;
            Publish();
        }

        RaiseChanged();
        try
        {
            var completed = await Task.Run(() => ReplyAsync(target, leading(), run.Token), CancellationToken.None);
            while (TakeFollowUp(completed && !run.IsCancellationRequested, target.Model) is var (events, reply))
            {
                RaiseChanged();
                if (reply)
                {
                    completed = await Task.Run(() => ReplyAsync(target, events, run.Token), CancellationToken.None);
                }
                else
                {
                    await SaveAsync(events);
                    completed = false;
                }
            }
        }
        finally
        {
            EndTurn();
            RaiseChanged();
        }
    }

    private void ValidateAttachments(IReadOnlyList<AttachmentInfo> files)
    {
        if (files.Count > ChatAttachments.MaxFilesPerMessage)
        {
            throw new ArgumentException($"A message can have at most {ChatAttachments.MaxFilesPerMessage} files.", nameof(files));
        }

        if (files.Sum(f => f.Size) > ChatAttachments.MaxMessageBytes)
        {
            throw new ArgumentException($"A message can have at most {ChatAttachments.MaxMessageBytes / (1024 * 1024)} MB of files.", nameof(files));
        }

        if (files.Any(f => Attachments?.Find(f.Id) is null))
        {
            throw new ArgumentException("A file was not saved with this chat.", nameof(files));
        }
    }

    /// <summary>
    /// Merge taken queued messages into one inbox payload, reading attached files outside the chat lock.
    /// </summary>
    private InboxMessage BuildInboxMessage(List<QueuedMessage> taken, ModelConfig? model)
    {
        var text = string.Join("\n\n", taken.Select(m => m.Text).Where(t => !string.IsNullOrWhiteSpace(t)));
        var files = taken.SelectMany(m => m.Attachments).ToList();
        if (files.Count == 0)
        {
            return new InboxMessage(text, [], new ChatMessage(ChatRole.User, text));
        }

        var planned = model is not null
            ? AttachmentPolicy.Plan(files, model)
            : [.. files.Select(f => new SentAttachment(f, AttachmentDelivery.OnDemand))];
        var historyMessage = AttachmentMessage.Build(text, planned, Attachments);
        return new InboxMessage(text, planned, historyMessage);
    }

    /// <summary>
    /// Take a message queued too late for the running reply and decide whether to start another reply.
    /// </summary>
    /// <remarks>
    /// Start another reply only after a normal finish. After a stop or failure, add a message from another chat
    /// without a reply so it is neither lost nor handed back as the user's text.
    /// Taking the message and ending the turn share one lock, so Queue and QueueFromChat either hand it here or refuse it.
    /// </remarks>
    /// <param name="finishedNormally">Whether the running reply finished without a stop or failure.</param>
    /// <param name="model">The model running this turn, which decides how attached files are delivered.</param>
    private (IReadOnlyList<ChatEvent> Events, bool Reply)? TakeFollowUp(bool finishedNormally, ModelConfig model)
    {
        List<QueuedMessage>? queued = null;
        lock (_gate)
        {
            if (_closed)
            {
                EndTurn();
                return null;
            }

            if (finishedNormally && _queued.Count > 0)
            {
                queued = [.. _queued];
                _queued.Clear();
            }
            else if (_incoming.Count == 0)
            {
                EndTurn();
                return null;
            }
            else
            {
                var taken = finishedNormally ? _incoming.Take(1).ToList() : [.. _incoming];
                _incoming.RemoveRange(0, taken.Count);
                return ([.. taken.Select(m => AddFollowUp(m.Text, [], new ChatMessage(ChatRole.User, m.Text), m.Source))], finishedNormally);
            }
        }

        var batch = BuildInboxMessage(queued, model);
        lock (_gate)
        {
            if (_closed)
            {
                EndTurn();
                return null;
            }

            return ([AddFollowUp(batch.Text, batch.Attachments, batch.HistoryMessage, null)], true);
        }
    }

    private UserMessageEvent AddFollowUp(string text, IReadOnlyList<SentAttachment> attachments, ChatMessage historyMessage, ChatSource? source)
    {
        var origin = source is null ? UserMessageOrigin.Steer : UserMessageOrigin.FromChat;
        var sentAt = _time.GetUtcNow();
        var user = new ChatEntry(ChatRole.User, text) { Status = EntryStatus.Done, At = sentAt, Attachments = attachments, Origin = origin, Source = source, HistoryIndex = _history.Count };
        _entries.Add(user);
        _history.Add(historyMessage);
        Publish();
        return new UserMessageEvent(sentAt, user.Id, text, attachments.Count > 0 ? attachments : null, origin, source);
    }

    private void EndTurn()
    {
        lock (_gate)
        {
            _replying = false;
            _replyModel = null;
            Volatile.Write(ref _stop, null);
        }
    }

    private async Task<ApprovalChoice> WaitForApprovalAsync(string callId, CancellationToken cancellationToken)
    {
        var waiting = new TaskCompletionSource<ApprovalChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
        _approvals[callId] = waiting;
        using var registration = cancellationToken.Register(() => waiting.TrySetCanceled(cancellationToken));
        using var expiry = new CancellationTokenSource(ApprovalTimeout, _time);
        using var expiryRegistration = expiry.Token.Register(() => waiting.TrySetResult(ApprovalChoice.Deny));
        try
        {
            return await waiting.Task;
        }
        finally
        {
            _approvals.TryRemove(callId, out _);
        }
    }

    /// <summary>
    /// Ensure the chat is empty and idle before restoring saved state.
    /// </summary>
    /// <remarks>Call with the gate held.</remarks>
    /// <exception cref="InvalidOperationException">The chat already has entries or a running reply.</exception>
    private void EnsureRestorable()
    {
        if (_entries.Count > 0 || _stop is not null)
        {
            throw new InvalidOperationException("Only an empty chat can be restored.");
        }
    }

    private void UpdateSetup(Func<ToolSetup, ToolSetup> change)
    {
        ToolSetup current;
        ToolSetup next;
        do
        {
            current = Volatile.Read(ref _setup);
            next = change(current);
        }
        while (!ReferenceEquals(Interlocked.CompareExchange(ref _setup, next, current), current));
    }

    private void Publish()
    {
        Volatile.Write(ref _snapshot, _entries.ToArray());
    }

    private void RaiseChanged()
    {
        Changed?.Invoke(this, EventArgs.Empty);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not save messages to the chat log; the conversation continues in memory.")]
    private partial void LogSaveFailed(Exception ex);
}
