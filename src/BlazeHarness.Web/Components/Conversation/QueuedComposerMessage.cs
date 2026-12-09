using BlazeHarness.Core.Agent;

namespace BlazeHarness.Web.Components.Conversation;

/// <summary>
/// What the composer hands over when the user queues a message during a running reply.
/// </summary>
/// <param name="Text">The message text, which is empty when only files are queued.</param>
/// <param name="Files">The files attached to the message.</param>
/// <param name="Mode">When the message should be added to the running reply.</param>
public sealed record QueuedComposerMessage(string Text, IReadOnlyList<PendingFile> Files, QueueMode Mode);
