using BlazeHarness.Core.Attachments;

namespace BlazeHarness.Core.Agent;

/// <summary>
/// A message the user wrote during a reply that waits to be added to the conversation.
/// </summary>
/// <param name="Text">The message text, which may be empty when files are attached.</param>
/// <param name="Mode">When the message is added.</param>
public sealed record QueuedMessage(string Text, QueueMode Mode)
{
    /// <summary>
    /// Gets the stable identifier for this waiting message.
    /// </summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>
    /// Gets the files attached to the message, already saved with the chat.
    /// </summary>
    public IReadOnlyList<AttachmentInfo> Attachments { get; init; } = [];
}
