using BlazeHarness.Core.Attachments;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Agent;

/// <summary>
/// A queued user message (or merged batch of queued messages) ready to inject into a running reply.
/// </summary>
/// <param name="Text">The merged message text.</param>
/// <param name="Attachments">The planned attachments included with the message.</param>
/// <param name="HistoryMessage">The message to append to the model's conversation history.</param>
internal sealed record InboxMessage(string Text, IReadOnlyList<SentAttachment> Attachments, ChatMessage HistoryMessage);
